using Microsoft.Data.Sqlite;

namespace Anchor.Infrastructure.Database;

/// <summary>
/// Anchor was called Stickly. The first start under the new name copies the old notes and leaves the originals as they are.
/// The first start of the Store version does the same with the notes of an installed Anchor.
/// </summary>
public static class LegacyData
{
    private const string OldExtension = ".sticklybackup";

    /// <summary>True only while Anchor has no notes file of its own, so nothing is ever overwritten, merged or copied twice.</summary>
    public static bool IsWaiting(AppPaths paths) =>
        !File.Exists(paths.Database) && File.Exists(paths.LegacyDatabase)
        && Directory.GetFiles(paths.Root, Path.GetFileName(paths.Database) + ".damaged-*").Length == 0; // a repair was interrupted: Anchor's own data comes first

    /// <summary>
    /// The caller must hold the old folder's instance lock, so that no program is writing to the old files.
    /// The database appears under its final name last: an interrupted copy simply starts again.
    /// </summary>
    public static void Copy(AppPaths paths)
    {
        var oldBackups = Path.Combine(paths.LegacyRoot, "backups");
        if (Directory.Exists(oldBackups))
            foreach (var file in Directory.GetFiles(oldBackups).Where(f => Path.GetExtension(f) is OldExtension or BackupService.Extension))
            {
                var target = Path.Combine(paths.Backups, Path.GetFileNameWithoutExtension(file) + BackupService.Extension);
                if (File.Exists(target)) continue;
                File.Copy(file, target + ".tmp", true);
                File.Move(target + ".tmp", target);
            }

        var copy = Path.Combine(paths.Root, "migrating.tmp");
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            File.Delete(copy + suffix);
            File.Delete(paths.Database + suffix); // only leftovers of an interrupted copy: the database itself does not exist
        }
        File.Copy(paths.LegacyDatabase, copy);
        if (File.Exists(paths.LegacyDatabase + "-wal")) File.Copy(paths.LegacyDatabase + "-wal", copy + "-wal"); // the newest changes may only be here

        try { new BackupService(new NotesDatabase(copy), paths.Backups).CreateSafety("before-anchor"); }
        // Unusable or newer data is still brought over: opening it explains the problem and offers the backups.
        catch (Exception e) when (e is DatabaseCorruptException or DatabaseTooNewException || e is SqliteException s && NotesDatabase.IsCorruption(s)) { }
        finally { SqliteConnection.ClearAllPools(); }

        if (File.Exists(copy + "-wal")) File.Move(copy + "-wal", paths.Database + "-wal");
        File.Move(copy, paths.Database);
        File.Delete(copy + "-shm");
    }
}
