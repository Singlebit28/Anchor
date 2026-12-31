using Anchor.Core.Models;

namespace Anchor.Core.Services;

/// <summary>Durable storage for notes. Calls are synchronous and always come from one thread at a time.</summary>
public interface INoteStore
{
    /// <summary>All notes, with their handwriting left in the file.</summary>
    IReadOnlyList<Note> LoadNotes();
    /// <summary>The handwriting of one note. May be called while another thread saves.</summary>
    InkDocument LoadInk(Guid note);
    void Save(IReadOnlyCollection<Note> notes);
    void DeletePermanently(IReadOnlyCollection<Guid> ids);
}

public enum SaveState { Saved, Pending, Failed }

/// <summary>
/// Saves notes in the background. Edits wait for a short pause in typing, but never longer than
/// <see cref="MaxWait"/>. One writer runs at a time and always takes the newest snapshot of each note,
/// so an older save can never overwrite a newer edit. A failed save stays queued and is retried.
/// </summary>
public sealed class SaveQueue : IAsyncDisposable
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500), MaxWait = TimeSpan.FromSeconds(2), RetryDelay = TimeSpan.FromSeconds(5);

    private readonly INoteStore _store;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Note> _pending = [];
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly Timer _timer;
    private DateTime? _firstEdit;
    private bool _writing, _disposed;

    public SaveQueue(INoteStore store)
    {
        _store = store;
        _timer = new Timer(_ => _ = FlushAsync());
    }

    /// <summary>Raised on a background thread. The exception is set only for <see cref="SaveState.Failed"/>.</summary>
    public event Action<SaveState, Exception?>? StateChanged;

    /// <summary>True while everything that was ever queued is stored.</summary>
    public bool IsIdle { get { lock (_gate) return !_writing && _pending.Count == 0; } }

    public InkDocument LoadInk(Guid note) => _store.LoadInk(note);

    public void Enqueue(Note note)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _pending[note.Id] = note;
            var now = DateTime.UtcNow;
            _firstEdit ??= now;
            var untilLimit = _firstEdit.Value + MaxWait - now;
            _timer.Change(untilLimit < Pause ? Max(untilLimit, TimeSpan.Zero) : Pause, Timeout.InfiniteTimeSpan);
        }
        StateChanged?.Invoke(SaveState.Pending, null);
    }

    /// <summary>Writes everything pending now. Returns true only once it is all stored.</summary>
    public Task<bool> FlushAsync() => RunAsync(null);

    /// <summary>Deletes notes for good, in order with pending saves, so a late save cannot bring one back.</summary>
    public Task<bool> DeletePermanentlyAsync(IReadOnlyCollection<Guid> ids) => RunAsync(ids);

    private async Task<bool> RunAsync(IReadOnlyCollection<Guid>? delete)
    {
        await _writer.WaitAsync().ConfigureAwait(false);
        Note[] batch = [], dropped = [];
        try
        {
            lock (_gate)
            {
                dropped = [.. _pending.Values.Where(n => delete?.Contains(n.Id) == true)];
                foreach (var n in dropped) _pending.Remove(n.Id);
                batch = [.. _pending.Values];
                _pending.Clear();
                _writing = true;
                _firstEdit = null;
            }
            await Task.Run(() =>
            {
                if (batch.Length > 0) _store.Save(batch);
                if (delete is { Count: > 0 }) _store.DeletePermanently(delete);
            }).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                foreach (var note in batch.Concat(dropped)) _pending.TryAdd(note.Id, note); // a newer edit wins
                _writing = false;
                if (!_disposed && _pending.Count > 0) _timer.Change(RetryDelay, Timeout.InfiniteTimeSpan);
            }
            StateChanged?.Invoke(SaveState.Failed, error);
            return false;
        }
        finally { _writer.Release(); }

        bool clean;
        lock (_gate) { _writing = false; clean = _pending.Count == 0; }
        if (clean) StateChanged?.Invoke(SaveState.Saved, null);
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        await _timer.DisposeAsync().ConfigureAwait(false);
        await FlushAsync().ConfigureAwait(false);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
