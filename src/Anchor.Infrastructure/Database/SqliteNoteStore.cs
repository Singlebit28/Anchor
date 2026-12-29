using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.Infrastructure.Database;

/// <summary>Reads and writes notes. Each call is one transaction: either all of it is stored or none of it.</summary>
public sealed class SqliteNoteStore(NotesDatabase database) : INoteStore
{
    // Documents are immutable, so an unchanged reference means the text is already stored and can be skipped.
    private readonly Dictionary<Guid, NoteDocument> _stored = [];
    private static readonly JsonSerializerOptions StrictNulls = new() { RespectNullableAnnotations = true };

    public IReadOnlyList<Note> LoadNotes()
    {
        try { return ReadNotes(); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or InvalidOperationException or ArgumentException
            or SqliteException { SqliteErrorCode: 1 or 11 or 26 }) // a missing table or column, or damage found while reading; "busy" is not damage
        {
            throw new DatabaseCorruptException("A note in this file cannot be read.", e);
        }
    }

    private List<Note> ReadNotes()
    {
        using var c = database.Open();
        var blocks = new Dictionary<Guid, List<DocumentBlock>>();
        Read(c, "SELECT NoteId, Id, Text, Format, Done, Spacer FROM Blocks ORDER BY NoteId, Position", r =>
        {
            var note = Guid.Parse(r.GetString(0));
            if (!blocks.TryGetValue(note, out var list)) blocks[note] = list = [];
            var text = r.GetString(2);
            list.Add(new DocumentBlock(Guid.Parse(r.GetString(1)), text, r.GetBoolean(4), r.GetBoolean(5)).WithText(text, ParseRuns(r.GetString(3))));
        });
        var places = new Dictionary<Guid, ImmutableDictionary<PinMode, WindowPlacement>>();
        Read(c, "SELECT NoteId, Mode, Monitor, X, Y, Width, Height FROM WindowStates", r =>
        {
            var note = Guid.Parse(r.GetString(0));
            places[note] = places.GetValueOrDefault(note, ImmutableDictionary<PinMode, WindowPlacement>.Empty)
                .SetItem(ToEnum<PinMode>(r.GetInt32(1)), new(r.GetString(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6)));
        });

        var notes = new List<Note>();
        Read(c, """
            SELECT n.Id, n.Title, n.Kind, n.HideCompleted, n.CreatedUtc, n.ModifiedUtc, n.DeletedUtc, n.IsOpen,
                   p.Mode, p.Locked, p.FromRight, p.FromBottom, p.Dx, p.Dy, p.TargetApp,
                   f.Color, f.FontSize, f.Opacity, f.Compact, f.Frosted
            FROM Notes n LEFT JOIN PinningStates p ON p.NoteId = n.Id LEFT JOIN NotePreferences f ON f.NoteId = n.Id
            """, r =>
        {
            var id = Guid.Parse(r.GetString(0));
            var document = new NoteDocument(blocks.GetValueOrDefault(id, []));
            _stored[id] = document;
            notes.Add(new Note
            {
                Id = id, Title = r.GetString(1), Kind = ToEnum<NoteKind>(r.GetInt32(2)), HideCompleted = r.GetBoolean(3), Document = document,
                Created = Time(r.GetString(4)), Modified = Time(r.GetString(5)), Deleted = r.IsDBNull(6) ? null : Time(r.GetString(6)), IsOpen = r.GetBoolean(7),
                Pin = r.IsDBNull(8) ? new() : new(ToEnum<PinMode>(r.GetInt32(8)), r.GetBoolean(9),
                    r.IsDBNull(12) || r.IsDBNull(13) ? null : new(r.GetBoolean(10), r.GetBoolean(11), r.GetDouble(12), r.GetDouble(13)), r.IsDBNull(14) ? null : r.GetString(14)),
                Appearance = r.IsDBNull(15) ? new() : new() { Color = ToEnum<NoteColor>(r.GetInt32(15)), FontSize = r.GetDouble(16), Opacity = r.GetDouble(17), Compact = r.GetBoolean(18), Frosted = r.GetBoolean(19) },
                Placements = places.GetValueOrDefault(id, ImmutableDictionary<PinMode, WindowPlacement>.Empty),
            });
        });
        return notes;
    }

