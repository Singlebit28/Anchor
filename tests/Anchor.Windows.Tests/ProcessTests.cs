using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Automation;
using Anchor.Core.Models;
using Anchor.Infrastructure;
using Anchor.Infrastructure.Database;

namespace Anchor.Windows.Tests;

/// <summary>The real Anchor.exe as its own process, on a throwaway folder. ANCHOR_EXE points these at a published build.</summary>
public sealed class ProcessTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("anchor-run-").FullName;
    private readonly List<Process> _started = [];
    private static string Exe => Environment.GetEnvironmentVariable("ANCHOR_EXE") ?? Path.Combine(AppContext.BaseDirectory, "Anchor.exe");
    private string Data => Path.Combine(_folder, "data");

    private Process Start(string? exe = null, params string[] args)
    {
        var p = Process.Start(new ProcessStartInfo(exe ?? Exe, args.Length == 0 && exe is null ? ["--data-dir", Data] : args) { UseShellExecute = false })!;
        _started.Add(p);
        return p;
    }

    public void Dispose()
    {
        foreach (var p in _started) { if (!p.HasExited) { p.Kill(); p.WaitForExit(5000); } p.Dispose(); }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    // ---- Seeing and pressing things in the other process ----

    private static async Task<AutomationElement> Find(Process p, string name, ControlType? type = null, int timeoutMs = 10000)
    {
        AutomationElement? found = null;
        var match = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id), new PropertyCondition(AutomationElement.NameProperty, name));
        Condition wanted = type is null ? match : new AndCondition(match, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        var ok = await Ui.Until(() =>
        {
            foreach (var h in WindowsOf(p.Id).Where(Win.IsWindowVisible))
                try { if ((found = AutomationElement.FromHandle(h).FindFirst(TreeScope.Subtree, wanted)) is not null) return true; }
                catch (Exception e) when (e is ElementNotAvailableException or COMException or ArgumentException) { }
            return false;
        }, timeoutMs);
        Assert.True(ok, $"“{name}” did not appear");
        return found!;
    }

    private static async Task Invoke(Process p, string name) => ((InvokePattern)(await Find(p, name)).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static async Task SetTitle(Process p, string title) => ((ValuePattern)(await Find(p, "Note title")).GetCurrentPattern(ValuePattern.Pattern)).SetValue(title);

    private static List<nint> WindowsOf(int pid)
    {
        var list = new List<nint>();
        EnumWindows((h, _) => { GetWindowThreadProcessId(h, out var owner); if (owner == pid) list.Add(h); return true; }, 0);
        return list;
    }

    private static nint MessageWindow(Process p) => WindowsOf(p.Id).Single(h => { var s = new StringBuilder(64); GetWindowTextW(h, s, 64); return s.ToString() == "Anchor messages"; });

    /// <summary>What Windows sends every window when the user signs out.</summary>
    private static void SignOut(Process p) { foreach (var h in WindowsOf(p.Id)) { Win.SendMessageW(h, 0x0011, 0, 0); if (Win.IsWindow(h)) Win.SendMessageW(h, 0x0016, 1, 0); } }

    private IReadOnlyList<Note> Stored(string? data = null) => new SqliteNoteStore(new NotesDatabase(Path.Combine(data ?? Data, "anchor.db"))).LoadNotes();

    /// <summary>A portable copy of the program in its own folder.</summary>
    private string CopyProgram(string name)
    {
        var app = Directory.CreateDirectory(Path.Combine(_folder, name)).FullName;
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Exe)!, "*", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(Path.GetDirectoryName(Exe)!, f) is var rel && rel.Contains("Tests")) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(app, rel))!);
            File.Copy(f, Path.Combine(app, rel), true);
        }
        File.WriteAllText(Path.Combine(app, AppPaths.PortableMarker), "");
        return app;
    }

    // ---- Tests ----

    [Fact]
    public async Task Saved_text_survives_a_crash()
    {
        var p = Start();
        await SetTitle(p, "before the crash");
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "before the crash"), 3000), "not saved in time");
        p.Kill();
        await p.WaitForExitAsync();
        NotesDatabase.Validate(Path.Combine(Data, "anchor.db"));
        p = Start();
        var title = await Find(p, "Note title");
        Assert.Equal("before the crash", ((ValuePattern)title.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
    }

    [Fact]
    public async Task Signing_out_of_Windows_saves_the_last_keystrokes()
    {
        var p = Start();
        await SetTitle(p, "typed a moment ago");
        SignOut(p); // well inside the autosave pause
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "typed a moment ago"), 1000));
        Assert.True(Stored().Single().IsOpen); // so it returns at the next sign-in
    }

    [Fact]
    public async Task A_second_launch_wakes_the_first_and_leaves()
    {
        var first = Start();
        await Find(first, "Note title");
        var second = Start();
        Assert.True(second.WaitForExit(8000), "the second copy kept running");
        Assert.Equal(0, second.ExitCode);
        await Find(first, "Search notes");
        Assert.False(first.HasExited);
    }

    [Fact]
    public async Task The_tray_menu_exits_cleanly_and_the_icon_returns_after_an_Explorer_restart_message()
    {
        var p = Start();
        await SetTitle(p, "goodbye");
        var h = MessageWindow(p);
        Win.PostMessageW(h, RegisterWindowMessageW("TaskbarCreated"), 0, 0); // sent to Anchor alone; Explorer is not touched
        Win.PostMessageW(h, 0x8001, 0, 0x7B);
        await Invoke(p, "Exit Anchor");
        Assert.True(p.WaitForExit(8000), "Anchor did not exit");
        Assert.Equal(0, p.ExitCode);
        Assert.False(File.Exists(Path.Combine(Data, "anchor.db-wal")), "the database was not closed"); // checked before this test opens the file itself
        Assert.Equal("goodbye", Assert.Single(Stored()).Title);
        Assert.DoesNotContain("ERROR", File.ReadAllText(Path.Combine(Data, "logs", "anchor.log")));
    }

    [Fact]
    public async Task A_damaged_file_is_kept_and_the_backup_offered()
    {
        var p = Start();
        await SetTitle(p, "precious");
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "precious"), 3000));
        p.Kill();
        await p.WaitForExitAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var file = Path.Combine(Data, "anchor.db");
        new BackupService(new NotesDatabase(file), Path.Combine(Data, "backups")).Create(Path.Combine(Data, "backups", "good" + BackupService.Extension));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // A killed process can hold its files for a moment longer.
        Assert.True(await Ui.Until(() => { try { File.Delete(file + "-wal"); File.Delete(file + "-shm"); File.Delete(file); return true; } catch (IOException) { return false; } }));
        File.WriteAllBytes(file, [.. Encoding.ASCII.GetBytes("this is not a database, but it is still the user's file ").Concat(new byte[4096])]);

        p = Start();
        await Find(p, "Your notes file is damaged");
        await Invoke(p, "Restore backup");
        Assert.Equal("precious", ((ValuePattern)(await Find(p, "Note title")).GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        var kept = Assert.Single(Directory.GetFiles(Data, "anchor.db.damaged-*"));
        Assert.StartsWith("this is not a database", Encoding.ASCII.GetString(File.ReadAllBytes(kept)));
    }

    [Fact]
    public async Task Notes_that_cannot_be_read_offer_the_newest_readable_backup()
    {
        var p = Start();
        await SetTitle(p, "precious");
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "precious"), 3000));
        p.Kill();
        await p.WaitForExitAsync();
        var (file, backups) = (Path.Combine(Data, "anchor.db"), Path.Combine(Data, "backups"));
        var good = Path.Combine(backups, "good" + BackupService.Extension);
        new BackupService(new NotesDatabase(file), backups).Create(good);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var bad = Path.Combine(backups, "newer" + BackupService.Extension);
        File.Copy(good, bad);
        foreach (var f in new[] { file, bad })
        {
            using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={f};Pooling=False"); c.Open();
            using var k = c.CreateCommand(); k.CommandText = "UPDATE Notes SET CreatedUtc = 'not a time'"; k.ExecuteNonQuery();
        }
        foreach (var f in Directory.GetFiles(backups)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(good, DateTime.UtcNow.AddDays(-1));
        File.SetLastWriteTimeUtc(bad, DateTime.UtcNow);

        p = Start();
        await Find(p, "Your notes file is damaged");
        await Invoke(p, "Restore backup");
        Assert.Equal("precious", ((ValuePattern)(await Find(p, "Note title")).GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        Assert.Single(Directory.GetFiles(Data, "anchor.db.damaged-*"));
    }

    [Fact]
    public async Task The_daily_backup_is_also_made_while_Anchor_stays_open()
    {
        var p = Start();
        await Find(p, "Note title");
        var backups = Path.Combine(Data, "backups");
        string[] Auto() => Directory.Exists(backups) ? Directory.GetFiles(backups, "auto-*" + BackupService.Extension) : [];
        Assert.True(await Ui.Until(() => Auto().Length == 1, 5000));
        File.Delete(Auto()[0]); // as if a new day had begun
        await SetTitle(p, "next day");
        Assert.True(await Ui.Until(() => Auto().Length == 1, 5000), "no backup after midnight");
    }

    [Fact]
    public async Task A_copy_that_Windows_keeps_apart_is_explained()
    {
        // As left by an Anchor that runs as administrator: the lock exists, but this account may not open it.
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Data.ToUpperInvariant())))[..16];
        var access = new MutexSecurity();
        access.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), MutexRights.FullControl, AccessControlType.Allow));
        using var held = MutexAcl.Create(false, $@"Local\Stickly-{id}", out _, access);
        var p = Start();
        await Find(p, "Anchor is already running");
        await Invoke(p, "Close");
        Assert.True(p.WaitForExit(5000));
        Assert.False(File.Exists(Path.Combine(Data, "anchor.db")));
    }

    [Fact]
    public async Task Portable_copy_keeps_to_its_own_folder_and_explains_a_read_only_one()
    {
        var app = CopyProgram("Portable Anchor");
        var exe = Path.Combine(app, "Anchor.exe");
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anchor");
        var hadInstalled = Directory.Exists(installed);

        var info = new DirectoryInfo(app);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateDirectories | FileSystemRights.CreateFiles, AccessControlType.Deny);
        var access = info.GetAccessControl();
        access.AddAccessRule(rule);
        info.SetAccessControl(access);
        try
        {
            var blocked = Start(exe);
            await Find(blocked, "Anchor cannot save here");
            await Invoke(blocked, "Close");
            Assert.True(blocked.WaitForExit(5000));
        }
        finally { access.RemoveAccessRule(rule); info.SetAccessControl(access); }

        var p = Start(exe);
        await SetTitle(p, "on a stick");
        Assert.True(await Ui.Until(() => Stored(Path.Combine(app, AppPaths.PortableFolder)).Any(n => n.Title == "on a stick"), 3000));
        Assert.Equal(hadInstalled, Directory.Exists(installed));
    }

    [Fact]
    public async Task Notes_from_Stickly_wait_until_it_exits_and_then_open()
    {
        var app = CopyProgram("Portable");
        var old = Directory.CreateDirectory(Path.Combine(app, "SticklyData")).FullName;
        var db = new NotesDatabase(Path.Combine(old, "stickly.db"));
        db.Initialize();
        new SqliteNoteStore(db).Save([new Note { Id = Guid.NewGuid(), Title = "from before", IsOpen = true }]);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var exe = Path.Combine(app, "Anchor.exe");
        var data = Path.Combine(app, AppPaths.PortableFolder);

        // Stands in for a running Stickly. Its own thread, because only the thread that took the lock can release it.
        using var held = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var stickly = new Thread(() => { using (new Anchor.Windows.Startup.SingleInstance(old)) { held.Set(); leave.Wait(); } });
        stickly.Start();
        held.Wait();
        try
        {
            var early = Start(exe);
            await Find(early, "Stickly is still running");
            await Invoke(early, "Close");
            Assert.True(early.WaitForExit(5000));
            Assert.False(File.Exists(Path.Combine(data, "anchor.db")));
        }
        finally { leave.Set(); stickly.Join(); }

        var p = Start(exe);
        Assert.Equal("from before", ((ValuePattern)(await Find(p, "Note title")).GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        Assert.Equal("from before", Assert.Single(Stored(data)).Title);
    }

    [Fact]
    public async Task Restoring_a_backup_from_Settings_swaps_the_notes_and_restarts()
    {
        var p = Start();
        await SetTitle(p, "old");
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "old"), 3000));
        // The oldest of seven automatic backups: one more would push it out, so the daily backup must not run during a restore.
        var folder = Path.Combine(Data, "backups");
        var today = Path.Combine(folder, $"auto-{DateTime.Now:yyyy-MM-dd}{BackupService.Extension}");
        Assert.True(await Ui.Until(() => File.Exists(today), 5000));
        string Auto(int day) => Path.Combine(folder, $"auto-2020-01-0{day}{BackupService.Extension}");
        var backup = Auto(1);
        new BackupService(new NotesDatabase(Path.Combine(Data, "anchor.db")), folder).Create(backup);
        for (var day = 2; day <= 7; day++) File.Copy(backup, Auto(day));
        await SetTitle(p, "new");
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Title == "new"), 3000));
        await Task.Delay(500);
        File.Delete(today); // as if a new day had begun
        Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B);
        await Invoke(p, "Settings");
        ((SelectionItemPattern)(await Find(p, "Data", ControlType.TabItem)).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        await Invoke(p, "Restore…");
        await AnswerFileDialog(p, backup);
        await Find(p, "Replace all current notes with this backup?");
        await Invoke(p, "Restore");
        Assert.True(p.WaitForExit(10000), "the old copy did not leave");

        Process? again = null;
        Assert.True(await Ui.Until(() => (again = Process.GetProcessesByName("Anchor").FirstOrDefault(x => x.StartTime > p.StartTime && x.MainModule?.FileName == Path.GetFullPath(Exe))) is not null, 8000), "Anchor did not come back");
        _started.Add(again!);
        Assert.Equal("old", ((ValuePattern)(await Find(again!, "Note title")).GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        Assert.Equal("old", Assert.Single(Stored()).Title);
        var safety = Assert.Single(Directory.GetFiles(folder, "before-restore-*"));
        Assert.Equal("new", Assert.Single(new SqliteNoteStore(new NotesDatabase(safety)).LoadNotes()).Title);
    }

    /// <summary>The published 1.0.x makes the notes, this version upgrades them, and the old one must then leave them alone.</summary>
    [OldVersion]
    public async Task Notes_of_the_published_version_are_upgraded_and_it_refuses_the_new_file()
    {
        var old = Environment.GetEnvironmentVariable("ANCHOR_OLD_EXE")!;
        var file = Path.Combine(Data, "anchor.db");
        string Rows(string sql, string? path = null)
        {
            using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path ?? file};Pooling=False"); c.Open();
            using var k = c.CreateCommand(); k.CommandText = sql;
            using var r = k.ExecuteReader();
            var all = new StringBuilder();
            while (r.Read()) { for (var i = 0; i < r.FieldCount; i++) all.Append(r.GetValue(i)).Append('|'); all.Append('\n'); }
            return all.ToString();
        }
        async Task Leave(Process p) { SignOut(p); if (!p.WaitForExit(3000)) p.Kill(); await p.WaitForExitAsync(); }

        var p = Start(old, "--data-dir", Data);
        await SetTitle(p, "typed in the old version");
        Assert.True(await Ui.Until(() => Rows("SELECT Title FROM Notes").Contains("typed in the old version"), 3000));
        await Leave(p);
        Assert.Equal("1|\n", Rows("PRAGMA user_version"));
        Rows($"""
            INSERT INTO Notes SELECT '{Guid.NewGuid():N}', 'list', 1, 1, CreatedUtc, ModifiedUtc, NULL, 0 FROM Notes;
            INSERT INTO Blocks SELECT Id, 0, '{Guid.NewGuid():N}', 'done', '0,4,1', 1, 0 FROM Notes WHERE Title = 'list';
            INSERT INTO Blocks SELECT Id, 1, '{Guid.NewGuid():N}', '', '', 0, 1 FROM Notes WHERE Title = 'list';
            INSERT INTO Blocks SELECT Id, 2, '{Guid.NewGuid():N}', 'open', '', 0, 0 FROM Notes WHERE Title = 'list';
            INSERT INTO NotePreferences SELECT Id, 3, 18, 0.8, 1, 0 FROM Notes WHERE Title = 'list';
            """);
        p = Start(old, "--data-dir", Data); // the old version accepts these rows as its own
        await Find(p, "Note title");
        await Leave(p);

        const string content = "SELECT * FROM (SELECT Id, Title, Kind, HideCompleted, CreatedUtc, ModifiedUtc, DeletedUtc FROM Notes ORDER BY Id); ";
        string[] all = [content, "SELECT * FROM Blocks ORDER BY NoteId, Position", "SELECT * FROM NotePreferences ORDER BY NoteId", "SELECT * FROM PinningStates ORDER BY NoteId"];
        var before = all.Select(q => Rows(q)).ToList();
        p = Start();
        await Find(p, "Note title");
        await Leave(p);
        Assert.Equal("2|\n", Rows("PRAGMA user_version"));
        Assert.Equal(before, all.Select(q => Rows(q)));
        var safety = Assert.Single(Directory.GetFiles(Path.Combine(Data, "backups"), "before-upgrade-*" + BackupService.Extension));
        Assert.Equal("1|\n", Rows("PRAGMA user_version", safety));
        Assert.Equal(before, all.Select(q => Rows(q, safety)));

        var store = new SqliteNoteStore(new NotesDatabase(file));
        var note = store.LoadNotes().Single(n => n.Title == "list");
        store.Save([note with { Input = InputMode.Both, Ink = InkDocument.Loaded([new InkStroke(Guid.NewGuid(), InkKind.Pen, 0, 2, [InkPoint.At(10, 10, 0.5), InkPoint.At(90, 40, 0.5)])]) }]);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var bytes = File.ReadAllBytes(file);
        p = Start(old, "--data-dir", Data);
        await Find(p, "These notes need a newer Anchor");
        await Invoke(p, "Close");
        Assert.True(p.WaitForExit(5000));
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Single(new SqliteNoteStore(new NotesDatabase(file)).LoadInk(note.Id).Strokes);
    }

    [Fact]
    public async Task Ticks_made_by_a_screen_reader_are_stored()
    {
        var p = Start();
        async Task Toggle(string name, ControlType type) => ((TogglePattern)(await Find(p, name, type)).GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        await SetTitle(p, "list");
        await Invoke(p, "More options");
        await Toggle("Compact", ControlType.MenuItem);
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Appearance.Compact), 3000), "menu tick was not stored");

        Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B);
        await Invoke(p, "New checklist");
        await Toggle("Empty task", ControlType.CheckBox);
        Assert.True(await Ui.Until(() => Stored().Any(n => n.Document.Blocks.Any(b => b.Done)), 3000), "task tick was not stored");

        Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B);
        await Invoke(p, "Settings");
        await Toggle("Exit when I close the last note", ControlType.CheckBox);
        Assert.True(await Ui.Until(() => new SqliteNoteStore(new NotesDatabase(Path.Combine(Data, "anchor.db"))).LoadSettings().ExitWhenLastNoteCloses, 3000), "setting was not stored");
    }

    [Fact]
    public async Task Export_and_backup_write_the_chosen_files()
    {
        var p = Start();
        await SetTitle(p, "Groceries");
        await Invoke(p, "More options");
        ((ExpandCollapsePattern)(await Find(p, "Export", ControlType.MenuItem)).GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        await Invoke(p, "Markdown (.md)…");
        var exported = Path.Combine(_folder, "out.md");
        await AnswerFileDialog(p, exported);
        Assert.True(await Ui.Until(() => File.Exists(exported) && File.ReadAllText(exported).Contains("Groceries"), 5000), "nothing was exported");

        Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B);
        await Invoke(p, "Settings");
        ((SelectionItemPattern)(await Find(p, "Data", ControlType.TabItem)).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        await Invoke(p, "Back up now…");
        var backup = Path.Combine(_folder, "mine" + BackupService.Extension);
        await AnswerFileDialog(p, backup);
        await Find(p, "Backup complete and checked");
        Assert.Equal("Groceries", Assert.Single(new SqliteNoteStore(new NotesDatabase(backup)).LoadNotes()).Title);
    }

    /// <summary>Types a full path into Windows' own Open or Save dialog and presses its main button.</summary>
    private static async Task AnswerFileDialog(Process p, string path)
    {
        // The name box is 1148 when opening and 1001 when saving.
        var box = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"), new PropertyCondition(AutomationElement.AutomationIdProperty, "1001")));
        AutomationElement? name = null;
        nint dialog = 0;
        Assert.True(await Ui.Until(() => WindowsOf(p.Id).Where(h => Win.IsWindowVisible(h) && GetDlgItem(h, 1) != 0).Any(h => (name = AutomationElement.FromHandle(dialog = h).FindFirst(TreeScope.Descendants, box)) is not null), 8000), "no file dialog");
        ((ValuePattern)name!.GetCurrentPattern(ValuePattern.Pattern)).SetValue(path);
        Win.PostMessageW(dialog, 0x0111, 1, GetDlgItem(dialog, 1));
    }

    [Theory, InlineData("ctrl+alt+n", "Ctrl+Alt+N"), InlineData("Win+Shift+F5", "Shift+Win+F5"), InlineData("Shift+N", null), InlineData("Ctrl+", null), InlineData("Ctrl+A+B", null), InlineData("", null)]
    public void Shortcuts_are_read_strictly(string text, string? expected) => Assert.Equal(expected, Hotkeys.KeyChord.TryParse(text, out var c) ? c.ToString() : null);

    [Fact]
    public async Task The_global_shortcut_message_makes_a_note()
    {
        var p = Start();
        await Find(p, "Note title");
        Win.PostMessageW(MessageWindow(p), 0x0312, 0x5354, 0); // what Windows sends when the shortcut is pressed
        Assert.True(await Ui.Until(() => Stored().Count == 2, 5000));
    }

    // ---- Hands-on checks of the real program, see FeatureChecks ----

    [FeatureChecks.Feature]
    public async Task Features_of_the_running_program()
    {
        var report = Environment.GetEnvironmentVariable("ANCHOR_FEATURES")!;
        void Check(string what, bool ok, string detail = "") => File.AppendAllText(report, $"{(ok ? "PASS" : "FAIL")}  (program) {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}\n");
        var file = Path.Combine(Data, "anchor.db");
        void Settings(Func<AppSettings, AppSettings> f) { var s = new SqliteNoteStore(new NotesDatabase(file)); s.SaveSettings(f(s.LoadSettings())); }
        nint[] Notes(Process p) => [.. WindowsOf(p.Id).Where(h => Win.IsWindowVisible(h) && AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Note title")) is not null)];
        async Task Stop(Process p) { Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B); await Invoke(p, "Exit Anchor"); Assert.True(p.WaitForExit(8000), "did not exit"); }
        async Task Try(string area, Func<Task> body) { try { await body(); } catch (Exception e) { File.AppendAllText(report, $"STOP  (program) {area}: {e.GetType().Name} {e.Message.ReplaceLineEndings(" ")}\n"); } }

        Directory.CreateDirectory(Data);
        new NotesDatabase(file).Initialize(() => { });
        Settings(s => s with { NewNoteHotkey = "Ctrl+Shift+F11" });
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var p = Start();
        await SetTitle(p, "first");
        var note = Notes(p).Single();
        await Ui.Run(async () =>
        {
            using var cover = new Peer("Cover"); await cover.Ready;
            cover.Do("move 0 0 1900 1150");
            await Win.EarnFocusRights(); await cover.Front(); await Task.Delay(300);
            await Try("tray", async () =>
            {
                Check("setup: the note is covered", Win.Z(cover.Handle) < Win.Z(note));
                Win.AllowSetForegroundWindow(p.Id);
                Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x400); await Task.Delay(700);
                Check("Clicking the tray icon brings covered notes into view", Win.Z(note) < Win.Z(cover.Handle), "nothing visible happens");
            });
            await Try("second launch", async () =>
            {
                await Win.EarnFocusRights(); await cover.Front(); await Task.Delay(200);
                Start().WaitForExit(8000); await Task.Delay(800);
                Check("Starting Anchor again brings the notes into view", Win.Z(note) < Win.Z(cover.Handle), "only the notes list opens; the notes stay covered");
                var list = WindowsOf(p.Id).FirstOrDefault(h => Win.IsWindowVisible(h) && h != note);
                Check("Starting Anchor again shows something in front", list != 0 && Win.Z(list) < Win.Z(cover.Handle));
            });
            await Try("shortcut", async () =>
            {
                await Win.EarnFocusRights(); await cover.Front(); await Task.Delay(300);
                var before = Notes(p);
                Assert.True(Win.GetForegroundWindow() == cover.Handle);
                Chord(0x11, 0x10, 0x7A); await Task.Delay(1200);
                var made = Notes(p).Except(before).ToList();
                Check("The real global shortcut makes a note from another program", made.Count == 1, $"{made.Count} new");
                Check("That note is in front and ready to type in", made.Count == 1 && Win.GetForegroundWindow() == made[0]);
            });
            await Try("tray menu", async () =>
            {
                await Win.EarnFocusRights(); await cover.Front(); await Task.Delay(300);
                var before = Notes(p); Win.AllowSetForegroundWindow(p.Id);
                Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B); await Invoke(p, "New checklist"); await Task.Delay(700);
                var made = Notes(p).Except(before).ToList();
                Check("A new note from the tray menu is in front", made.Count == 1 && Win.Z(made[0]) < Win.Z(cover.Handle));
            });
        });
        await Try("restart rules", async () =>
        {
            await Stop(p); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Check("Notes are still marked open after Exit", Stored().Count(n => n.IsOpen) >= 1);
            Settings(s => s with { RestoreNotes = false, SecondLaunch = SecondLaunch.NewNote, ExitWhenLastNoteCloses = true });
            p = Start(); await Find(p, "Search notes");
            Check("With 'reopen notes' off, only the list opens", Notes(p).Length == 0);
            Start().WaitForExit(8000); await Task.Delay(900);
            Check("With 'create a new note', a second start makes one", Notes(p).Length == 1, $"{Notes(p).Length}");
            await SetTitle(p, "second"); await Invoke(p, "Close note");
            Check("'Exit when I close the last note' exits", p.WaitForExit(6000), "the program keeps running");
            if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); }
            Settings(s => s with { RestoreNotes = true, ExitWhenLastNoteCloses = false });
            foreach (var n in Stored()) new SqliteNoteStore(new NotesDatabase(file)).Save([n with { IsOpen = false }]);
            p = Start(null, "--data-dir", Data, "--startup"); await Task.Delay(2500);
            Check("Starting at sign-in with nothing open stays quiet", !WindowsOf(p.Id).Any(h => Win.IsWindowVisible(h) && Win.Z(h) < int.MaxValue && Notes(p).Contains(h)));
            await Stop(p);
        });
        await Try("export all", async () =>
        {
            p = Start(null, "--data-dir", Data); await Find(p, "Search notes");
            Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B); await Invoke(p, "Settings");
            ((SelectionItemPattern)(await Find(p, "Data", ControlType.TabItem)).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            await Find(p, "Open data folder", ControlType.Button); await Find(p, "Open Trash", ControlType.Button);
            await Invoke(p, "Open Trash");
            Check("Open Trash from Settings", (await Find(p, "Trash (0)")) is not null);
            ((SelectionItemPattern)(await Find(p, "About", ControlType.TabItem)).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            var licences = (await Find(p, "Third-party licences", ControlType.Edit)).GetCurrentPattern(ValuePattern.Pattern) as ValuePattern;
            Check("About shows the licences", licences!.Current.Value.Length > 1000);
        });
    }

    [FeatureChecks.Feature]
    public async Task Export_all_of_the_running_program()
    {
        var report = Environment.GetEnvironmentVariable("ANCHOR_FEATURES")!;
        var p = Start(); await SetTitle(p, "one"); 
        Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B); await Invoke(p, "Settings");
        ((SelectionItemPattern)(await Find(p, "Data", ControlType.TabItem)).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        var export = WindowsOf(p.Id).Where(Win.IsWindowVisible).SelectMany(h => AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()).Where(b => b.Current.Name.Contains("Markdown")).ToList();
        await Invoke(p, Assert.Single(export).Current.Name);
        nint dialog = 0;
        Assert.True(await Ui.Until(() => (dialog = WindowsOf(p.Id).FirstOrDefault(h => Win.IsWindowVisible(h) && GetDlgItem(h, 1) != 0)) != 0, 8000), "no folder dialog");
        await Task.Delay(800);
        var box = AutomationElement.FromHandle(dialog).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), new PropertyCondition(AutomationElement.AutomationIdProperty, "1152")));
        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(_folder);
        Win.PostMessageW(dialog, 0x0111, 1, GetDlgItem(dialog, 1));
        bool Done() => Directory.GetDirectories(_folder, "Anchor export *", SearchOption.AllDirectories).SelectMany(d => Directory.GetFiles(d, "*.md")).Any(f => File.ReadAllText(f).Contains("one"));
        // The first press may only open the typed folder inside the dialog, so press again if it is still there.
        for (var i = 0; i < 3 && !await Ui.Until(Done, 2000); i++) if (Win.IsWindow(dialog)) Win.PostMessageW(dialog, 0x0111, 1, GetDlgItem(dialog, 1));
        var texts = WindowsOf(p.Id).Where(Win.IsWindowVisible).Select(h => { var t = new StringBuilder(80); GetWindowTextW(h, t, 80); return t.ToString(); });
        File.AppendAllText(report, $"{(Done() ? "PASS" : "FAIL")}  (program) Export all as Markdown  [dialog open: {Win.IsWindow(dialog)}; box: {(Win.IsWindow(dialog) ? ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value : "")}; windows: {string.Join(", ", texts)}; folders: {string.Join(", ", Directory.GetDirectories(_folder).Select(Path.GetFileName))}]\n");
    }

    [FeatureChecks.Feature]
    public async Task Memory_of_the_running_program()
    {
        var report = Environment.GetEnvironmentVariable("ANCHOR_FEATURES")!;
        var p = Start(); await Find(p, "Note title");
        foreach (var kind in new[] { "New note", "New checklist" })
        {
            var line = "";
            for (var round = 0; round <= 3; round++)
            {
                for (var i = 0; i < (round == 0 ? 5 : 25); i++)
                {
                    var before = WindowsOf(p.Id).Where(Win.IsWindowVisible).ToHashSet();
                    Win.PostMessageW(MessageWindow(p), 0x8001, 0, 0x7B); await Invoke(p, kind);
                    nint made = 0;
                    Assert.True(await Ui.Until(() => (made = WindowsOf(p.Id).FirstOrDefault(h => Win.IsWindowVisible(h) && !before.Contains(h) && Win.Z(h) < int.MaxValue && (Win.GetWindowLongPtrW(h, -16) & 0x40000) != 0)) != 0), "no new note");
                    await Task.Delay(60);
                    Win.PostMessageW(made, 0x10, 0, 0);
                    Assert.True(await Ui.Until(() => !Win.IsWindow(made)), "note did not close");
                }
                await Task.Delay(1500); p.Refresh();
                line += $"{(round == 0 ? "start" : "+" + round * 25)}: {p.PrivateMemorySize64 / 1048576} MB private, {p.WorkingSet64 / 1048576} MB working set, {p.HandleCount} handles; ";
            }
            File.AppendAllText(report, $"DATA  (program) {kind}, opened and closed: {line}\n");
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct KEY { public uint Type, Align; public int Vk; public uint Flags, Time, Pad; public nint Extra, More; }
    [DllImport("user32")] private static extern uint SendInput(uint n, KEY[] i, int size);
    private static void Chord(params int[] vk)
    {
        KEY[] all = [.. vk.Select(k => new KEY { Type = 1, Vk = k }), .. vk.Reverse().Select(k => new KEY { Type = 1, Vk = k, Flags = 2 })];
        Assert.Equal(40, Marshal.SizeOf<KEY>());
        SendInput((uint)all.Length, all, 40);
    }

    [DllImport("user32")] private static extern nint GetDlgItem(nint dialog, int id);
    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string s);
}

/// <summary>Reports the test as skipped, not passed, without a published older version.</summary>
sealed class OldVersionAttribute : FactAttribute
{
    public OldVersionAttribute() { if (Environment.GetEnvironmentVariable("ANCHOR_OLD_EXE") is null) Skip = "Set ANCHOR_OLD_EXE to a published Anchor 1.0.x."; }
}
