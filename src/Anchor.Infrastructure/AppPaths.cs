namespace Anchor.Infrastructure;

/// <summary>Where Anchor keeps its files. A file named portable.txt beside the exe selects portable mode.</summary>
public sealed class AppPaths
{
    public const string PortableMarker = "portable.txt", PortableFolder = "AnchorData";

    public string Root { get; }
    public bool IsPortable { get; }
    /// <summary>Where the same copy kept its data while it was called Stickly.</summary>
    public string LegacyRoot { get; }
    public string LegacyDatabase => Path.Combine(LegacyRoot, "stickly.db");
    public string Database => Path.Combine(Root, "anchor.db");
    public string Backups => Path.Combine(Root, "backups");
    public string Logs => Path.Combine(Root, "logs");

    private AppPaths(string root, string legacyRoot, bool portable) => (Root, LegacyRoot, IsPortable) = (Path.GetFullPath(root), Path.GetFullPath(legacyRoot), portable);

    /// <param name="overrideRoot">Used by tests and by --data-dir, so they never touch real notes.</param>
    public static AppPaths Resolve(string exeFolder, string? overrideRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideRoot)) return new AppPaths(overrideRoot, overrideRoot, true);
        if (File.Exists(Path.Combine(exeFolder, PortableMarker))) return new AppPaths(Path.Combine(exeFolder, PortableFolder), Path.Combine(exeFolder, "SticklyData"), true);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, "Anchor"), Path.Combine(local, "Stickly"), false);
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