    public void Save(IReadOnlyCollection<Note> notes)
    {
        using var c = database.Open();
        using var t = c.BeginTransaction();
        foreach (var n in notes)
        {
            Run(t, """
                INSERT INTO Notes (Id, Title, Kind, HideCompleted, CreatedUtc, ModifiedUtc, DeletedUtc, IsOpen)
                VALUES ($id, $title, $kind, $hide, $created, $modified, $deleted, $open)
                ON CONFLICT (Id) DO UPDATE SET Title = $title, Kind = $kind, HideCompleted = $hide, ModifiedUtc = $modified, DeletedUtc = $deleted, IsOpen = $open
                """, ("$id", Key(n.Id)), ("$title", n.Title), ("$kind", (int)n.Kind), ("$hide", n.HideCompleted), ("$created", Time(n.Created)),
                ("$modified", Time(n.Modified)), ("$deleted", n.Deleted is { } d ? Time(d) : null), ("$open", n.IsOpen));
            Run(t, """
                INSERT OR REPLACE INTO PinningStates (NoteId, Mode, Locked, FromRight, FromBottom, Dx, Dy, TargetApp)
                VALUES ($id, $mode, $locked, $right, $bottom, $dx, $dy, $app)
                """, ("$id", Key(n.Id)), ("$mode", (int)n.Pin.Mode), ("$locked", n.Pin.Locked), ("$right", n.Pin.Offset?.FromRight), ("$bottom", n.Pin.Offset?.FromBottom),
                ("$dx", n.Pin.Offset?.Dx), ("$dy", n.Pin.Offset?.Dy), ("$app", n.Pin.TargetApp));
            Run(t, "INSERT OR REPLACE INTO NotePreferences (NoteId, Color, FontSize, Opacity, Compact, Frosted) VALUES ($id, $color, $size, $opacity, $compact, $frosted)",
                ("$id", Key(n.Id)), ("$color", (int)n.Appearance.Color), ("$size", n.Appearance.FontSize), ("$opacity", n.Appearance.Opacity), ("$compact", n.Appearance.Compact), ("$frosted", n.Appearance.Frosted));
            foreach (var (mode, p) in n.Placements)
                Run(t, "INSERT OR REPLACE INTO WindowStates (NoteId, Mode, Monitor, X, Y, Width, Height) VALUES ($id, $mode, $monitor, $x, $y, $w, $h)",
                    ("$id", Key(n.Id)), ("$mode", (int)mode), ("$monitor", p.Monitor), ("$x", p.X), ("$y", p.Y), ("$w", p.Width), ("$h", p.Height));
            if (!_stored.TryGetValue(n.Id, out var known) || !ReferenceEquals(known, n.Document)) SaveBlocks(t, n);
        }
        t.Commit();
        foreach (var n in notes) _stored[n.Id] = n.Document; // only after the commit succeeded
    }

    private static void SaveBlocks(SqliteTransaction t, Note n)
    {
        Run(t, "DELETE FROM Blocks WHERE NoteId = $id", ("$id", Key(n.Id)));
        using var k = t.Connection!.CreateCommand();
        k.Transaction = t;
        k.CommandText = "INSERT INTO Blocks (NoteId, Position, Id, Text, Format, Done, Spacer) VALUES ($note, $pos, $id, $text, $format, $done, $spacer)";
        k.Parameters.AddWithValue("$note", Key(n.Id));
        var (pos, id, text, format, done, spacer) = (k.Parameters.Add("$pos", SqliteType.Integer), k.Parameters.Add("$id", SqliteType.Text), k.Parameters.Add("$text", SqliteType.Text),
            k.Parameters.Add("$format", SqliteType.Text), k.Parameters.Add("$done", SqliteType.Integer), k.Parameters.Add("$spacer", SqliteType.Integer));
        for (var i = 0; i < n.Document.Blocks.Length; i++)
        {
            var b = n.Document.Blocks[i];
            (pos.Value, id.Value, text.Value, format.Value, done.Value, spacer.Value) = (i, Key(b.Id), b.Text, FormatRuns(b.Runs), b.Done, b.Spacer);
            k.ExecuteNonQuery();
        }
    }

