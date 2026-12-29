using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Startup;

/// <summary>Tells the Microsoft Store version from the others. The names must match store\Package.appxmanifest.</summary>
public static class StorePackage
{
    public const string Name = "SingleBit.AnchorNotes", StartupTaskId = "AnchorStartup";

    /// <summary>Null unless this is the Store version.</summary>
    public static string? FamilyName { get; } = Read();

    private static string? Read()
    {
        var text = new char[256];
        var length = (uint)text.Length;
        if (GetCurrentPackageFamilyName(ref length, text) != 0) return null;
        var family = new string(text, 0, (int)length - 1);
        // A portable Anchor started by another Store app can inherit that app's identity, and must keep its own data folder.
        return family.StartsWith(Name + "_", StringComparison.Ordinal) ? family : null;
    }
}
