using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Anchor.Core.Models;
using Anchor.Core.Services;
using Anchor.Infrastructure.Database;

namespace Anchor.IntegrationTests;

[Collection("Database")] // clearing the connection pool reaches every database of the process
public sealed class InkDatabaseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("anchor-ink-").FullName;
    private readonly NotesDatabase _db;
    private readonly BackupService _backups;

    public InkDatabaseTests() => (_db, _backups) = (new(Path.Combine(_dir, "anchor.db")), new(new(Path.Combine(_dir, "anchor.db")), Path.Combine(_dir, "backups")));

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }

    private SqliteNoteStore Store() { _db.Initialize(); return new SqliteNoteStore(_db); }

    private static InkStroke Stroke(double y, InkKind kind = InkKind.Pen, double pressure = 0.5) =>
        new(Guid.NewGuid(), kind, 0xFF205080, 2.5, [.. Enumerable.Range(0, 40).Select(i => InkPoint.At(10 + i * 2.3, y + Math.Sin(i) * 6, pressure))]);

    private static Note Mixed(params InkStroke[] strokes)
    {
        var document = NoteDocument.FromText("typed\nmore");
        return new Note
        {
            Id = Guid.NewGuid(), Title = "Mixed", Document = document, Created = DateTimeOffset.UtcNow, Modified = DateTimeOffset.UtcNow, Input = InputMode.Both,
            Paper = new() { Style = PaperStyle.Grid, Spacing = 36, Opacity = 0.5 }, Ink = InkDocument.Loaded(strokes),
        };
    }

    private static void AssertSame(InkDocument expected, InkDocument actual)
    {
        Assert.Equal(expected.Strokes.Select(s => s.Id), actual.Strokes.Select(s => s.Id));
        foreach (var (a, b) in expected.Strokes.Zip(actual.Strokes))
        {
            Assert.Equal((a.Kind, a.Color, a.Size, a.Anchor, a.Room), (b.Kind, b.Color, b.Size, b.Anchor, b.Room));
            Assert.Equal(a.Points.ToArray(), b.Points.ToArray());
        }
    }

    private void Sql(string sql, string? path = null)
    {
        using var c = new SqliteConnection($"Data Source={path ?? _db.Path};Pooling=False"); c.Open();
        using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery();
    }

    /// <summary>Turns the file into what version 1.0.4 left behind.</summary>
    private void MakeOld(string? path = null) => Sql("DROP TABLE NoteInput; DROP TABLE InkStrokes; PRAGMA user_version = 1", path);

    [Fact]
    public void Ink_and_text_survive_reopening_and_ink_is_read_only_when_asked_for()
    {
        var note = Mixed(Stroke(10), Stroke(50, InkKind.Highlighter), Stroke(90, InkKind.Pencil, 0.8));
        var block = note.Document.Blocks[1].Id;
        note = note with { Ink = InkDocument.Loaded([note.Ink.Strokes[0] with { Anchor = new(block, 2, 12.5, 40.25), Room = 0 }, note.Ink.Strokes[1] with { Anchor = new(block, 0, null, 40), Room = 3 }, note.Ink.Strokes[2]]) };
        Store().Save([note]);
        SqliteConnection.ClearAllPools();
        var store = Store();
        var back = store.LoadNotes().Single();
        Assert.Equal((InputMode.Both, note.Paper, note.Document), (back.Input, back.Paper, back.Document));
        Assert.Equal((false, 3), (back.Ink.IsLoaded, back.Ink.Count));
        AssertSame(note.Ink, store.LoadInk(note.Id));
    }

    [Fact]
    public void A_note_whose_ink_is_not_loaded_never_changes_the_stored_ink()
    {
        var note = Mixed(Stroke(10), Stroke(50));
        Store().Save([note]);
        var store = Store();
        var closed = store.LoadNotes().Single();
        store.Save([closed with { Title = "renamed" }]);
        store.Save([closed with { Deleted = DateTimeOffset.UtcNow, Document = NoteDocument.FromText("other") }]);
        store.Save([closed with { Deleted = null }]);
        AssertSame(note.Ink, Store().LoadInk(note.Id));
    }

    [Fact]
    public void Only_differences_are_written_and_the_order_is_kept()
    {
        var store = Store();
        var note = Mixed([.. Enumerable.Range(0, 12).Select(i => Stroke(i * 10))]);
        store.Save([note]);
        void Check(InkDocument ink) { note = note with { Ink = ink }; store.Save([note]); AssertSame(ink, Store().LoadInk(note.Id)); }
        IReadOnlyList<InkStroke> Two(InkStroke s) => [s.Changed(points: s.Points[..20]), s.Changed(points: s.Points[20..])];

        using var count = _db.Open(); using var k = count.CreateCommand(); k.CommandText = "SELECT MAX(rowid) FROM InkStrokes";
        Check(note.Ink.Add([Stroke(200)]));
        Assert.Equal(13L, k.ExecuteScalar()); // one more row, the others were not written again
        for (var i = 0; i < 60; i++) Check(note.Ink.Replace(new Dictionary<Guid, IReadOnlyList<InkStroke>> { [note.Ink.Strokes[5].Id] = [note.Ink.Strokes[5].Changed(), Stroke(i)] })); // again and again between the same two strokes
        Check(note.Ink.Replace(new Dictionary<Guid, IReadOnlyList<InkStroke>> { [note.Ink.Strokes[0].Id] = Two(note.Ink.Strokes[0]), [note.Ink.Strokes[^1].Id] = [], [note.Ink.Strokes[7].Id] = [] }));
        var before = note.Ink;
        Check(before.With(before.Strokes.Clear()));
        Check(before); // undone
        Check(before.With(before.Strokes.Reverse()));
    }

    [Theory]
    [InlineData("UPDATE InkStrokes SET Points = x'01000000' WHERE Position = 2")]
    [InlineData("UPDATE InkStrokes SET Points = 'text' WHERE Position = 2")]
    [InlineData("UPDATE InkStrokes SET Kind = 77 WHERE Position = 2")]
    [InlineData("UPDATE InkStrokes SET Id = 'not an id' WHERE Position = 2")]
    [InlineData("UPDATE InkStrokes SET AnchorBlock = 'x', Color = 'y' WHERE Position = 2")]
    [InlineData("UPDATE InkStrokes SET Size = 1e300, Room = -4 WHERE Position = 2")]
    public void A_damaged_stroke_is_reported_kept_and_costs_nothing_else(string damage)
    {
        var note = Mixed(Stroke(10), Stroke(50), Stroke(90));
        Store().Save([note]);
        Sql(damage);
        string Row() { using var c = _db.Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT quote(Id) || quote(Kind) || quote(Color) || quote(Size) || quote(Room) || quote(Points) FROM InkStrokes WHERE Position = 2"; return (string)k.ExecuteScalar()!; }
        var damaged = Row();
        var store = Store();
        var back = store.LoadNotes().Single();
        Assert.Equal(note.Document, back.Document);
        var ink = store.LoadInk(note.Id);
        Assert.Single(ink.Damaged);
        Assert.Equal([note.Ink.Strokes[0].Id, note.Ink.Strokes[2].Id], ink.Strokes.Select(s => s.Id));
        store.Save([back with { Ink = ink.With(ink.Strokes.Clear()) }]);
        Assert.Equal(damaged, Row());
        Assert.Equal((0, 1), store.LoadInk(note.Id) is var left ? (left.Count, left.Damaged.Length) : default);
    }

    [Fact]
    public void Notes_from_1_0_4_are_upgraded_after_a_backup_and_stay_typed_notes()
    {
        var note = Mixed() with { Kind = NoteKind.Checklist, Document = NoteDocument.FromText("a\n\nb").ForChecklist().SetDone(Guid.Empty, true), Input = default, Paper = new() };
        Store().Save([note]);
        SqliteConnection.ClearAllPools();
        MakeOld();
        string? safety = null;
        _db.Initialize(() => safety = _backups.CreateSafety("before-upgrade"));
        Assert.NotNull(safety);
        var back = new SqliteNoteStore(_db).LoadNotes().Single();
        Assert.Equal((InputMode.Note, PaperStyle.Blank, 0, true, note.Document), (back.Input, back.Paper.Style, back.Ink.Count, back.Ink.IsLoaded, back.Document));
        // The safety copy is still in the old format, and restoring it upgrades it again.
        using (var c = new SqliteConnection($"Data Source={safety};Pooling=False")) { c.Open(); using var k = c.CreateCommand(); k.CommandText = "PRAGMA user_version"; Assert.Equal(1L, k.ExecuteScalar()); }
        _backups.Restore(safety);
        Assert.Equal(note.Document, Store().LoadNotes().Single().Document);
    }

    [Fact]
    public void A_damaged_file_can_be_repaired_from_a_backup_in_the_old_format()
    {
        var note = Mixed() with { Input = default, Paper = new() };
        Store().Save([note]);
        var backup = Path.Combine(_dir, "backups", "auto-2026-12-01" + BackupService.Extension);
        _backups.Create(backup);
        SqliteConnection.ClearAllPools();
        MakeOld(backup);
        var before = File.ReadAllBytes(backup);
        Assert.True(_backups.IsUsable(backup));
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.Equal([backup], Directory.GetFiles(Path.GetDirectoryName(backup)!)); // no copies left behind
        File.WriteAllText(_db.Path, "damaged");
        _backups.ReplaceDamaged(backup);
        Assert.Equal(note.Document, Store().LoadNotes().Single().Document);
        Sql("DROP TABLE Blocks", backup);
        Assert.False(_backups.IsUsable(backup));
    }

    [Fact]
    public void An_upgrade_that_fails_leaves_the_old_file_as_it_was()
    {
        var note = Mixed();
        Store().Save([note]);
        SqliteConnection.ClearAllPools();
        MakeOld();
        Assert.Throws<IOException>(() => _db.Initialize(() => throw new IOException("no room for the backup")));
        Assert.Equal(1L, Version());
        Sql("CREATE TABLE InkStrokes (x)"); // the second table cannot be made, after the first one was
        Assert.ThrowsAny<SqliteException>(() => _db.Initialize());
        Assert.Equal(1L, Version());
        Sql("DROP TABLE InkStrokes");
        Assert.Equal(note.Document, Store().LoadNotes().Single().Document);

        long Version() { using var c = new SqliteConnection($"Data Source={_db.Path};Pooling=False"); c.Open(); using var k = c.CreateCommand(); k.CommandText = "PRAGMA user_version"; return (long)k.ExecuteScalar()!; }
    }

    [Fact]
    public void Backups_contain_ink_and_restoring_brings_it_back()
    {
        var note = Mixed(Stroke(10), Stroke(50));
        Store().Save([note]);
        var file = Path.Combine(_dir, "b" + BackupService.Extension);
        _backups.Create(file);
        Store().Save([note with { Ink = InkDocument.Empty, Input = InputMode.Note }]);
        Assert.Empty(Store().LoadInk(note.Id).Strokes);
        _backups.Restore(file);
        Assert.Equal(InputMode.Both, Store().LoadNotes().Single().Input);
        AssertSame(note.Ink, Store().LoadInk(note.Id));
    }

    [Fact]
    public void Deleting_a_note_for_good_removes_its_ink()
    {
        var store = Store();
        var (note, other) = (Mixed(Stroke(10)), Mixed(Stroke(20)));
        store.Save([note, other]);
        store.DeletePermanently([note.Id]);
        Assert.Empty(store.LoadInk(note.Id).Strokes);
        Assert.Single(store.LoadInk(other.Id).Strokes);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_ink_and_writes_it_later()
    {
        var store = Store();
        await using var q = new SaveQueue(store);
        var note = Mixed(Stroke(10));
        using (var c = _db.Open())
        {
            using var hold = c.BeginTransaction();
            q.Enqueue(note);
            Assert.False(await q.FlushAsync());
            Assert.False(q.IsIdle);
        }
        q.Enqueue(note = note with { Ink = note.Ink.Add([Stroke(40)]) }); // drawn while the older one was waiting
        Assert.True(await q.FlushAsync());
        Assert.True(q.IsIdle);
        AssertSame(note.Ink, Store().LoadInk(note.Id));
    }

    [Fact]
    public void Ten_thousand_strokes_stay_quick_to_save_and_load()
    {
        var store = Store();
        var note = Mixed([.. Enumerable.Range(0, 10_000).Select(i => Stroke(i * 3))]);
        var clock = Stopwatch.StartNew(); store.Save([note]); var all = clock.ElapsedMilliseconds;
        clock.Restart(); store.Save([note with { Ink = note.Ink.Add([Stroke(1)]) }]); var one = clock.ElapsedMilliseconds;
        clock.Restart(); Assert.Equal(10_001, store.LoadInk(note.Id).Count); var load = clock.ElapsedMilliseconds;
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        Assert.True(all < 3000 && one < 500 && load < 1000, $"all {all} ms, one more {one} ms, load {load} ms");
        Assert.True(new FileInfo(_db.Path).Length < 6_000_000, $"{new FileInfo(_db.Path).Length} bytes for 10,000 strokes of 40 points");
    }

    [Fact]
    public void Handwriting_preferences_persist_and_impossible_ones_fall_back()
    {
        var s = new AppSettings { Ink = new() { DefaultMode = InputMode.Both, PenOnly = true, PenColor = 0xFFAA0000, PenSize = 3.5, DefaultPaper = new() { Style = PaperStyle.Dotted } } };
        Store().SaveSettings(s);
        Assert.Equal(s, Store().LoadSettings());
        Sql("""UPDATE AppSettings SET Value = '{"Ink":{"DefaultMode":9,"Tool":44,"PenSize":-3,"DefaultPaper":{"Style":12}}}'""");
        Assert.Equal(new AppSettings { Ink = new() { PenSize = InkStroke.MinSize } }, Store().LoadSettings());
        Sql("""UPDATE AppSettings SET Value = '{"Ink":null}'""");
        Assert.Equal(new AppSettings(), Store().LoadSettings());
    }
}
