using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using Anchor.App.Services;
using Anchor.App.Views;
using Anchor.Core.Models;
using Anchor.Core.Services;
using Anchor.Infrastructure;
using Anchor.Infrastructure.Database;
using Anchor.Infrastructure.Logging;
using Anchor.Windows.Hotkeys;
using Anchor.Windows.Pinning;
using Anchor.Windows.Startup;
using Anchor.Windows.SystemTray;

namespace Anchor.App;

/// <summary>Starts Anchor, wires its parts together by hand, and shuts it down in a safe order.</summary>
public partial class App : Application
{
    private AppPaths _paths = null!;
    private FileLog _log = null!;
    private BackupService _backups = null!;
    private SettingsService _settings = null!;
    private ThemeService _theme = null!;
    private SaveQueue _saves = null!;
    private PinningService _pinning = null!;
    private Workspace? _workspace;
    private SingleInstance? _instance;
    private Mutex? _installedRunning;
    private HwndSource? _messages;
    private TrayIcon? _tray;
    private GlobalHotkey? _hotkey;
    private bool _hotkeyWorks, _exiting;
    private int _recentErrors;
    private DateTime _backupFailed;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Notes are small and mostly still. Drawing them without the graphics driver halves private memory (see decision D7).
        System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        _theme = new ThemeService(this);
        _theme.Apply(new AppSettings());
        var at = Array.IndexOf(e.Args, "--data-dir");
        _paths = AppPaths.Resolve(AppContext.BaseDirectory, at >= 0 && at + 1 < e.Args.Length ? e.Args[at + 1] : null, StorePackage.FamilyName);

        try { _paths.Prepare(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DialogWindow.Ask(null, _theme, "Anchor cannot save here", $"This folder is read-only or unavailable:\n{_paths.Root}\n\n" + (_paths.IsPortable ? "Move the Anchor folder somewhere you can write to, then start it again." : "Check the folder's permissions and free space, then start Anchor again."), "Close");
            Shutdown(1);
            return;
        }

        _instance = Lock(_paths.Root);
        if (_instance is null)
        {
            // The other copy has more rights, for example because it was started as administrator, so it cannot be asked to show itself.
            DialogWindow.Ask(null, _theme, "Anchor is already running", "Another copy is using these notes with different rights, probably because it was started as administrator. Exit that copy, then start Anchor again.", "Close");
            Shutdown(1);
            return;
        }
        if (!_instance.IsFirst) { _instance.SignalFirst(); Shutdown(); return; }

        // The uninstaller looks for this name, so it never removes a running program. See installer\Anchor.iss.
        try { if (!_paths.IsPortable && !_paths.IsStore) _installedRunning = new Mutex(false, "Anchor-installed-running"); }
        catch (UnauthorizedAccessException) { } // a copy with other rights holds the name; only the uninstaller's check for a running Anchor depends on it

        _log = new FileLog(_paths.Logs);
        DispatcherUnhandledException += OnUiError;
        AppDomain.CurrentDomain.UnhandledException += (_, x) => { if (x.ExceptionObject is Exception fatal) _log.Error("Fatal", fatal); };
        TaskScheduler.UnobservedTaskException += (_, x) => { _log.Error("Background task", x.Exception); x.SetObserved(); };

        var database = new NotesDatabase(_paths.Database);
        _backups = new BackupService(database, _paths.Backups);
        IReadOnlyList<Note> notes;
        try
        {
            var store = new SqliteNoteStore(database);
            if (!BringOldNotes() || OpenDatabase(database, store) is not { } opened) { Shutdown(1); return; }
            notes = opened;
            _settings = new SettingsService(store);
            _saves = new SaveQueue(store);
        }
        catch (Exception error)
        {
            _log.Error("Opening the database failed", error);
            DialogWindow.Ask(null, _theme, "Your notes could not be opened", $"Nothing was changed. {error.Message}\n\nThe notes file is here:\n{(File.Exists(_paths.Database) ? _paths.Database : _paths.LegacyDatabase)}", "Close");
            Shutdown(1);
            return;
        }

        _theme.Apply(_settings.Current);
        _pinning = new PinningService();
        _workspace = new Workspace(notes, _saves, _settings, _theme, _pinning, _log) { RestoreRequested = Restore };
        _workspace.LastNoteClosed += () => { if (_settings.Current.ExitWhenLastNoteCloses && !_exiting) Dispatcher.BeginInvoke(Exit); };
        _settings.Changed += s => _theme.Apply(s);

        CreateMessageWindow();
        _instance.Listen(() => Dispatcher.BeginInvoke(OnSecondLaunch));
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;

        if (_settings.Current.RestoreNotes) _workspace.OpenPrevious();
        if (!_workspace.HasOpenNotes && !StartupRegistration.StartedAtSignIn(e.Args))
            if (_workspace.Notes.Any(n => !n.IsDeleted)) _workspace.ShowManager(); else _workspace.Create();

        _log.Info($"Started with {notes.Count} notes in {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms");
        Task.Run(BackUpDaily);
        _saves.StateChanged += (state, _) => { if (state == SaveState.Saved) Task.Run(BackUpDaily); }; // Anchor can stay open for weeks
    }

