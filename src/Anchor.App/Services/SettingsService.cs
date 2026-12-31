using Anchor.Core.Models;
using Anchor.Infrastructure.Database;

namespace Anchor.App.Services;

public sealed class SettingsService
{
    private readonly SqliteNoteStore _store;

    public SettingsService(SqliteNoteStore store) { _store = store; Current = store.LoadSettings(); Merge(); }

    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? Changed;

    /// <summary>Stores first and applies only if that worked, so the screen never shows a setting that will be lost.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        var next = change(Current);
        if (next == Current) return;
        _store.SaveSettings(next);
        Current = next;
        Merge();
        Changed?.Invoke(next);
        InkChanged?.Invoke();
    }

    // ---- Handwriting tools: all notes share them, like pens on a desk ----

    private InkSettings? _tools; // only for this run of the program, if they are not to be remembered

    public InkSettings Ink { get; private set; } = new();

    private void Merge() => Ink = Current.Ink.RememberTools || _tools is null ? Current.Ink : Current.Ink.WithTools(_tools);

    public void ResetInk() { _tools = null; Update(s => s with { Ink = new() }); }

    /// <summary>A tool or a preference changed. Kept apart from <see cref="Changed"/>, which redraws every window.</summary>
    public event Action? InkChanged;

    public void UpdateTools(Func<InkSettings, InkSettings> change)
    {
        var next = change(Ink);
        if (next == Ink) return;
        if (Current.Ink.RememberTools)
        {
            var all = Current with { Ink = next };
            // If the choice cannot be stored, the tool must still work now.
            try { _store.SaveSettings(all); } catch (Microsoft.Data.Sqlite.SqliteException) { }
            Current = all;
        }
        else _tools = next;
        Merge();
        InkChanged?.Invoke();
    }
}
