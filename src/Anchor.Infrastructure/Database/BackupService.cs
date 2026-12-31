using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Anchor.Infrastructure.Database;

/// <summary>Backups through SQLite's own online backup, which is consistent even while the database is in use.</summary>
public sealed class BackupService(NotesDatabase database, string folder)
{
    public const string Extension = ".anchorbackup";
    private const string AutoPrefix = "auto-";
    private const int KeepAutomatic = 7;

    /// <summary>Writes a verified backup. The final name appears only after the copy passed its check.</summary>
    public void Create(string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var temp = destination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var from = database.Open())
            using (var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
            {
                to.Open();
                from.BackupDatabase(to);
                using var k = to.CreateCommand();
                k.CommandText = "PRAGMA journal_mode = DELETE;"; // one self-contained file, no -wal beside it
                k.ExecuteNonQuery();
            }
            NotesDatabase.Validate(temp);
            File.Move(temp, destination, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>At most one automatic backup a day, keeping the last few. Never removes manual or safety backups.</summary>
    public bool CreateDaily()
    {
        var file = Path.Combine(folder, $"{AutoPrefix}{DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{Extension}");
        if (File.Exists(file)) return false;
        Create(file);
        foreach (var old in Directory.GetFiles(folder, AutoPrefix + "*" + Extension).OrderDescending().Skip(KeepAutomatic)) File.Delete(old);
        // A backup that was cut off, for example by signing out, leaves a copy of the notes that nobody would ever find.
        foreach (var left in Directory.GetFiles(folder, "*" + Extension + ".*.tmp").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1))) File.Delete(left);
        return true;
    }

    public string CreateSafety(string reason)
    {
        var file = Path.Combine(folder, $"{reason}-{DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture)}{Extension}");
        Create(file);
        return file;
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<string> List() => Directory.Exists(folder)
        ? [.. Directory.GetFiles(folder, "*" + Extension).OrderByDescending(File.GetLastWriteTimeUtc)] : [];

    /// <summary>Whether a backup can really be read as notes. The file itself is not changed.</summary>
    public bool IsUsable(string file)
    {
        string? copy = null;
        try
        {
            // Notes are read in the current format only, so an older backup is upgraded in a copy first.
            if (NotesDatabase.Validate(file) < NotesDatabase.SchemaVersion)
            {
                File.Copy(file, copy = $"{file}.{Guid.NewGuid():N}.tmp");
                new NotesDatabase(copy).Initialize();
            }
            new SqliteNoteStore(new NotesDatabase(copy ?? file)).LoadNotes();
            return true;
        }
        catch (Exception e) when (e is DatabaseCorruptException or DatabaseTooNewException or SqliteException or IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (copy is not null)
            {
                SqliteConnection.ClearAllPools();
                foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(copy + suffix);
            }
        }
    }

    /// <summary>
    /// Replaces the current data with a backup: check it, save what is there now, then copy.
    /// SQLite copies inside a transaction, so an interruption leaves the old data in place.
    /// A backup that passes SQLite's check but cannot be read as notes is undone.
    /// </summary>
    /// <returns>The safety backup of the data that was replaced.</returns>
    public string Restore(string source)
    {
        NotesDatabase.ValidateForRestore(source);
        var safety = CreateSafety("before-restore");
        try { CopyIn(source); new SqliteNoteStore(database).LoadNotes(); }
        catch { CopyIn(safety); throw; }
        return safety;
    }

    /// <summary>
    /// For a damaged database: moves it aside, never deletes it, then starts from a backup or empty.
    /// </summary>
    /// <returns>Where the damaged file was kept.</returns>
    public string ReplaceDamaged(string? source)
    {
        if (source is not null) NotesDatabase.Validate(source);
        SqliteConnection.ClearAllPools();
        var kept = $"{database.Path}.damaged-{DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture)}";
        foreach (var suffix in new[] { "-wal", "-shm", "" })
            if (File.Exists(database.Path + suffix)) File.Move(database.Path + suffix, kept + suffix);
        if (source is not null) CopyIn(source); else database.Initialize();
        return kept;
    }

    private void CopyIn(string source)
    {
        using (var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var to = database.Open())
        {
            from.Open();
            from.BackupDatabase(to);
        }
        SqliteConnection.ClearAllPools();
        database.Initialize(); // upgrades backups made by an older version
    }
}
