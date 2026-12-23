using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;
using Anchor.Core.Pinning;
using Anchor.Core.Services;
using Anchor.Infrastructure.Logging;
using Anchor.Windows.Display;
using Anchor.Windows.Pinning;

namespace Anchor.App.Services;

/// <summary>All notes and their windows. Every action a user can take on a note as a whole starts here.</summary>
public sealed class Workspace
{
    private readonly Dictionary<Guid, NoteWindow> _windows = [];
    private readonly SaveQueue _saves;
    private readonly PinningService _pinning;
    private readonly FileLog _log;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _displaySettled;
    private bool _closingAll;
    private NotesManagerWindow? _manager;
    private SettingsWindow? _settingsWindow;

    public Workspace(IEnumerable<Note> notes, SaveQueue saves, SettingsService settings, ThemeService theme, PinningService pinning, FileLog log)
    {
        (_saves, Settings, Theme, _pinning, _log) = (saves, settings, theme, pinning, log);
        foreach (var n in notes) Add(new NoteViewModel(n));
        saves.StateChanged += (state, error) => _ui.BeginInvoke(() => OnSaveState(state, error));
        _displaySettled = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _displaySettled.Tick += (_, _) => { _displaySettled.Stop(); foreach (var w in _windows.Values.ToList()) w.Replace(); _pinning.Refresh(); };
    }

    public ObservableCollection<NoteViewModel> Notes { get; } = [];
    public SettingsService Settings { get; }
    public ThemeService Theme { get; }
    public bool HasSaveProblem { get; private set; }

    /// <summary>Raised when notes were added, removed, opened, closed or changed.</summary>
    public event Action? Changed;

    /// <summary>The user closed the last open note.</summary>
    public event Action? LastNoteClosed;

    /// <summary>Asks the app to do something that affects the whole process.</summary>
    public Func<string, bool>? RestoreRequested { get; set; }

    private void Add(NoteViewModel vm)
    {
        vm.Changed += n => { _saves.Enqueue(n.Note); Changed?.Invoke(); };
        Notes.Add(vm);
    }

    // ---- Create, open, close ----

    public NoteViewModel Create(NoteKind? kind = null)
    {
        var s = Settings.Current;
        var now = DateTimeOffset.UtcNow;
        var note = new Note
        {
            Id = Guid.NewGuid(), Created = now, Modified = now, IsOpen = true,
            Appearance = s.DefaultAppearance, Pin = new PinSettings(Locked: s.DefaultLocked),
        }.WithKind(kind ?? s.DefaultKind);
        var vm = new NoteViewModel(note);
        Add(vm);
        _saves.Enqueue(note);
        Open(vm);
        if (s.DefaultPinMode != PinMode.Floating) _windows[vm.Id].ApplyDefaultPin(s.DefaultPinMode);
        Changed?.Invoke();
        return vm;
    }

    public void Open(NoteViewModel vm, bool activate = true)
    {
        if (vm.IsDeleted) return;
        if (!_windows.TryGetValue(vm.Id, out var window))
        {
            window = _windows[vm.Id] = new NoteWindow(vm, this, Theme, _pinning);
            window.Reveal(activate);
            window.RestorePin();
            if (!vm.Note.IsOpen) vm.Update(vm.Note with { IsOpen = true });
            if (activate) window.Reveal(true); // pinning can briefly hide the window, which drops the focus
        }
        else window.Reveal(activate);
    }

    public bool IsOpen(NoteViewModel vm) => _windows.ContainsKey(vm.Id);
    public bool HasOpenNotes => _windows.Count > 0;

    public void CloseNote(NoteViewModel vm) { if (_windows.TryGetValue(vm.Id, out var w)) w.Close(); }

    internal void OnWindowClosed(NoteWindow window)
    {
        var vm = window.Note;
        _windows.Remove(vm.Id);
        if (_closingAll) return; // the note stays marked as open, so it returns on the next start
        vm.ForgetHistory();
        vm.Notice = null;
        // A new note closed without ever being written in has nothing to keep.
        if (!vm.IsDeleted && vm.Note.Document.IsBlank && string.IsNullOrWhiteSpace(vm.Title) && vm.Note.Modified == vm.Note.Created) _ = Forget([vm]);
        else if (vm.Note.IsOpen) vm.Update(vm.Note with { IsOpen = false });
        Changed?.Invoke();
        if (_windows.Count == 0) LastNoteClosed?.Invoke();
    }

