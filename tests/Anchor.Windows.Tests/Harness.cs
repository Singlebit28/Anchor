using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anchor.Windows.Pinning;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // these tests share one real desktop

namespace Anchor.Windows.Tests;

/// <summary>Runs a test on a WPF thread with a live message loop, as in the app.</summary>
static class Ui
{
    public static Task Run(Func<Task> test)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try { await test(); done.SetResult(); }
                catch (Exception e) { done.SetException(e); }
                finally { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Waits for a condition instead of a fixed time, so passing tests stay quick.</summary>
    public static async Task<bool> Until(Func<bool> condition, int timeoutMs = 3000)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < timeoutMs; await Task.Delay(15)) if (condition()) return true;
        return condition();
    }
}

static class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type, Align; public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32")] public static extern bool PostMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern nint SendMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint f);
    [DllImport("user32")] public static extern bool ShowWindow(nint h, int c);
    [DllImport("user32")] public static extern uint GetGuiResources(nint process, uint kind);
    [DllImport("user32")] static extern nint GetTopWindow(nint h);
    [DllImport("user32")] static extern nint GetWindow(nint h, uint c);
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] i, int size);

    /// <summary>Depth in the window stack, 0 = front.</summary>
    public static int Z(nint h) { var i = 0; for (var w = GetTopWindow(0); w != 0; w = GetWindow(w, 2), i++) if (w == h) return i; return int.MaxValue; }

    /// <summary>A real mouse drag that starts on our own window, or fails without pressing anything.</summary>
    public static async Task Drag(nint window, (double X, double Y) from, (double X, double Y) to, int holdMs = 80)
    {
        var p = new POINT { X = (int)from.X, Y = (int)from.Y };
        Assert.True(GetAncestor(WindowFromPoint(p), 2) == window, "something else is in front of the start point");
        GetCursorPos(out var old);
        SetCursorPos(p.X, p.Y);
        await Task.Delay(60);
        SendInput(1, [new INPUT { Flags = 2 }], Marshal.SizeOf<INPUT>());
        // Moving a window runs a loop inside Windows, so the rest of the drag comes from another thread.
        await Task.Run(async () =>
        {
            for (var i = 1; i <= 12; i++) { await Task.Delay(20); SetCursorPos((int)(from.X + (to.X - from.X) * i / 12), (int)(from.Y + (to.Y - from.Y) * i / 12)); SendInput(1, [new INPUT { Flags = 1 }], Marshal.SizeOf<INPUT>()); }
            await Task.Delay(holdMs);
            SendInput(1, [new INPUT { Flags = 4 }], Marshal.SizeOf<INPUT>());
            await Task.Delay(80);
            SetCursorPos(old.X, old.Y);
        });
        await Task.Delay(100);
    }

    /// <summary>
    /// Windows lets only the process that received the last input choose the foreground window. One click on
    /// a window of our own earns that right. It clicks nothing unless that pixel is really ours.
    /// </summary>
    public static async Task EarnFocusRights()
    {
        var w = new Window { Width = 120, Height = 80, Left = 40, Top = 40, Topmost = true, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, Background = Brushes.DarkSeaGreen };
        w.Show();
        var h = new WindowInteropHelper(w).Handle;
        await Task.Delay(150);
        GetWindowRect(h, out var r);
        var p = new POINT { X = r.L + 30, Y = r.T + 30 };
        if (GetAncestor(WindowFromPoint(p), 2) == h)
        {
            GetCursorPos(out var old);
            SetCursorPos(p.X, p.Y);
            SendInput(2, [new INPUT { Flags = 2 }, new INPUT { Flags = 4 }], Marshal.SizeOf<INPUT>());
            await Task.Delay(60);
            SetCursorPos(old.X, old.Y);
        }
        Assert.True(await Ui.Until(() => GetForegroundWindow() == h), "Could not get focus. Is the screen locked, or is another program holding the foreground?");
        w.Close();
    }
}

sealed class Peer : IDisposable
{
    private readonly Process _process;
    public nint Handle { get; }

    public Peer(string title)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Anchor.TestTarget.exe");
        _process = Process.Start(new ProcessStartInfo(exe, [title]) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        Handle = nint.Parse(_process.StandardOutput.ReadLine()!);
        Ready = Ui.Until(() => Win.IsWindowVisible(Handle));
    }

    public Task<bool> Ready { get; }
    public void Do(string command) { _process.StandardInput.WriteLine(command); _process.StandardInput.Flush(); }

    public async Task Front()
    {
        Win.AllowSetForegroundWindow(_process.Id);
        Do("front");
        Assert.True(await Ui.Until(() => Win.GetForegroundWindow() == Handle), "target did not come to the front");
    }

    public void Dispose() { try { if (!_process.HasExited) _process.Kill(); } catch (InvalidOperationException) { } _process.Dispose(); }
}

/// <summary>A bare WPF window wired to a NotePin the same way the app does it.</summary>
sealed class TestNote : IDisposable
{
    public Window Window { get; }
    public nint Handle { get; }
    public NotePin Pin { get; }
    public Core.Pinning.PinStateMachine State { get; }
    public int Lost { get; private set; }

    public TestNote(PinningService service, int x = 220, int y = 200)
    {
        Window = new Window { Title = "test note", Left = x, Top = y, Width = 220, Height = 160, WindowStyle = WindowStyle.None, ShowActivated = false, Background = Brushes.Khaki };
        Window.Show();
        Handle = new WindowInteropHelper(Window).Handle;
        Pin = service.Register(Handle);
        State = new(Pin);
        State.Detach();
        Pin.TargetLost += () => { Lost++; State.Detach(); };
        HwndSource.FromHwnd(Handle).AddHook((nint _, int m, nint w, nint l, ref bool handled) => { handled = Pin.HandleMessage(m, w, l); return 0; });
    }

    public (int L, int T) Position { get { Win.GetWindowRect(Handle, out var r); return (r.L, r.T); } }
    public bool Visible => Win.IsWindowVisible(Handle);
    public (long, long) Styles => (Win.GetWindowLongPtrW(Handle, -16), Win.GetWindowLongPtrW(Handle, -20));
    public void Dispose() { Pin.Dispose(); Window.Close(); }
}
