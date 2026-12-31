using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Anchor.Windows.Tests;

/// <summary>
/// Simulated fingers, pen and mouse, sent through Windows like real ones. They show that Anchor handles what Windows reports.
/// They do not show how a real screen, a real pen or a resting hand behaves.
/// </summary>
static class Pointer
{
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO { public int Type; public uint Id, Frame, Flags; public nint Source, Target; public POINT Pixel, Himetric, PixelRaw, HimetricRaw; public uint Time, History; public int Data; public uint Keys; public ulong Perf; public int Button; }
    [StructLayout(LayoutKind.Sequential)] struct TOUCH { public POINTER_INFO Info; public uint Flags, Mask; public RECT Contact, ContactRaw; public uint Orientation, Pressure; }
    [StructLayout(LayoutKind.Sequential)] struct PEN { public POINTER_INFO Info; public uint Flags, Mask, Pressure, Rotation; public int TiltX, TiltY; }
    [StructLayout(LayoutKind.Explicit, Size = 152)] struct TYPEINFO { [FieldOffset(0)] public int Type; [FieldOffset(8)] public PEN Pen; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type, Align; public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }
    [DllImport("user32", SetLastError = true)] static extern bool InitializeTouchInjection(uint max, uint mode);
    [DllImport("user32", SetLastError = true)] static extern bool InjectTouchInput(uint n, [In] TOUCH[] t);
    [DllImport("user32", SetLastError = true)] static extern nint CreateSyntheticPointerDevice(int type, uint max, int mode);
    [DllImport("user32", SetLastError = true)] static extern bool InjectSyntheticPointerInput(nint device, [In] TYPEINFO[] t, uint n);
    [DllImport("user32")] static extern void DestroySyntheticPointerDevice(nint device);
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] i, int size);

    const uint InRange = 2, InContact = 4, Down = 0x10000, Update = 0x20000, Up = 0x40000, Canceled = 0x8000;
    private static bool _ready;
    private static long _touched;

    private static POINT Px(Visual on, Point p) { var s = on.PointToScreen(p); return new() { X = (int)Math.Round(s.X), Y = (int)Math.Round(s.Y) }; }

    private static POINT[] Path(Visual on, Point[] path)
    {
        var h = ((HwndSource)PresentationSource.FromVisual(on)).Handle;
        var steps = path.Length == 1 ? path : [path[0], .. path.Zip(path.Skip(1)).SelectMany(p => Enumerable.Range(1, Math.Max(2, (int)((p.Second - p.First).Length / 12))).Select(i => p.First + (p.Second - p.First) * i / Math.Max(2, (int)((p.Second - p.First).Length / 12))))];
        var pixels = steps.Select(p => Px(on, p)).ToArray();
        Assert.True(GetAncestor(WindowFromPoint(pixels[0]), 2) == h, "something else is in front of the note");
        return pixels;
    }

    /// <summary>One finger along a path. The points are in units of the element.</summary>
    public static Task Finger(Visual on, params Point[] path) => Fingers(on, [path]);

    /// <param name="cancel">Windows takes the touch away instead of the finger lifting.</param>
    /// <param name="late">How long the second finger comes after the first.</param>
    public static async Task Fingers(Visual on, Point[][] fingers, bool cancel = false, int late = 0)
    {
        if (!_ready) { if (!InitializeTouchInjection(10, 3)) throw new Win32Exception(); _ready = true; }
        var paths = fingers.Select(f => Path(on, f)).ToArray();
        var steps = paths.Max(p => p.Length);
        TOUCH[] At(int i, uint flags, int count) => [.. paths.Take(count).Select((p, id) => { var q = p[Math.Min(i, p.Length - 1)]; return new TOUCH { Info = new() { Type = 2, Id = (uint)id, Flags = flags, Pixel = q }, Mask = 1, Contact = new() { L = q.X - 2, T = q.Y - 2, R = q.X + 2, B = q.Y + 2 } }; })];
        static void Send(TOUCH[] t) { if (!InjectTouchInput((uint)t.Length, t)) throw new Win32Exception(); }
        if (late > 0)
        {
            Send(At(0, Down | InRange | InContact, 1));
            await Task.Delay(late);
            var both = At(0, Update | InRange | InContact, fingers.Length);
            for (var i = 1; i < both.Length; i++) both[i].Info.Flags = Down | InRange | InContact;
            Send(both);
        }
        else Send(At(0, Down | InRange | InContact, fingers.Length));
        for (var i = 1; i < steps; i++) { await Task.Delay(10); Send(At(i, Update | InRange | InContact, fingers.Length)); }
        await Task.Delay(10);
        Send(At(steps - 1, cancel ? Up | Canceled : Up, fingers.Length));
        _touched = Environment.TickCount64;
        await Settle();
    }

    /// <param name="pressure">0 to 1024.</param>
    public static async Task Pen(Visual on, uint pressure, bool eraser, params Point[] path)
    {
        var pixels = Path(on, path);
        var d = CreateSyntheticPointerDevice(3, 1, 3);
        if (d == 0) throw new Win32Exception();
        try
        {
            void Send(int i, uint flags, uint press)
            {
                // Hovering, the turned pen is "inverted"; touching, it is the "eraser".
                var pen = eraser ? (flags & InContact) != 0 ? 4u : 2u : 0;
                if (!InjectSyntheticPointerInput(d, [new() { Type = 3, Pen = new() { Info = new() { Type = 3, Flags = flags, Pixel = pixels[i] }, Flags = pen, Mask = 1, Pressure = press } }], 1)) throw new Win32Exception();
            }
            Send(0, Update | InRange, 0);
            await Task.Delay(40);
            Send(0, Down | InRange | InContact, pressure);
            for (var i = 1; i < pixels.Length; i++) { await Task.Delay(10); Send(i, Update | InRange | InContact, pressure); }
            Send(pixels.Length - 1, Up | InRange, 0);
            await Task.Delay(30);
            Send(pixels.Length - 1, Update, 0);
            _touched = Environment.TickCount64;
            await Settle();
        }
        finally { DestroySyntheticPointerDevice(d); }
    }

    public static async Task Mouse(Visual on, params Point[] path)
    {
        // WPF ignores the mouse for half a second after a touch, in every window.
        await Task.Delay(Math.Max(0, 600 - (int)(Environment.TickCount64 - _touched)));
        var pixels = Path(on, path);
        GetCursorPos(out var old);
        void Send(uint flags) => SendInput(1, [new() { Flags = flags }], Marshal.SizeOf<INPUT>());
        void Move(POINT p) => SendInput(1, [new() { Flags = 0xC001, Dx = Scale(p.X, 76, 78), Dy = Scale(p.Y, 77, 79) }], Marshal.SizeOf<INPUT>());
        Move(pixels[0]);
        await Task.Delay(30);
        Send(2);
        foreach (var p in pixels.Skip(1)) { await Task.Delay(10); Move(p); }
        await Task.Delay(20);
        Send(4);
        await Settle();
        Move(old);
        await Task.Delay(20);
    }

    private static int Scale(int pixel, int origin, int size) => (int)(((pixel - GetSystemMetrics(origin)) * 65536L + 32768) / GetSystemMetrics(size));

    private static async Task Settle() { await Task.Delay(60); await AppHost.Idle(); }
}