    public void OpenPrevious() { foreach (var vm in Notes.Where(n => n.Note.IsOpen && !n.IsDeleted).ToList()) Open(vm, activate: false); }

    // ---- Whole-note actions ----

    public void Duplicate(NoteViewModel source)
    {
        source.Flush();
        var now = DateTimeOffset.UtcNow;
        var n = source.Note;
        var vm = new NoteViewModel(n with
        {
            Id = Guid.NewGuid(), Title = n.Title.Length > 0 ? n.Title + " copy" : "", Document = n.Document.Duplicate(), Created = now, Modified = now.AddTicks(1),
            Pin = new PinSettings(Locked: n.Pin.Locked), Placements = n.Placements.Clear(), IsOpen = true,
        });
        Add(vm);
        _saves.Enqueue(vm.Note);
        Open(vm);
        Changed?.Invoke();
    }

    public void Trash(NoteViewModel vm)
    {
        vm.Flush();
        vm.Update(vm.Note with { Deleted = DateTimeOffset.UtcNow, IsOpen = false });
        CloseNote(vm);
        Changed?.Invoke();
    }

    public void Recover(NoteViewModel vm) { vm.Update(vm.Note with { Deleted = null }); Changed?.Invoke(); }

    /// <summary>Deletes for good. The caller has already asked the user.</summary>
    public async Task<bool> Forget(IReadOnlyCollection<NoteViewModel> notes)
    {
        if (!await _saves.DeletePermanentlyAsync([.. notes.Select(n => n.Id)])) return false;
        foreach (var n in notes) Notes.Remove(n);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Brings the open notes to the front. Returns false if none can be seen, because their windows are minimized.</summary>
    public bool ShowAll()
    {
        foreach (var w in _windows.Values.ToList()) w.Reveal(false);
        var front = _pinning.BringAllToFront();
        if (front != 0) WindowPlacer.Activate(front);
        return front != 0;
    }

    public void HideAll() { foreach (var w in _windows.Values) w.Conceal(); }

    public int RecoverOffScreen()
    {
        var lost = _windows.Values.Where(w => w.IsOffScreen).ToList();
        lost.ForEach(w => w.ResetPosition());
        return lost.Count;
    }

    /// <summary>Opens a note if needed and brings it somewhere visible.</summary>
    public void Locate(NoteViewModel vm)
    {
        Open(vm);
        if (_windows[vm.Id].IsOffScreen) _windows[vm.Id].ResetPosition();
    }

    public void ResetPosition(NoteViewModel vm) { Open(vm); _windows[vm.Id].ResetPosition(); }

    public void ResetAllPositions() { foreach (var w in _windows.Values.ToList()) w.ResetPosition(); }

    public void OnDisplaysChanged() { _displaySettled.Stop(); _displaySettled.Start(); }

    /// <summary>Upper right of the main screen, stepping down and left so new notes do not cover each other.</summary>
    internal PixelRect NextPlace()
    {
        var m = Placement.Primary(Monitors.All());
        int Px(double v) => (int)Math.Round(v * m.Scale);
        var (w, h) = (Math.Min(Px(WindowPlacement.DefaultWidth), m.WorkArea.Width), Math.Min(Px(WindowPlacement.DefaultHeight), m.WorkArea.Height));
        var taken = _windows.Values.Select(x => x.TopLeft).ToHashSet();
        for (var i = 0; i < 40; i++)
        {
            var r = Placement.Clamp(new PixelRect(m.WorkArea.Right - w - Px(48 + i % 12 * 32), m.WorkArea.Top + Px(48 + i % 12 * 32), w, h), m.WorkArea);
            if (!taken.Any(t => Math.Abs(t.X - r.Left) < Px(16) && Math.Abs(t.Y - r.Top) < Px(16))) return r;
        }
        return Placement.Clamp(new PixelRect(m.WorkArea.Left + Px(48), m.WorkArea.Top + Px(48), w, h), m.WorkArea);
    }

    // ---- Saving ----

    public void FlushEditors() { foreach (var w in _windows.Values.ToList()) w.Note.Flush(); }

    public Task<bool> SaveAll() { FlushEditors(); return _saves.FlushAsync(); }

    public async Task SaveNow(NoteViewModel vm)
    {
        vm.Flush();
        _saves.Enqueue(vm.Note);
        if (!await _saves.FlushAsync()) return;
        var saved = new Notice("Saved.");
        vm.Notice = saved;
        await Task.Delay(4000);
        if (ReferenceEquals(vm.Notice, saved)) vm.Notice = null; // not a newer message
    }

    private void OnSaveState(SaveState state, Exception? error)
    {
        const string message = "Your latest changes are not saved yet. Anchor keeps trying.";
        if (state == SaveState.Failed)
        {
            if (!HasSaveProblem) _log.Error("Saving failed", error!);
            HasSaveProblem = true;
            foreach (var w in _windows.Values) w.Note.Notice = new Notice(message, "Try again", () => _ = _saves.FlushAsync(), IsError: true);
        }
        else if (state == SaveState.Saved && HasSaveProblem)
        {
            HasSaveProblem = false;
            foreach (var n in Notes.Where(n => n.Notice?.Text == message)) n.Notice = null;
        }
    }

    public void CloseAllWindows()
    {
        _closingAll = true;
        foreach (var w in _windows.Values.ToList()) w.Close();
        _manager?.Close();
        _settingsWindow?.Close();
        _closingAll = false;
    }

    // ---- Export ----

    public void Export(NoteViewModel vm, bool markdown, Window owner)
    {
        vm.Flush();
        var ext = markdown ? ".md" : ".txt";
        var dialog = new SaveFileDialog { FileName = NoteExporter.FileName(vm.Note, ext, new HashSet<string>()), DefaultExt = ext, Filter = markdown ? "Markdown|*.md" : "Text|*.txt" };
        if (dialog.ShowDialog(owner) != true) return;
        TryFile(owner, "The note could not be exported.", () => File.WriteAllText(dialog.FileName, markdown ? NoteExporter.ToMarkdown(vm.Note) : NoteExporter.ToText(vm.Note)));
    }

    /// <summary>Exports every note that is not in the Trash into a new folder, so existing files are never overwritten.</summary>
    public void ExportAll(bool markdown, Window owner)
    {
        FlushEditors();
        var dialog = new OpenFolderDialog { Title = "Choose where to put the exported notes" };
        if (dialog.ShowDialog(owner) != true) return;
        var folder = Path.Combine(dialog.FolderName, $"Anchor export {DateTime.Now:yyyy-MM-dd HHmmss}");
        var count = 0;
        if (!TryFile(owner, "The notes could not be exported.", () =>
        {
            Directory.CreateDirectory(folder);
            var taken = new HashSet<string>();
            foreach (var n in Notes.Where(n => !n.IsDeleted).Select(n => n.Note))
            {
                File.WriteAllText(Path.Combine(folder, NoteExporter.FileName(n, markdown ? ".md" : ".txt", taken)), markdown ? NoteExporter.ToMarkdown(n) : NoteExporter.ToText(n));
                count++;
            }
        })) return;
        DialogWindow.Ask(owner, Theme, $"Exported {count} notes", folder, "OK");
    }

    public bool TryFile(Window? owner, string failure, Action action)
    {
        try { action(); return true; }
        catch (Exception e)
        {
            _log.Error(failure, e);
            DialogWindow.Ask(owner, Theme, failure, e.Message, "OK");
            return false;
        }
    }

    // ---- Other windows ----

    public void ShowManager(bool trash = false)
    {
        if (_manager is null) { _manager = new NotesManagerWindow(this); _manager.Closed += (_, _) => _manager = null; }
        if (trash) _manager.ShowTrash();
        Front(_manager);
    }

    public void ShowSettings()
    {
        if (_settingsWindow is null) { _settingsWindow = ((App)Application.Current).CreateSettingsWindow(); _settingsWindow.Closed += (_, _) => _settingsWindow = null; }
        Front(_settingsWindow);
    }

    private static void Front(Window w)
    {
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }
}