    public void DeletePermanently(IReadOnlyCollection<Guid> ids)
    {
        using var c = database.Open();
        using var t = c.BeginTransaction();
        foreach (var id in ids) Run(t, "DELETE FROM Notes WHERE Id = $id", ("$id", Key(id)));
        t.Commit();
        foreach (var id in ids) _stored.Remove(id);
        try { using var k = c.CreateCommand(); k.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);"; k.ExecuteNonQuery(); } // the deleted text is also in the -wal file
        catch (SqliteException) { } // the notes are deleted; the file is merged later
    }

    public AppSettings LoadSettings()
    {
        using var c = database.Open();
        string? json = null;
        Read(c, "SELECT Value FROM AppSettings WHERE Key = 'settings'", r => json = r.GetString(0));
        try
        {
            var s = json is null ? new() : JsonSerializer.Deserialize<AppSettings>(json, StrictNulls) ?? new();
            return s with
            {
                DefaultKind = Known(s.DefaultKind), SecondLaunch = Known(s.SecondLaunch), Theme = Known(s.Theme), Motion = Known(s.Motion), DefaultPinMode = Known(s.DefaultPinMode),
                TargetClosed = Known(s.TargetClosed), DefaultAppearance = s.DefaultAppearance with { Color = Known(s.DefaultAppearance.Color) },
            };
        }
        catch (JsonException) { return new(); } // unreadable preferences fall back to defaults; notes are unaffected
    }

    public void SaveSettings(AppSettings settings)
    {
        using var c = database.Open();
        using var t = c.BeginTransaction();
        Run(t, "INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES ('settings', $json)", ("$json", JsonSerializer.Serialize(settings)));
        t.Commit();
    }

    // Formatting is stored as "start,length,style;..." beside the text it belongs to.
    private static string FormatRuns(ImmutableArray<FormatRun> runs) => string.Join(';', runs.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Start},{r.Length},{(int)r.Style}")));

    private static IEnumerable<FormatRun> ParseRuns(string text)
    {
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Split(',');
            // A damaged entry loses its formatting, never its text.
            if (p.Length == 3 && int.TryParse(p[0], CultureInfo.InvariantCulture, out var s) && int.TryParse(p[1], CultureInfo.InvariantCulture, out var l) && int.TryParse(p[2], CultureInfo.InvariantCulture, out var f) && s >= 0 && l > 0 && l <= int.MaxValue - s)
                yield return new FormatRun(s, l, (TextStyle)f & (TextStyle.Bold | TextStyle.Italic | TextStyle.Underline));
        }
    }

    private static T ToEnum<T>(int value) where T : struct, Enum => Known((T)(object)value);
    private static T Known<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value : default;
    private static string Key(Guid id) => id.ToString("N");
    private static string Time(DateTimeOffset t) => t.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Time(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static void Read(SqliteConnection c, string sql, Action<SqliteDataReader> row)
    {
        using var k = c.CreateCommand();
        k.CommandText = sql;
        using var r = k.ExecuteReader();
        while (r.Read()) row(r);
    }

    private static void Run(SqliteTransaction t, string sql, params ReadOnlySpan<(string Name, object? Value)> values)
    {
        using var k = t.Connection!.CreateCommand();
        k.Transaction = t;
        k.CommandText = sql;
        foreach (var (name, value) in values) k.Parameters.AddWithValue(name, value ?? DBNull.Value);
        k.ExecuteNonQuery();
    }
}