    /// <summary>Does nothing if today's backup exists, or while Anchor stops or restores a backup. After a failure it waits for the next day or the next start.</summary>
    private void BackUpDaily()
    {
        lock (_backups)
        {
            if (_exiting || _backupFailed == DateTime.Today) return;
            try { _backups.CreateDaily(); }
            catch (Exception error) { _backupFailed = DateTime.Today; _log.Error("Daily backup failed", error); }
        }
    }

    /// <summary>Null if the lock belongs to a copy with other rights, for example one that was started as administrator.</summary>
    private static SingleInstance? Lock(string folder)
    {
        try { return new SingleInstance(folder); }
        catch (Exception e) when (e is UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { return null; }
    }

    /// <summary>Copies the notes of Stickly, or for the Store version of an installed Anchor, once, and never while that program is using them.</summary>
    private bool BringOldNotes()
    {
        if (!LegacyData.IsWaiting(_paths)) return true;
        using var old = Lock(_paths.LegacyRoot);
        if (old is not { IsFirst: true })
        {
            if (Path.GetFileName(_paths.LegacyDatabase) == "anchor.db")
                DialogWindow.Ask(null, _theme, "The other Anchor is still running", "Anchor was installed here before without the Microsoft Store. Right-click its icon near the clock and choose Exit, then start this Anchor again. Your notes are copied over.", "Close");
            else
                DialogWindow.Ask(null, _theme, "Stickly is still running", "Stickly is now called Anchor. Right-click the Stickly icon near the clock and choose Exit, then start Anchor again. Your notes come with you.", "Close");
            return false;
        }
        LegacyData.Copy(_paths);
        _log.Info("Copied the older notes");
        return true;
    }

    /// <summary>Opens and upgrades the notes file and reads it. A damaged file is never touched without the user's decision.</summary>
    /// <returns>Null if the user chose to close Anchor instead.</returns>
    private IReadOnlyList<Note>? OpenDatabase(NotesDatabase database, SqliteNoteStore store)
    {
        try { database.Initialize(() => _backups.CreateSafety("before-upgrade")); return store.LoadNotes(); }
        catch (DatabaseTooNewException e)
        {
            DialogWindow.Ask(null, _theme, "These notes need a newer Anchor", e.Message + " Nothing was changed. Install the latest version to open them.", "Close");
            return null;
        }
        catch (DatabaseCorruptException e)
        {
            _log.Error("Database is damaged", e);
            var backup = _backups.List().FirstOrDefault(IsUsable);
            SqliteConnection.ClearAllPools(); // so that the user can move or copy these files while the question is open
            const string kept = "The damaged file will be kept beside it, never deleted.";
            var fresh = "Start empty";
            var choice = backup is null
                ? DialogWindow.Ask(null, _theme, "Your notes file is damaged", $"Anchor found no usable backup. You can start with an empty file. {kept}", fresh, "Close")
                : DialogWindow.Ask(null, _theme, "Your notes file is damaged", $"The newest good backup is from {File.GetLastWriteTime(backup):f}. {kept}", "Restore backup", fresh, "Close");
            if (choice < 0 || choice == (backup is null ? 1 : 2)) return null;
            _backups.ReplaceDamaged(choice == 0 ? backup : null);
            return store.LoadNotes();
        }

        // shortcut: LoadNotes reads the current format only; once a second migration ships, a backup in the older format must be upgraded in a copy first.
        static bool IsUsable(string file) { try { NotesDatabase.Validate(file); new SqliteNoteStore(new NotesDatabase(file)).LoadNotes(); return true; } catch (Exception e) when (e is DatabaseCorruptException or DatabaseTooNewException or SqliteException or IOException) { return false; } }
    }

    // ---- Tray, shortcut and system messages ----

    private void CreateMessageWindow()
    {
        // An invisible window: tray, shortcut and "Explorer restarted" messages need one to arrive at.
        _messages = new HwndSource(new HwndSourceParameters("Anchor messages") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80, Width = 0, Height = 0 });
        _tray = new TrayIcon(_messages.Handle, Environment.ProcessPath!, "Anchor");
        _hotkey = new GlobalHotkey(_messages.Handle);
        _messages.AddHook((nint _, int message, nint wParam, nint lParam, ref bool handled) =>
        {
            handled = _tray!.HandleMessage(message, lParam) || _hotkey!.HandleMessage(message, wParam);
            return 0;
        });
        _tray.Activated += ShowNotes;
        _tray.MenuRequested += OpenTrayMenu;
        _tray.ExplorerRestarted += () => _workspace!.OnDisplaysChanged();
        _hotkey.Pressed += () => _workspace!.Create();
        if (!TryHotkey(_settings.Current.NewNoteHotkey)) _tray.Notify("Shortcut not available", $"{_settings.Current.NewNoteHotkey} is used by another program. Choose another one in Settings.");
    }

