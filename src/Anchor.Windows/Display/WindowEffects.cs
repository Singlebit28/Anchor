using System.Runtime.InteropServices;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Display;

/// <summary>Native look of a window: rounded corners, dark frame, transparency and frosted glass.</summary>
public sealed class WindowEffects(nint handle)
{
    private bool _layered;

    public void RoundCorners() => Set(33, 2);

    public void DarkFrame(bool dark) => Set(20, dark ? 1 : 0);

    /// <summary>Frosted glass behind the window. Returns false where Windows does not support it.</summary>
    public bool Frost(bool on)
    {
        // The glass covers the whole window, title bar included, so Windows would draw its own buttons under ours.
        ChangeStyle(handle, GWL_STYLE, on ? 0 : WS_SYSMENU, on ? WS_SYSMENU : 0);
        return Set(38, on ? 3 : 1);
    }

    public void Opacity(double value)
    {
        _layered = value < 1;
        ChangeStyle(handle, GWL_EXSTYLE, _layered ? WS_EX_LAYERED : 0, _layered ? 0 : WS_EX_LAYERED);
        if (_layered) SetLayeredWindowAttributes(handle, 0, (byte)Math.Round(Math.Clamp(value, 0.1, 1) * 255), 2);
    }

    /// <summary>WPF strips the layered style from ordinary windows, so it is put back while the change is in flight.</summary>
    public bool HandleMessage(int message, nint wParam, nint lParam)
    {
        if (message != 0x007C || (int)wParam != GWL_EXSTYLE || !_layered) return false; // WM_STYLECHANGING
        Marshal.WriteInt32(lParam, 4, Marshal.ReadInt32(lParam, 4) | (int)WS_EX_LAYERED);
        return true;
    }

    private bool Set(int attribute, int value) => DwmSetWindowAttribute(handle, attribute, in value, sizeof(int)) == 0;
}
