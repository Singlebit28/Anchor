using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static Win32;

static class Program
{
    [STAThread]
    static int Main(string[] a)
    {
        if (a is ["target", ..]) return Target(a[1]);
        if (a is ["dump"]) { Dump(); return 0; }
        if (a is ["watch"]) return Watch.Run();
        if (a is ["editor"]) return EditorProbe.Run();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) => { try { await Lab.Run(a); } catch (Exception e) { Console.WriteLine("LAB ERROR " + e); } finally { app.Shutdown(); } };
        return app.Run();
    }

    static void Dump()
    {
        Console.WriteLine($"OS {Environment.OSVersion.Version}  shell window {GetShellWindow():X} dpi {GetDpiForWindow(GetShellWindow())}");
        EnumWindows((h, _) =>
        {
            var c = Cls(h); if (c is not ("Progman" or "WorkerW")) return true;
            GetWindowRect(h, out var r);
            Console.WriteLine($"{c} {h:X} z={Z(h)} vis={IsWindowVisible(h)} {r} ex={GetWindowLongPtrW(h, GWL_EXSTYLE):X}");
            EnumChildWindows(h, (k, _) => { GetWindowRect(k, out var q); Console.WriteLine($"   {Cls(k)} {k:X} parent={GetParent(k):X} vis={IsWindowVisible(k)} {q} ex={GetWindowLongPtrW(k, GWL_EXSTYLE):X}"); return true; }, 0);
            return true;
        }, 0);
    }

    /// A stand-in for "some other application", driven through stdin.
    static int Target(string title)
    {
        var w = new Window { Title = title, Left = 200, Top = 150, Width = 600, Height = 420, Background = Brushes.SteelBlue, Content = new TextBlock { Text = title, FontSize = 28 } };
        w.SourceInitialized += (_, _) => { Console.WriteLine(new WindowInteropHelper(w).Handle); };
        new Thread(() =>
        {
            while (Console.ReadLine() is { } line)
            {
                var p = line.Split(' ');
                if (p[0] == "crash") Environment.FailFast(null);
                w.Dispatcher.BeginInvoke(() =>
                {
                    var h = new WindowInteropHelper(w).Handle;
                    switch (p[0])
                    {
                        case "move": SetWindowPos(h, 0, int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), NOZORDER | NOACTIVATE); break;
                        case "min": w.WindowState = WindowState.Minimized; break;
                        case "max": w.WindowState = WindowState.Maximized; break;
                        case "restore": w.WindowState = WindowState.Normal; break;
                        case "front": SetForegroundWindow(h); break;
                        case "hang": Thread.Sleep(int.Parse(p[1])); break;
                        case "close": w.Close(); break;
                    }
                });
            }
        }) { IsBackground = true }.Start();
        return new Application().Run(w);
    }
}

sealed class Peer : IDisposable
{
    public readonly Process P; public nint H;
    public Peer(string title)
    {
        P = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["target", title]) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        H = nint.Parse(P.StandardOutput.ReadLine()!);
    }
    public void Do(string c) { P.StandardInput.WriteLine(c); P.StandardInput.Flush(); }
    public void Dispose() { try { if (!P.HasExited) P.Kill(); } catch { } P.Dispose(); }
}

