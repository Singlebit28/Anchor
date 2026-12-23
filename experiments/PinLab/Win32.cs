using System.Runtime.InteropServices;
using System.Text;

static class Win32
{
    public delegate bool EnumProc(nint h, nint l);
    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint tid, uint time);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public int W => R - L; public int H => B - T; public override string ToString() => $"({L},{T}) {W}x{H}"; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPOS { public nint hwnd, after; public int x, y, cx, cy; public uint flags; }
    [StructLayout(LayoutKind.Sequential)] public struct STYLESTRUCT { public int Old, New; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type, align; public int dx, dy; public uint data, flags, time; public nint extra; }

    [DllImport("user32")] public static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] public static extern bool EnumChildWindows(nint h, EnumProc p, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint h, StringBuilder s, int n);
    [DllImport("user32")] public static extern nint GetShellWindow();
    [DllImport("user32")] public static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32")] public static extern nint GetTopWindow(nint h);
    [DllImport("user32")] public static extern nint GetParent(nint h);
    [DllImport("user32", SetLastError = true)] public static extern nint SetParent(nint c, nint p);
    [DllImport("user32", SetLastError = true)] public static extern nint SetWindowLongPtrW(nint h, int i, nint v);
    [DllImport("user32")] public static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32", SetLastError = true)] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint f);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool ShowWindow(nint h, int c);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32")] public static extern nint SetWinEventHook(uint a, uint b, nint m, WinEventProc p, uint pid, uint tid, uint f);
    [DllImport("user32")] public static extern bool UnhookWinEvent(nint h);
    [DllImport("user32")] public static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] public static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] public static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32")] public static extern bool SetLayeredWindowAttributes(nint h, uint key, byte a, uint f);
    [DllImport("user32")] public static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte a, out uint f);
    [DllImport("user32")] public static extern nint GetDC(nint h);
    [DllImport("user32")] public static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] public static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int a, out RECT r, int s);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int a, out int r, int s);

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
    public const uint NOSIZE = 1, NOMOVE = 2, NOZORDER = 4, NOACTIVATE = 0x10, FRAMECHANGED = 0x20, NOOWNERZ = 0x200, ASYNC = 0x4000;
    public const uint ZONLY = NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZ;
    public static string Cls(nint h) { var s = new StringBuilder(256); GetClassNameW(h, s, 256); return s.ToString(); }

    /// Position in the top-level z-order, 0 = front. -1 = not top-level.
    public static int Z(nint h) { int i = 0; for (var w = GetTopWindow(0); w != 0; w = GetWindow(w, 2), i++) if (w == h) return i; return -1; }

    /// Clicks only if the pixel really belongs to our own window.
    public static bool ClickOwn(nint h, int dx = 60, int dy = 60)
    {
        GetWindowRect(h, out var r); var p = new POINT { X = r.L + dx, Y = r.T + dy };
        if (GetAncestor(WindowFromPoint(p), 2) != h) return false;
        GetCursorPos(out var old); SetCursorPos(p.X, p.Y);
        var n = SendInput(2, [new INPUT { flags = 2 }, new INPUT { flags = 4 }], Marshal.SizeOf<INPUT>());
        Thread.Sleep(30); SetCursorPos(old.X, old.Y); return n == 2;
    }
}
