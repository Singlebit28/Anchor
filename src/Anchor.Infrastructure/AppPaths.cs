namespace Anchor.Infrastructure;

/// <summary>Where Anchor keeps its files. A file named portable.txt beside the exe selects portable mode.</summary>
public sealed class AppPaths
{
    public const string PortableMarker = "portable.txt", PortableFolder = "AnchorData";

    public string Root { get; }
    public bool IsPortable { get; }
    /// <summary>The Microsoft Store version. Windows deletes its data folder when Anchor is uninstalled.</summary>
    public bool IsStore { get; private init; }
    /// <summary>Where older notes may wait: from Stickly, Anchor's old name, or for the Store version from an installed Anchor.</summary>
    public string LegacyRoot { get; }
    public string LegacyDatabase { get; private init; }
    public string Database => Path.Combine(Root, "anchor.db");
    public string Backups => Path.Combine(Root, "backups");
    public string Logs => Path.Combine(Root, "logs");

    private AppPaths(string root, string legacyRoot, bool portable) => (Root, LegacyRoot, IsPortable, LegacyDatabase) = (Path.GetFullPath(root), Path.GetFullPath(legacyRoot), portable, Path.Combine(Path.GetFullPath(legacyRoot), "stickly.db"));

    /// <param name="overrideRoot">Used by tests and by --data-dir, so they never touch real notes.</param>
    /// <param name="packageFamily">The Store version's package, or null.</param>
    /// <param name="local">Another place for %LocalAppData%, for tests.</param>
    public static AppPaths Resolve(string exeFolder, string? overrideRoot = null, string? packageFamily = null, string? local = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideRoot)) return new AppPaths(overrideRoot, overrideRoot, true);
        if (File.Exists(Path.Combine(exeFolder, PortableMarker))) return new AppPaths(Path.Combine(exeFolder, PortableFolder), Path.Combine(exeFolder, "SticklyData"), true);
        local ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var (installed, stickly) = (Path.Combine(local, "Anchor"), Path.Combine(local, "Stickly"));
        if (packageFamily is null) return new AppPaths(installed, stickly, false);
        // Never the installed version's folder: Windows would change anchor.db there but put a new -wal file in the package's private folder (decision D16).
        var root = Path.Combine(local, "Packages", packageFamily, "LocalState");
        var database = Path.Combine(installed, "anchor.db");
        return File.Exists(database) ? new AppPaths(root, installed, false) { IsStore = true, LegacyDatabase = database } : new AppPaths(root, stickly, false) { IsStore = true };
    }

    /// <summary>Creates the folders and proves they are writable. Throws if not (for example on a read-only drive).</summary>
    public void Prepare()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Backups);
        Directory.CreateDirectory(Logs);
        var probe = Path.Combine(Root, $".write-{Guid.NewGuid():N}.tmp");
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
    }
}
