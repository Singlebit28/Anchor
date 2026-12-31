using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Anchor.Core.Models;
using Anchor.Core.Services;
using Anchor.Infrastructure;
using Anchor.Infrastructure.Database;

namespace Anchor.IntegrationTests;

[Collection("Database")]
public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("anchor-test-").FullName;
    private readonly NotesDatabase _db;
    private readonly BackupService _backups;

    public DatabaseTests()
    {
        _db = new NotesDatabase(Path.Combine(_dir, "anchor.db"));
        _backups = new BackupService(_db, Path.Combine(_dir, "backups"));
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }

    private SqliteNoteStore Store() { _db.Initialize(); return new SqliteNoteStore(_db); }

    private static Note Rich()
    {
        var now = DateTimeOffset.UtcNow;
        var bold = DocumentBlock.New().WithText("bold नमस्ते 😀", [new(0, 4, TextStyle.Bold | TextStyle.Underline)]) with { Done = true };
        return new Note
        {
            Id = Guid.NewGuid(), Title = "O'Brien; DROP TABLE Notes;--", Kind = NoteKind.Checklist, HideCompleted = true, IsOpen = true,
            Document = new NoteDocument([bold, DocumentBlock.New(), DocumentBlock.New("same"), DocumentBlock.New("same")]).ForChecklist(),
            Created = now, Modified = now.AddMinutes(1),
            Appearance = new() { Color = NoteColor.Sage, FontSize = 18, Opacity = 0.8, Compact = true, Frosted = true },
            Pin = new(PinMode.Window, true, new(true, false, 12.5, 40), "chrome.exe"),
            Placements = ImmutableDictionary<PinMode, WindowPlacement>.Empty.Add(PinMode.Floating, new("A", 1.5, 2, 340, 420)).Add(PinMode.Desktop, new("B", 5, 6, 300, 200)),
        };
    }

    private static void AssertSame(Note a, Note b)
    {
        Assert.Equal(a.Document, b.Document);
        Assert.Equal(a.Placements.OrderBy(x => x.Key), b.Placements.OrderBy(x => x.Key));
        Assert.Equal(a with { Document = b.Document, Placements = b.Placements }, b);
    }

    [Fact]
    public void Everything_about_a_note_survives_reopening()
    {
        var n = Rich();
        Store().Save([n]);
        SqliteConnection.ClearAllPools();
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Fact]
    public void Edits_trash_and_permanent_deletion_persist()
    {
        var store = Store();
        var n = Rich();
        store.Save([n]);
        n = n with { Document = n.Document.Remove(n.Document.Blocks[2].Id), Deleted = DateTimeOffset.UtcNow };
        store.Save([n]);
        AssertSame(n, Store().LoadNotes().Single());
        store.Save([n = n with { Deleted = null }]);
        Assert.Null(Store().LoadNotes().Single().Deleted);
        store.DeletePermanently([n.Id]);
        Assert.Empty(Store().LoadNotes());
        using var c = _db.Open(); using var k = c.CreateCommand();
        k.CommandText = "SELECT (SELECT COUNT(*) FROM Blocks) + (SELECT COUNT(*) FROM WindowStates) + (SELECT COUNT(*) FROM PinningStates)";
        Assert.Equal(0L, k.ExecuteScalar());
    }

    [Fact]
    public void Settings_persist_and_damaged_settings_fall_back()
    {
        var s = new AppSettings { Theme = ThemeChoice.Dark, NewNoteHotkey = "Ctrl+Alt+J", DefaultAppearance = new() { FontSize = 20 } };
        Store().SaveSettings(s);
        Assert.Equal(s, Store().LoadSettings());
        using (var c = _db.Open()) { using var k = c.CreateCommand(); k.CommandText = "UPDATE AppSettings SET Value = '{oops'"; k.ExecuteNonQuery(); }
        Assert.Equal(new AppSettings(), Store().LoadSettings());
    }

    [Theory]
    [InlineData("""{"NewNoteHotkey":null}""")]
    [InlineData("""{"DefaultAppearance":null}""")]
    [InlineData("""{"DefaultKind":7,"SecondLaunch":7,"Theme":7,"Motion":7,"DefaultPinMode":7,"TargetClosed":7,"DefaultAppearance":{"Color":99}}""")]
    public void Settings_with_impossible_values_fall_back(string json)
    {
        Store();
        Sql(_db.Path, $"INSERT INTO AppSettings VALUES ('settings', '{json}')");
        Assert.Equal(new AppSettings(), Store().LoadSettings());
    }

    [Fact]
    public void Initializing_twice_is_harmless_and_newer_data_is_refused()
    {
        _db.Initialize(); _db.Initialize();
        using (var c = _db.Open()) { using var k = c.CreateCommand(); k.CommandText = "PRAGMA user_version = 999"; k.ExecuteNonQuery(); }
        Assert.Throws<DatabaseTooNewException>(() => _db.Initialize());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_damaged_database_is_reported_kept_and_recoverable(bool fromBackup)
    {
        var n = Rich();
        Store().Save([n]);
        var backup = Path.Combine(_dir, "b" + BackupService.Extension);
        _backups.Create(backup);
        SqliteConnection.ClearAllPools();
        var garbage = "this is not a database, but it might matter to someone"u8.ToArray();
        File.WriteAllBytes(_db.Path, garbage);

        Assert.Throws<DatabaseCorruptException>(() => _db.Initialize());
        Assert.Equal(garbage, File.ReadAllBytes(_db.Path));
        var kept = _backups.ReplaceDamaged(fromBackup ? backup : null);
        Assert.Equal(garbage, File.ReadAllBytes(kept));
        var notes = Store().LoadNotes();
        if (fromBackup) AssertSame(n, notes.Single()); else Assert.Empty(notes);
    }

    [Fact]
    public void Restore_brings_back_old_data_and_keeps_a_safety_copy()
    {
        var store = Store();
        var first = Rich();
        store.Save([first]);
        var file = Path.Combine(_dir, "manual" + BackupService.Extension);
        _backups.Create(file);
        var second = Rich() with { Id = Guid.NewGuid() };
        store.Save([second]);

        var safety = _backups.Restore(file);
        AssertSame(first, Store().LoadNotes().Single());
        _backups.Restore(safety);
        Assert.Equal(2, Store().LoadNotes().Count);
    }

    [Fact]
    public void A_bad_backup_is_rejected_and_current_data_is_untouched()
    {
        Store().Save([Rich()]);
        var text = Path.Combine(_dir, "bad.txt"); File.WriteAllText(text, new string('x', 5000));
        var foreign = Path.Combine(_dir, "foreign.db");
        using (var c = new SqliteConnection($"Data Source={foreign};Pooling=False")) { c.Open(); using var k = c.CreateCommand(); k.CommandText = "CREATE TABLE T(x); PRAGMA user_version = 1"; k.ExecuteNonQuery(); }
        var empty = Path.Combine(_dir, "empty.db"); File.WriteAllBytes(empty, []);
        foreach (var bad in new[] { text, foreign, empty }) Assert.Throws<DatabaseCorruptException>(() => _backups.Restore(bad));
        Assert.Single(Store().LoadNotes());
    }

    [Theory]
    [InlineData("UPDATE Notes SET CreatedUtc = 'not a time'")]
    [InlineData("DROP TABLE NotePreferences")]
    public void A_backup_that_cannot_be_read_back_is_undone(string damage)
    {
        var n = Rich();
        Store().Save([n]);
        var file = Path.Combine(_dir, "edited" + BackupService.Extension);
        _backups.Create(file);
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False")) { c.Open(); using var k = c.CreateCommand(); k.CommandText = damage; k.ExecuteNonQuery(); }

        NotesDatabase.Validate(file); // SQLite itself finds nothing wrong with it
        Assert.ThrowsAny<Exception>(() => _backups.Restore(file));
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Theory]
    [InlineData("CREATE TRIGGER T AFTER INSERT ON Blocks BEGIN UPDATE Blocks SET Text = ''; END")] // would silently empty every later save
    [InlineData("CREATE VIEW V AS SELECT * FROM Notes")]
    [InlineData("CREATE VIRTUAL TABLE V USING fts5(x)")]
    public void A_file_with_code_in_it_is_refused(string code)
    {
        var n = Rich();
        Store().Save([n]);
        var file = Path.Combine(_dir, "edited" + BackupService.Extension);
        _backups.Create(file);
        Sql(file, code);
        Assert.Throws<DatabaseCorruptException>(() => _backups.Restore(file));
        AssertSame(n, Store().LoadNotes().Single());
        Sql(_db.Path, code);
        Assert.Throws<DatabaseCorruptException>(() => _db.Initialize());
    }

    [Theory]
    [InlineData("UPDATE Notes SET CreatedUtc = 'not a time'")]
    [InlineData("UPDATE Blocks SET Id = 'x'")]
    [InlineData("DROP TABLE NotePreferences")]
    public void An_unreadable_row_is_reported_as_damage(string damage)
    {
        Store().Save([Rich() with { Document = new([DocumentBlock.New("one")]) }]);
        Sql(_db.Path, damage);
        Assert.Throws<DatabaseCorruptException>(() => Store().LoadNotes());
    }

    [Theory]
    // Keeps only the last line of every note saved later, without an error.
    [InlineData("DROP TABLE Blocks; CREATE TABLE Blocks (NoteId TEXT NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE, Position INTEGER NOT NULL, Id TEXT NOT NULL, Text TEXT NOT NULL, Format TEXT NOT NULL DEFAULT '', Done INTEGER NOT NULL DEFAULT 0, Spacer INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (NoteId, Position), UNIQUE (NoteId) ON CONFLICT REPLACE) WITHOUT ROWID")]
    // One missing space, and the table has no key any more.
    [InlineData("PRAGMA writable_schema = ON; UPDATE sqlite_master SET sql = replace(sql, 'TEXT PRIMARY KEY', 'TEXTPRIMARY KEY') WHERE name = 'NotePreferences'")]
    public void A_backup_whose_tables_have_other_rules_is_refused(string change)
    {
        var n = Rich();
        Store().Save([n]);
        var file = Path.Combine(_dir, "edited" + BackupService.Extension);
        _backups.Create(file);
        Sql(file, change);
        Assert.Throws<DatabaseCorruptException>(() => _backups.Restore(file));
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Fact]
    public void Permanently_deleted_text_is_wiped_from_the_file()
    {
        const string secret = "wipe-me-0451";
        var store = Store();
        var (n, other) = (Rich() with { Title = secret, Document = new([DocumentBlock.New(secret), DocumentBlock.New(new string('x', 20000) + secret)]) }, Rich());
        store.Save([n, other]);
        Sql(_db.Path, "PRAGMA wal_checkpoint(TRUNCATE)");
        Assert.True(Holds());
        store.DeletePermanently([n.Id]);
        Assert.False(Holds()); // at once, while the database is still open
        AssertSame(other, Store().LoadNotes().Single());

        bool Holds() => Suffixes.Any(s =>
        {
            using var f = new FileStream(_db.Path + s, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var all = new MemoryStream();
            f.CopyTo(all);
            return all.ToArray().AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(secret)) >= 0;
        });
    }

    private static void Sql(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open();
        using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery();
    }

    [Fact]
    public void Daily_backup_runs_once_and_prunes_only_automatic_files()
    {
        Store();
        Directory.CreateDirectory(Path.Combine(_dir, "backups"));
        for (var d = 1; d <= 9; d++) File.WriteAllText(Path.Combine(_dir, "backups", $"auto-2020-01-0{d}{BackupService.Extension}"), "");
        var manual = _backups.CreateSafety("before-restore");
        var (left, fresh) = (manual + ".1.tmp", manual + ".2.tmp"); // left by a backup that was cut off, and one still being written
        File.WriteAllText(left, ""); File.WriteAllText(fresh, "");
        File.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddDays(-2));
        Assert.True(_backups.CreateDaily());
        Assert.False(_backups.CreateDaily());
        Assert.Equal(7, Directory.GetFiles(Path.Combine(_dir, "backups"), "auto-*").Length);
        Assert.True(File.Exists(manual));
        Assert.Equal((false, true), (File.Exists(left), File.Exists(fresh)));
    }

    [Fact]
    public async Task A_locked_database_fails_visibly_and_the_save_succeeds_later()
    {
        var store = Store();
        await using var q = new SaveQueue(store);
        var n = Rich();
        using (var c = _db.Open())
        {
            using var hold = c.BeginTransaction();
            q.Enqueue(n);
            Assert.False(await q.FlushAsync());
        }
        Assert.True(await q.FlushAsync());
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Fact]
    public void Killing_a_transaction_midway_leaves_the_previous_version()
    {
        var store = Store();
        var n = Rich();
        store.Save([n]);
        // A duplicate block ID breaks the UNIQUE rule after rows were already deleted and rewritten.
        using (var c = _db.Open())
        {
            using var t = c.BeginTransaction(); using var k = c.CreateCommand(); k.Transaction = t;
            k.CommandText = "DELETE FROM Blocks"; k.ExecuteNonQuery();
        } // disposed without commit, as a crash would
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Fact]
    public void Large_note_and_many_notes_stay_fast()
    {
        var store = Store();
        var big = new Note { Id = Guid.NewGuid(), Document = new(Enumerable.Range(0, 5000).Select(i => DocumentBlock.New("line " + i))) };
        var sw = Stopwatch.StartNew(); store.Save([big]); var save = sw.ElapsedMilliseconds;
        store.Save([.. Enumerable.Range(0, 100).Select(_ => Rich())]);
        sw.Restart(); Assert.Equal(101, Store().LoadNotes().Count);
        Assert.True(save < 1000 && sw.ElapsedMilliseconds < 1000, $"save {save} ms, load {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Paths_choose_portable_or_installed_and_reject_unwritable_places()
    {
        Assert.False(AppPaths.Resolve(_dir).IsPortable);
        File.WriteAllText(Path.Combine(_dir, AppPaths.PortableMarker), "");
        var p = AppPaths.Resolve(_dir);
        Assert.Equal(Path.Combine(_dir, "AnchorData"), p.Root);
        p.Prepare();
        Assert.Empty(Directory.GetFiles(p.Root));
        File.WriteAllText(Path.Combine(_dir, "file"), "");
        Assert.ThrowsAny<IOException>(() => AppPaths.Resolve(_dir, Path.Combine(_dir, "file", "sub")).Prepare());
    }

    // ---- Notes from the time the app was called Stickly ----

    private static readonly string[] Suffixes = ["", "-wal"];

    /// <summary>An old data folder whose newest note is only in the -wal file, as after a crash or power cut.</summary>
    private AppPaths OldFolder(Note old, Note newest)
    {
        var live = new NotesDatabase(Path.Combine(_dir, "live.db"));
        live.Initialize();
        var store = new SqliteNoteStore(live);
        store.Save([old]);
        store.SaveSettings(new AppSettings { Theme = ThemeChoice.Dark });
        SqliteConnection.ClearAllPools();
        File.WriteAllText(Path.Combine(_dir, AppPaths.PortableMarker), "");
        var paths = AppPaths.Resolve(_dir);
        Directory.CreateDirectory(Path.Combine(paths.LegacyRoot, "backups"));
        new BackupService(live, "").Create(Path.Combine(paths.LegacyRoot, "backups", "auto-2020-01-01.sticklybackup"));
        SqliteConnection.ClearAllPools();
        using (live.Open())
        {
            store.Save([newest]);
            foreach (var s in Suffixes) File.Copy(live.Path + s, paths.LegacyDatabase + s);
        }
        paths.Prepare();
        return paths;
    }

    [Fact]
    public void Notes_from_Stickly_come_over_once_and_the_originals_stay()
    {
        var (a, b) = (Rich(), Rich());
        var paths = OldFolder(a, b);
        var before = Suffixes.Select(s => File.ReadAllBytes(paths.LegacyDatabase + s)).ToArray();
        Assert.True(before[1].Length > 0);
        File.WriteAllText(paths.Database + "-wal", "left by an interrupted copy");
        File.WriteAllText(Path.Combine(paths.Root, "migrating.tmp"), "left by an interrupted copy");

        Assert.True(LegacyData.IsWaiting(paths));
        LegacyData.Copy(paths);

        var db = new NotesDatabase(paths.Database);
        db.Initialize();
        var store = new SqliteNoteStore(db);
        var notes = store.LoadNotes();
        Assert.Equal(2, notes.Count);
        AssertSame(a, notes.Single(n => n.Id == a.Id));
        AssertSame(b, notes.Single(n => n.Id == b.Id));
        Assert.Equal(ThemeChoice.Dark, store.LoadSettings().Theme);
        Assert.Equal(before, Suffixes.Select(s => File.ReadAllBytes(paths.LegacyDatabase + s)));
        var backups = new BackupService(db, paths.Backups).List();
        Assert.Contains(backups, f => Path.GetFileName(f) == "auto-2020-01-01" + BackupService.Extension);
        NotesDatabase.Validate(Assert.Single(backups, f => Path.GetFileName(f).StartsWith("before-anchor-")));
        Assert.Empty(Directory.GetFiles(paths.Root, "migrating.tmp*"));

        Assert.False(LegacyData.IsWaiting(paths)); // not again
        SqliteConnection.ClearAllPools();
        File.Move(paths.Database, paths.Database + ".damaged-x");
        Assert.False(LegacyData.IsWaiting(paths)); // nor in the middle of a repair
    }

    [Fact]
    public void A_backup_made_by_Stickly_can_be_restored()
    {
        var n = Rich();
        var paths = OldFolder(n, Rich());
        Store();
        _backups.Restore(Path.Combine(paths.LegacyRoot, "backups", "auto-2020-01-01.sticklybackup"));
        AssertSame(n, Store().LoadNotes().Single());
    }

    [Fact]
    public void Damaged_notes_from_Stickly_reach_the_usual_repair()
    {
        var n = Rich();
        var paths = OldFolder(n, Rich());
        File.Delete(paths.LegacyDatabase + "-wal");
        var garbage = Enumerable.Repeat((byte)'x', 5000).ToArray();
        File.WriteAllBytes(paths.LegacyDatabase, garbage);
        LegacyData.Copy(paths);
        var db = new NotesDatabase(paths.Database);
        Assert.Throws<DatabaseCorruptException>(() => db.Initialize());
        Assert.Equal(garbage, File.ReadAllBytes(paths.Database));
        var backups = new BackupService(db, paths.Backups);
        backups.ReplaceDamaged(backups.List().Single());
        AssertSame(n, new SqliteNoteStore(db).LoadNotes().Single());
    }

    [Fact]
    public void The_Store_version_copies_the_notes_of_an_installed_Anchor_and_leaves_them_alone()
    {
        AppPaths Store() => AppPaths.Resolve(_dir, null, "Some.Package_x", _dir);
        Assert.Equal((Path.Combine(_dir, "Packages", "Some.Package_x", "LocalState"), Path.Combine(_dir, "Stickly", "stickly.db"), true), (Store().Root, Store().LegacyDatabase, Store().IsStore));

        var installed = AppPaths.Resolve(_dir, null, null, _dir);
        installed.Prepare();
        var db = new NotesDatabase(installed.Database);
        db.Initialize();
        new BackupService(db, installed.Backups).CreateDaily();
        var n = Rich();
        SqliteConnection.ClearAllPools();
        // Copied while a connection is open, so that the note is only in the -wal file, as after a crash.
        using (db.Open())
        {
            new SqliteNoteStore(db).Save([n]);
            foreach (var s in Suffixes) File.Copy(installed.Database + s, Path.Combine(_dir, "crashed" + s));
        }
        SqliteConnection.ClearAllPools();
        foreach (var s in Suffixes) File.Move(Path.Combine(_dir, "crashed" + s), installed.Database + s, true);
        var before = Suffixes.Select(s => File.ReadAllBytes(installed.Database + s)).ToArray();
        Assert.True(before[1].Length > 0);

        var paths = Store();
        paths.Prepare();
        Assert.True(LegacyData.IsWaiting(paths));
        LegacyData.Copy(paths);
        AssertSame(n, new SqliteNoteStore(new NotesDatabase(paths.Database)).LoadNotes().Single());
        Assert.Contains(Directory.GetFiles(paths.Backups), f => Path.GetFileName(f).StartsWith("auto-") && f.EndsWith(BackupService.Extension));
        Assert.Equal(before, Suffixes.Select(s => File.ReadAllBytes(installed.Database + s)));
        Assert.False(LegacyData.IsWaiting(Store()));
    }

    [Fact]
    public void Paths_know_where_Stickly_kept_its_data()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var installed = AppPaths.Resolve(_dir); // only looks at names; touches nothing
        Assert.Equal((Path.Combine(local, "Anchor", "anchor.db"), Path.Combine(local, "Stickly", "stickly.db")), (installed.Database, installed.LegacyDatabase));
        var chosen = AppPaths.Resolve(_dir, _dir);
        Assert.Equal((Path.Combine(_dir, "anchor.db"), Path.Combine(_dir, "stickly.db")), (chosen.Database, chosen.LegacyDatabase));
    }
}