static class Lab
{
    static int pass, fail;
    static void Check(string n, bool ok, string d = "") { if (ok) pass++; else fail++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {n}  {d}"); }
    static void Info(string s) => Console.WriteLine("info  " + s);
    static Task Wait(int ms = 350) => Task.Delay(ms);

    static (Window w, nint h, HwndSource s) Note(string t, bool top = false, bool perPixel = false)
    {
        var w = new Window { Title = t, Width = 260, Height = 200, Left = 60, Top = 60, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Topmost = top, AllowsTransparency = perPixel, Background = Brushes.Khaki, Content = new TextBox { Text = t, Margin = new(20), AcceptsReturn = true } };
        w.Show(); var h = new WindowInteropHelper(w).Handle; return (w, h, HwndSource.FromHwnd(h));
    }

    public static async Task Run(string[] only)
    {
        bool On(string n) => only.Length == 0 || only.Contains(n);
        if (On("survival")) await OwnershipSurvival();
        await Rights();
        if (On("desktop")) await DesktopHold();
        if (On("attach")) await Attachment();
        if (On("alpha")) await Transparency();
        Console.WriteLine($"\n{pass} passed, {fail} failed");
    }

    // Which linking techniques let a foreign window destroy or freeze a note?
    static async Task OwnershipSurvival()
    {
        Console.WriteLine("\n== Survival when the other window crashes ==");
        foreach (var kind in new[] { "none", "owner", "parent" })
        {
            using var peer = new Peer("Peer " + kind); await Wait(600);
            var (w, h, _) = Note("note " + kind); await Wait();
            if (kind == "owner") SetWindowLongPtrW(h, GWLP_HWNDPARENT, peer.H);
            if (kind == "parent") { SetWindowLongPtrW(h, GWL_STYLE, (nint)(((long)GetWindowLongPtrW(h, GWL_STYLE) & ~0x80000000L) | 0x40000000L)); SetParent(h, peer.H); }
            await Wait();
            peer.Do("hang 2500"); await Wait(200);
            var sw = Stopwatch.StartNew();
            SetWindowPos(h, 0, 90, 90, 280, 210, NOZORDER | NOACTIVATE); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Info($"{kind}: moving the note while the peer hangs took {sw.ElapsedMilliseconds} ms");
            await Wait(2600);
            peer.Do("crash"); await Wait(1500);
            Info($"{kind}: note window still exists after peer crash = {IsWindow(h)}");
            if (kind == "none") Check("unlinked note survives a crash", IsWindow(h));
            try { w.Close(); } catch (Exception e) { Info(kind + " close: " + e.Message); }
        }
    }

    // One verified click on our own window gives this process the right to change the foreground window.
    static async Task Rights()
    {
        Console.WriteLine("\n== Foreground rights ==");
        var (w, h, _) = Note("PinLab: getting focus", top: true); await Wait();
        var ok = ClickOwn(h, 8, 8); await Wait();
        Check("own click activates own window", ok && GetForegroundWindow() == h); w.Close(); await Wait();
    }

    static async Task DesktopHold()
    {
        Console.WriteLine("\n== Desktop layer without SetParent ==");
        using var peer = new Peer("Ordinary app"); await Wait(600);
        var (w, h, s) = Note("desktop note");
        SetWindowLongPtrW(h, GWL_EXSTYLE, GetWindowLongPtrW(h, GWL_EXSTYLE) | 0x80);           // WS_EX_TOOLWINDOW
        SetWindowLongPtrW(h, GWL_STYLE, GetWindowLongPtrW(h, GWL_STYLE) & ~0x30000);            // no minimize/maximize box
        var mine = false;
        s.AddHook((nint _, int m, nint wp, nint lp, ref bool handled) =>
        {
            if (m == 0x46 && !mine) unsafeZ(lp);
            return 0;
        });
        static void unsafeZ(nint lp) { var p = System.Runtime.InteropServices.Marshal.PtrToStructure<WINDOWPOS>(lp); p.flags |= NOZORDER; System.Runtime.InteropServices.Marshal.StructureToPtr(p, lp, false); }
        void Z0(nint after) { mine = true; SetWindowPos(h, after, 0, 0, 0, 0, ZONLY); mine = false; }

        Z0(1); await Wait();
        var shell = GetShellWindow();
        Check("HWND_BOTTOM lands above the shell desktop", Z(h) < Z(shell), $"note z={Z(h)} shell z={Z(shell)}");
        Check("ordinary app is above the note", Z(peer.H) < Z(h), $"app z={Z(peer.H)}");
        var before = Z(h);
        SetForegroundWindow(h); w.Activate(); await Wait();
        Check("note can take keyboard focus", GetForegroundWindow() == h);
        Check("focusing the note does not raise it", Z(peer.H) < Z(h), $"z {before} -> {Z(h)}");

        // Stand-in for Show Desktop: a foreign window jumps over the note, we climb just above it, then drop back.
        SetWindowPos(peer.H, 0, 0, 0, 0, 0, ZONLY); await Wait();
        var prev = GetWindow(peer.H, 3); Z0(prev); await Wait();
        Check("note can be lifted directly above a raised window", GetWindow(h, 2) == peer.H, $"note z={Z(h)} app z={Z(peer.H)} topmost={(GetWindowLongPtrW(h, GWL_EXSTYLE) & 8) != 0}");
        Z0(1); await Wait();
        Check("note drops back to the desktop layer", Z(peer.H) < Z(h) && Z(h) < Z(shell));
        w.Close();
    }

    static async Task Attachment()
    {
        Console.WriteLine("\n== Window attachment: unowned, z-order + WinEvents ==");
        using var a = new Peer("Target A"); using var b = new Peer("Target B"); await Wait(800);
        b.Do("move 260 220 900 640"); a.Do("move 300 200 900 640"); await Wait();
        var (w, h, _) = Note("attached to A");
        var tid = GetWindowThreadProcessId(a.H, out var pid);
        int ox = 40, oy = 80, moves = 0; bool destroyed = false; var lat = new List<uint>();
        void Seat() { var prev = GetWindow(a.H, 3); if (prev == h) return; SetWindowPos(h, prev, 0, 0, 0, 0, ZONLY); }
        void Follow() { GetWindowRect(a.H, out var r); SetWindowPos(h, 0, r.L + ox, r.T + oy, 0, 0, NOSIZE | NOZORDER | NOACTIVATE); }
        WinEventProc cb = (_, ev, hw, obj, child, _, time) =>
        {
            if (ev == 3) { if (hw != h) Seat(); return; }
            if (hw != a.H || obj != 0 || child != 0) return;
            switch (ev)
            {
                case 0x800B: if (!IsIconic(a.H)) { moves++; Follow(); Seat(); lat.Add((uint)Environment.TickCount - time); } break;
                case 0x16: ShowWindow(h, 0); break;
                case 0x17: ShowWindow(h, 8); Follow(); Seat(); break;
                case 0x8001: destroyed = true; break;
            }
        };
        nint[] hooks = [SetWinEventHook(3, 3, 0, cb, 0, 0, 0), SetWinEventHook(0x16, 0x17, 0, cb, pid, tid, 0), SetWinEventHook(0x8001, 0x8001, 0, cb, pid, tid, 0), SetWinEventHook(0x800B, 0x800B, 0, cb, pid, tid, 0)];
        Check("hooks installed", hooks.All(x => x != 0));
        Follow(); Seat(); await Wait();
        bool Offset() { GetWindowRect(a.H, out var r); GetWindowRect(h, out var n); return n.L - r.L == ox && n.T - r.T == oy; }
        bool Above() => Z(h) < Z(a.H) && Z(h) >= 0;
        async Task Front(Peer p) { AllowSetForegroundWindow(p.P.Id); p.Do("front"); await Wait(450); }

        w.Activate(); await Wait(); await Front(a);
        Check("A is foreground", GetForegroundWindow() == a.H);
        Check("note above A when A is active", Above(), $"note z={Z(h)} A z={Z(a.H)} topmost={(GetWindowLongPtrW(h, GWL_EXSTYLE) & 8) != 0}");
        for (int i = 0; i < 40; i++) { a.Do($"move {300 + i * 6} {200 + i * 3} 900 640"); await Task.Delay(8); }
        await Wait(); lat.Sort();
        Check("note follows 40 moves", Offset(), $"events={moves} latency median={lat.ElementAtOrDefault(lat.Count / 2)} ms max={lat.LastOrDefault()} ms");
        a.Do("move 540 320 700 500"); await Wait(); Check("note follows resize", Offset());

        w.Activate(); await Wait(); Check("editing: note focused and visible", GetForegroundWindow() == h && IsWindowVisible(h) && Above());
        await Front(b);
        Check("B is foreground", GetForegroundWindow() == b.H);
        Check("B covers the note", Z(b.H) < Z(h) && Above(), $"B z={Z(b.H)} note z={Z(h)} A z={Z(a.H)}");
        SetForegroundWindow(h); await Wait(); await Front(a);
        Check("back to A: note above A and B", Above() && Z(h) < Z(b.H));

        a.Do("min"); await Wait(700); Check("minimize hides note", !IsWindowVisible(h));
        a.Do("restore"); await Wait(700); Check("restore shows note", IsWindowVisible(h) && Offset() && Above());
        a.Do("max"); await Wait(700); GetWindowRect(a.H, out var mr); DwmGetWindowAttribute(a.H, 9, out RECT fr, 16);
        Info($"maximized rect {mr}, visible frame {fr}"); Check("maximize keeps note attached", Offset() && Above(), $"offset={Offset()} note z={Z(h)} A z={Z(a.H)}");
        a.Do("restore"); await Wait(700);
        a.Do("close"); await Wait(700);
        Check("close reported and note survives", destroyed && IsWindow(h));
        Check("hooks released", hooks.All(UnhookWinEvent)); GC.KeepAlive(cb); w.Close();
    }

    static async Task Transparency()
    {
        Console.WriteLine("\n== Transparency ==");
        var me = Process.GetCurrentProcess();
        var (w, h, s) = Note("alpha"); await Wait();
        SetWindowLongPtrW(h, GWL_EXSTYLE, GetWindowLongPtrW(h, GWL_EXSTYLE) | 0x80000);
        Info($"WS_EX_LAYERED kept without help = {(GetWindowLongPtrW(h, GWL_EXSTYLE) & 0x80000) != 0}");
        s.AddHook((nint _, int m, nint wp, nint lp, ref bool handled) => { if (m == 0x7C && (int)wp == GWL_EXSTYLE) { var st = System.Runtime.InteropServices.Marshal.PtrToStructure<STYLESTRUCT>(lp); st.New |= 0x80000; System.Runtime.InteropServices.Marshal.StructureToPtr(st, lp, false); handled = true; } return 0; });
        SetWindowLongPtrW(h, GWL_EXSTYLE, GetWindowLongPtrW(h, GWL_EXSTYLE) | 0x80000);
        var kept = (GetWindowLongPtrW(h, GWL_EXSTYLE) & 0x80000) != 0; var set = SetLayeredWindowAttributes(h, 0, 200, 2);
        w.Width += 40; await Wait(); GetLayeredWindowAttributes(h, out _, out var alpha, out _);
        Check("uniform alpha works on a normal WPF window", kept && set && alpha == 200, $"alpha={alpha}");
        // Blend check against a red window of our own, reading one pixel of our own note.
        var (bw, bh, _) = Note("backdrop", top: true); bw.Content = null; bw.Background = Brushes.Red; bw.Width = bw.Height = 400;
        w.Content = null; w.Background = Brushes.White; w.Topmost = true; SetWindowPos(h, -1, 0, 0, 0, 0, ZONLY); await Wait(600);
        GetWindowRect(h, out var nr); var own = GetAncestor(WindowFromPoint(new POINT { X = nr.L + 100, Y = nr.T + 100 }), 2) == h;
        var dc = GetDC(0); var px = GetPixel(dc, nr.L + 100, nr.T + 100); ReleaseDC(0, dc);
        Check("note really blends with what is behind it", own && (px & 0xFF) > 250 && ((px >> 8) & 0xFF) is > 190 and < 210, $"pixel(BGR)={px:X6}, expected about C8C8FF");
        bw.Close(); w.Close(); await Wait();
        async Task<long> Mem(bool pp) { var l = Enumerable.Range(0, 5).Select(i => Note("m" + i, perPixel: pp).w).ToList(); foreach (var x in l) { x.Width = 700; x.Height = 700; } await Wait(900); me.Refresh(); var v = me.PrivateMemorySize64; l.ForEach(x => x.Close()); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); await Wait(600); return v; }
        await Mem(false); var plain = await Mem(false); var pp = await Mem(true);
        Info($"private memory, 5 windows 700x700: plain {plain >> 20} MB, AllowsTransparency {pp >> 20} MB");
    }
}