    private bool TryHotkey(string keys)
    {
        if (keys.Length == 0) { _hotkey!.Dispose(); return _hotkeyWorks = true; }
        return _hotkeyWorks = KeyChord.TryParse(keys, out var chord) && _hotkey!.Register(chord);
    }

    /// <summary>The notes, or the list of notes if none of them can be seen.</summary>
    private void ShowNotes() { if (!_workspace!.ShowAll()) _workspace.ShowManager(); }

    private void OpenTrayMenu()
    {
        var w = _workspace!;
        var menu = Menus.Of(
            Menus.Item("_New note", () => w.Create(NoteKind.Text), _hotkeyWorks && _settings.Current.DefaultKind == NoteKind.Text ? _settings.Current.NewNoteHotkey : null),
            Menus.Item("New _checklist", () => w.Create(NoteKind.Checklist)),
            new System.Windows.Controls.Separator(),
            Menus.Item("_All notes", () => w.ShowManager()),
            Menus.Item("_Show open notes", ShowNotes, enabled: w.HasOpenNotes),
            Menus.Item("_Hide open notes", w.HideAll, enabled: w.HasOpenNotes),
            Menus.Item("_Recover off-screen notes", () => w.RecoverOffScreen(), enabled: w.HasOpenNotes),
            new System.Windows.Controls.Separator(),
            Menus.Item("Se_ttings", w.ShowSettings),
            Menus.Item("E_xit Anchor", Exit));
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        // Windows closes a tray menu on an outside click only if its owner is the foreground window.
        Anchor.Windows.Display.WindowPlacer.Activate(_messages!.Handle);
        menu.IsOpen = true;
    }

    public SettingsWindow CreateSettingsWindow() => new(_workspace!, _paths, _backups, TryHotkey, _hotkeyWorks);

    private void OnSecondLaunch()
    {
        if (_settings.Current.SecondLaunch == SecondLaunch.NewNote) { _workspace!.Create(); return; }
        _workspace!.ShowAll();
        _workspace.ShowManager();
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => _workspace?.OnDisplaysChanged());
    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) OnDisplaysChanged(sender, e); }

    // ---- Errors ----

    private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log.Error("Unexpected", e.Exception);
        try { _workspace?.FlushEditors(); } catch (Exception again) { _log.Error("Flush after error", again); }
        _ = _saves?.FlushAsync();
        if (++_recentErrors > 3 || _workspace is null) return; // something is badly wrong: let Windows end the process after the save above
        e.Handled = true;
        var reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        reset.Tick += (_, _) => { _recentErrors = 0; reset.Stop(); };
        reset.Start();
        _tray?.Notify("Something went wrong", "Your notes are safe. If this keeps happening, restart Anchor.");
    }

    // ---- Shutdown ----

    private async new void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        while (!await _workspace!.SaveAll())
        {
            var choice = DialogWindow.Ask(null, _theme, "Some changes are not saved", "The notes file cannot be written right now. If you exit, the latest changes are lost.", "Try again", "Exit anyway", "Keep Anchor open");
            if (choice == 1) break;
            if (choice != 0) { _exiting = false; return; }
        }
        _workspace.CloseAllWindows();
        await _saves.FlushAsync();
        Shutdown();
    }

    /// <summary>Swaps in a backup, then starts again so that nothing in memory still belongs to the old data.</summary>
    private bool Restore(string file)
    {
        _exiting = true; // before saving: a daily backup now could remove the very backup that was chosen
        if (!_workspace!.SaveAll().GetAwaiter().GetResult()) { _exiting = false; DialogWindow.Ask(null, _theme, "Nothing was restored", "Your current notes could not be saved first. Try again in a moment.", "OK"); return false; }
        if (!_workspace.TryFile(null, "The backup could not be restored. Your current notes are unchanged.", () => { lock (_backups) _backups.Restore(file); })) { _exiting = false; return false; }
        var args = Environment.GetCommandLineArgs().Skip(1).Where(a => a != StartupRegistration.Argument).ToList();
        ReleaseSystemResources(discard: true);
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false })?.Dispose();
        Environment.Exit(0);
        return true;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Windows is signing out. There is no time for questions or a daily backup, so just write everything now.
        _exiting = true;
        _workspace?.SaveAll().Wait(TimeSpan.FromSeconds(4));
        // Windows closes the windows next. Closing them here first records them as still open, so they return at the next sign-in.
        _workspace?.CloseAllWindows();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseSystemResources(discard: false);
        base.OnExit(e);
    }

    private void ReleaseSystemResources(bool discard)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        _pinning?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _messages?.Dispose();
        _theme?.Dispose();
        if (_saves is not null && !discard) _saves.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        SqliteConnection.ClearAllPools();
        _instance?.Dispose();
        _installedRunning?.Dispose();
    }
}
