using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using static Win32;

/// Passive logger for Show Desktop. It never sends input: the person pressing Win+D does.
static class Watch
{
    public static int Run()
    {
        var w = new Window { Title = "PinLab watch", Left = 80, Top = 80, Width = 300, Height = 140, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Content = "Desktop note stand-in.\nPress Win+D now. Ctrl+C in the terminal to stop." };
        w.Show(); var h = new WindowInteropHelper(w).Handle; var shell = GetShellWindow();
        SetWindowLongPtrW(h, GWL_EXSTYLE, GetWindowLongPtrW(h, GWL_EXSTYLE) | 0x80);
        SetWindowLongPtrW(h, GWL_STYLE, GetWindowLongPtrW(h, GWL_STYLE) & ~0x30000);
        SetWindowPos(h, 1, 0, 0, 0, 0, ZONLY);
        string State() => $"note z={Z(h)} shell z={Z(shell)} noteVisible={IsWindowVisible(h)} iconic={IsIconic(h)} {(Z(h) < Z(shell) ? "" : "<-- DESKTOP COVERS NOTE")}";
        var t0 = Environment.TickCount; void Log(string s) => Console.WriteLine($"{Environment.TickCount - t0,7} ms  {s}");
        WinEventProc cb = (_, ev, hw, obj, child, _, _) =>
        {
            var c = Cls(hw); var isShell = c is "Progman" or "WorkerW";
            if (ev == 3) Log($"FOREGROUND {c} | {State()}");
            else if (ev is 0x16 or 0x17 && obj == 0) Log($"{(ev == 0x16 ? "MINIMIZE" : "RESTORE")} {c}");
            else if (isShell && obj is 0 or -4) Log($"0x{ev:X} on {c} | {State()}");
        };
        nint[] hooks = [SetWinEventHook(3, 3, 0, cb, 0, 0, 0), SetWinEventHook(0x16, 0x17, 0, cb, 0, 0, 0), SetWinEventHook(0x8002, 0x8004, 0, cb, 0, 0, 0)];
        // Lab-only poll: reveals z-order changes that raise no event at all.
        var last = ""; var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) => { var covered = Z(h) > Z(shell) ? "covered by desktop" : "above desktop"; if (covered != last) Log($"POLL note is now {covered}"); last = covered; };
        timer.Start(); Log("watching | " + State());
        new Application().Run(); GC.KeepAlive(cb); return 0;
    }
}
