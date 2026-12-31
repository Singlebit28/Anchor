using System.Runtime.InteropServices;

namespace Anchor.Windows.Display;

/// <summary>The colour window that is part of Windows.</summary>
public static class ColorPicker
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CHOOSECOLOR { public int Size; public nint Owner, Instance; public uint Result; public nint Custom; public uint Flags; public nint Data, Hook, Template; }

    [DllImport("comdlg32", CharSet = CharSet.Unicode)] private static extern bool ChooseColorW(ref CHOOSECOLOR c);

    /// <param name="rgb">0xRRGGBB, the colour to start from.</param>
    /// <returns>0xRRGGBB, or null if the user cancelled.</returns>
    public static uint? Ask(nint owner, uint rgb)
    {
        static uint Swap(uint c) => (c & 0xFF) << 16 | c & 0xFF00 | c >> 16 & 0xFF; // Windows keeps red in the lowest byte
        var custom = Marshal.AllocHGlobal(16 * 4);
        try
        {
            for (var i = 0; i < 16; i++) Marshal.WriteInt32(custom, i * 4, 0xFFFFFF);
            var c = new CHOOSECOLOR { Size = Marshal.SizeOf<CHOOSECOLOR>(), Owner = owner, Result = Swap(rgb), Custom = custom, Flags = 3 }; // CC_RGBINIT, CC_FULLOPEN
            return ChooseColorW(ref c) ? Swap(c.Result) : null;
        }
        finally { Marshal.FreeHGlobal(custom); }
    }
}
