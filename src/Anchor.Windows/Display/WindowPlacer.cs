using Anchor.Core.Pinning;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Display;

public static class WindowPlacer
{
    /// <summary>Moves a window without activating it. Repeated if crossing monitors rescaled the window on the way.</summary>
    public static void Move(nint hwnd, PixelRect r)
    {
        var dpi = GetDpiForWindow(hwnd);
        SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        if (GetDpiForWindow(hwnd) != dpi) SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public static bool IsMinimized(nint hwnd) => IsIconic(hwnd);

    public static void Restore(nint hwnd) => ShowWindow(hwnd, SW_SHOWNOACTIVATE);

    public static bool Activate(nint hwnd) => SetForegroundWindow(hwnd);
}
