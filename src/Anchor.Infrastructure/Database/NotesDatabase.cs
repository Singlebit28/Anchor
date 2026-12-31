using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Anchor.Infrastructure.Database;

public sealed class DatabaseCorruptException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class DatabaseTooNewException(long found) : Exception($"This data was written by a newer version of Anchor (format {found}).");

/// <summary>Opens the SQLite file, checks it, and upgrades its schema.</summary>
public sealed class NotesDatabase(string path)
{
    // PRAGMA application_id marks the file as ours ("STKL", from the old name Stickly; never change it), so a restore can reject unrelated databases.
    public const int ApplicationId = 0x53544B4C;

    /// <summary>Schema upgrades in order. Never edit an entry that has shipped; add a new one.</summary>
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE Notes (
            Id TEXT PRIMARY KEY NOT NULL,
            Title TEXT NOT NULL,
            Kind INTEGER NOT NULL CHECK (Kind IN (0, 1)),
            HideCompleted INTEGER NOT NULL DEFAULT 0,
            CreatedUtc TEXT NOT NULL,
            ModifiedUtc TEXT NOT NULL,
            DeletedUtc TEXT NULL,
            IsOpen INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE Blocks (
            NoteId TEXT NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Position INTEGER NOT NULL,
            Id TEXT NOT NULL,
            Text TEXT NOT NULL,
            Format TEXT NOT NULL DEFAULT '',
            Done INTEGER NOT NULL DEFAULT 0,
            Spacer INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (NoteId, Position),
            UNIQUE (NoteId, Id)
        ) WITHOUT ROWID;
        CREATE TABLE WindowStates (
            NoteId TEXT NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Mode INTEGER NOT NULL,
            Monitor TEXT NOT NULL,
            X REAL NOT NULL, Y REAL NOT NULL, Width REAL NOT NULL, Height REAL NOT NULL,
            PRIMARY KEY (NoteId, Mode)
        ) WITHOUT ROWID;
        CREATE TABLE PinningStates (
            NoteId TEXT PRIMARY KEY NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Mode INTEGER NOT NULL,
            Locked INTEGER NOT NULL,
            FromRight INTEGER NULL, FromBottom INTEGER NULL, Dx REAL NULL, Dy REAL NULL,
            TargetApp TEXT NULL
        );
        CREATE TABLE NotePreferences (
            NoteId TEXT PRIMARY KEY NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Color INTEGER NOT NULL, FontSize REAL NOT NULL, Opacity REAL NOT NULL,
            Compact INTEGER NOT NULL, Frosted INTEGER NOT NULL
        );
        CREATE TABLE AppSettings (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL);
        CREATE INDEX IX_Notes_Modified ON Notes(DeletedUtc, ModifiedUtc);
        """,
        // Handwriting (docs/anchor-ink/data-format.md). Notes without a row in NoteInput are typed notes on blank paper.
        """
        CREATE TABLE NoteInput (
            NoteId TEXT PRIMARY KEY NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Mode INTEGER NOT NULL,
            Paper INTEGER NOT NULL, Spacing REAL NOT NULL, LineOpacity REAL NOT NULL
        );
        CREATE TABLE InkStrokes (
            NoteId TEXT NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
            Id TEXT NOT NULL,
            Position REAL NOT NULL,
            Kind INTEGER NOT NULL, Color INTEGER NOT NULL, Size REAL NOT NULL,
            AnchorBlock TEXT NOT NULL, AnchorOffset INTEGER NOT NULL, AnchorX REAL NULL, AnchorY REAL NOT NULL, Room REAL NOT NULL,
            Points BLOB NOT NULL,
            PRIMARY KEY (NoteId, Id)
        );
        """,
    ];

    public static int SchemaVersion => Migrations.Length;
    public string Path { get; } = path;

    public SqliteConnection Open() => Open(Path, SqliteOpenMode.ReadWriteCreate);

    private static SqliteConnection Open(string path, SqliteOpenMode mode, bool pooling = true)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, ForeignKeys = true, Pooling = pooling, DefaultTimeout = 5 }.ToString());
        try
        {
            c.Open();
            Execute(c, "PRAGMA secure_delete = ON;"); // overwrite deleted text instead of only marking its space as free
        }
        catch { c.Dispose(); throw; }
        return c;
    }

    /// <summary>
    /// Checks an existing file, or creates a new one, then applies missing migrations.
    /// <paramref name="beforeUpgrade"/> runs first if existing data is about to change format.
    /// Never replaces or deletes a file it cannot read.
    /// </summary>
    public void Initialize(Action? beforeUpgrade = null)
    {
        var existed = File.Exists(Path) && new FileInfo(Path).Length > 0;
        try
        {
            using var c = Open();
            var version = existed ? CheckHealth(c) : 0;
            Execute(c, "PRAGMA journal_mode = WAL;");
            if (version < SchemaVersion)
            {
                if (existed && version > 0) beforeUpgrade?.Invoke();
                for (var v = version; v < SchemaVersion; v++)
                {
                    using var t = c.BeginTransaction();
                    Execute(c, Migrations[v] + $"PRAGMA application_id = {ApplicationId}; PRAGMA user_version = {v + 1};", t);
                    t.Commit();
                }
            }
        }
        catch (Exception e)
        {
            SqliteConnection.ClearAllPools(); // pooled connections would keep the file locked while the user rescues it
            if (e is SqliteException s && IsCorruption(s)) throw new DatabaseCorruptException("The notes database is damaged.", e);
            throw;
        }
    }

    /// <summary>Verifies a backup file without changing it.</summary>
    /// <returns>The version of its format.</returns>
    public static long Validate(string path)
    {
        try
        {
            using var c = Open(path, SqliteOpenMode.ReadOnly, pooling: false);
            return CheckHealth(c) is > 0 and var version ? version : throw new DatabaseCorruptException("This file is not an Anchor backup.");
        }
        catch (SqliteException e) when (IsCorruption(e)) { throw new DatabaseCorruptException("This file is damaged or is not an Anchor backup.", e); }
    }

    /// <summary>
    /// Also refuses a file whose tables are not exactly the ones Anchor makes. A table's own rules, such as
    /// ON CONFLICT REPLACE, could otherwise silently drop lines that are saved later.
    /// </summary>
    public static void ValidateForRestore(string path)
    {
        Validate(path);
        using var c = Open(path, SqliteOpenMode.ReadOnly, pooling: false);
        using var own = Open(":memory:", SqliteOpenMode.ReadWriteCreate, pooling: false);
        for (var v = 0; v < (long)Scalar(c, "PRAGMA user_version;")!; v++) Execute(own, Migrations[v]);
        if (!Schema(c).SequenceEqual(Schema(own))) throw new DatabaseCorruptException("This file contains tables that Anchor did not make.");

        static List<string> Schema(SqliteConnection c)
        {
            using var k = c.CreateCommand();
            k.CommandText = "SELECT name, sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name;";
            using var r = k.ExecuteReader();
            var all = new List<string>();
            while (r.Read()) all.Add(r.GetString(0) + ": " + Regex.Replace(r.GetString(1), @"\s+", " ")); // the layout depends on the build that made the file
            return all;
        }
    }

    private static long CheckHealth(SqliteConnection c)
    {
        if (Scalar(c, "PRAGMA quick_check(1);") is not "ok") throw new DatabaseCorruptException("The notes database failed its integrity check.");
        var version = (long)Scalar(c, "PRAGMA user_version;")!;
        var tables = (long)Scalar(c, "SELECT COUNT(*) FROM sqlite_master;")!;
        if (version == 0 && tables == 0) return 0; // created but never initialised, for example after a crash
        if ((long)Scalar(c, "PRAGMA application_id;")! != ApplicationId) throw new DatabaseCorruptException("This file is not an Anchor database.");
        if (version > SchemaVersion) throw new DatabaseTooNewException(version);
        // Anchor only makes tables and indexes. A trigger or view in a file from elsewhere could silently change what is saved.
        if ((long)Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type NOT IN ('table', 'index') OR sql LIKE 'CREATE VIRTUAL%';")! > 0) throw new DatabaseCorruptException("This file contains parts that Anchor did not make.");
        using var fk = c.CreateCommand();
        fk.CommandText = "PRAGMA foreign_key_check;";
        using var r = fk.ExecuteReader();
        if (r.Read()) throw new DatabaseCorruptException("The notes database has broken links between tables.");
        return version;
    }

    internal static bool IsCorruption(SqliteException e) => e.SqliteErrorCode is 11 or 26; // SQLITE_CORRUPT, SQLITE_NOTADB

    private static object? Scalar(SqliteConnection c, string sql) { using var k = c.CreateCommand(); k.CommandText = sql; return k.ExecuteScalar(); }

    private static void Execute(SqliteConnection c, string sql, SqliteTransaction? t = null) { using var k = c.CreateCommand(); k.CommandText = sql; k.Transaction = t; k.ExecuteNonQuery(); }
}
