using Anchor.Core.Models;
using Anchor.Infrastructure.Database;

namespace Anchor.App.Services;

public sealed class SettingsService(SqliteNoteStore store)
{
    public AppSettings Current { get; private set; } = store.LoadSettings();

    public event Action<AppSettings>? Changed;

    /// <summary>Stores first and applies only if that worked, so the screen never shows a setting that will be lost.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        var next = change(Current);
        if (next == Current) return;
        store.SaveSettings(next);
        Current = next;
        Changed?.Invoke(next);
    }
}
