using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

/// Prototype for Anchor Ink. Questions: do simulated touch and pen reach WPF; can one surface send fingers to the ink and the mouse to
/// the text; does ink stay with the text while an outer ScrollViewer scrolls both; and what does that cost in a long note?
static class InkLab
{
    static readonly List<string> Log = [];
    static Window _w = null!; static RichTextBox _box = null!; static ScrollViewer _scroll = null!; static Grid _surface = null!;

    [STAThread]
    static int Main()
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // as Anchor does
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Dispatcher.CurrentDispatcher.BeginInvoke(async () => { try { await Run(); } catch (Exception e) { Console.WriteLine(e); } Dispatcher.CurrentDispatcher.InvokeShutdown(); });
        Dispatcher.Run();
        return 0;
    }

    static void Build(int lines, bool outer)
    {
        _box = new RichTextBox { FontSize = 14, IsUndoEnabled = false, BorderThickness = default, Background = Brushes.Transparent, VerticalScrollBarVisibility = outer ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto };
        _box.Document.Blocks.Clear();
        _box.Document.Blocks.AddRange(Enumerable.Range(1, lines).Select(i => new Paragraph(new Run($"Line {i} of a note with words to wrap and circle, and then some more")) { Margin = new Thickness(0) }).ToList());
        _surface = new Grid { Background = Brushes.Transparent };
        _surface.Children.Add(_box);
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = outer ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled, Content = _surface };
        _w = new Window { Content = _scroll, Left = 500, Top = 150, Width = 340, Height = 420, Topmost = true, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Background = Brushes.White };
        Stylus.SetIsPressAndHoldEnabled(_surface, false); Stylus.SetIsFlicksEnabled(_surface, false); Stylus.SetIsTapFeedbackEnabled(_surface, false);
    }

    static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    static async Task Run()
    {
        Build(60, outer: true);
        var active = new Dictionary<int, int>();
        void Note(string s) { Log.Add(s); }
        _surface.PreviewStylusDown += (_, e) =>
        {
            Note($"down id={e.StylusDevice.Id} {e.StylusDevice.TabletDevice?.Type} inverted={e.StylusDevice.Inverted}");
            active[e.StylusDevice.Id] = 0; e.StylusDevice.Capture(_surface); e.Handled = true;
        };
        _surface.PreviewStylusMove += (_, e) => { if (active.ContainsKey(e.StylusDevice.Id)) { var p = e.GetStylusPoints(_surface); active[e.StylusDevice.Id] += p.Count; Pressure = p[^1].PressureFactor; Last = p[^1].ToPoint(); e.Handled = true; } };
        _surface.PreviewStylusUp += (_, e) => { if (active.Remove(e.StylusDevice.Id, out var n)) { Note($"up id={e.StylusDevice.Id} points={n} pressure={Pressure:0.00} at={Last.X:0},{Last.Y:0}"); e.StylusDevice.Capture(null); e.Handled = true; } };
        _surface.LostStylusCapture += (_, e) => { if (active.Remove(e.StylusDevice.Id)) Note($"lost capture id={e.StylusDevice.Id}"); };
        _surface.PreviewMouseDown += (_, e) => Note($"mouse down, from stylus={e.StylusDevice is not null}");
        _surface.PreviewTouchDown += (_, _) => Note("touch down event");
        _box.SelectionChanged += (_, _) => Selections++;
        _w.Show(); await Idle(); await Task.Delay(300);
        var h = new WindowInteropHelper(_w).Handle;
        Point P(double x, double y) => _scroll.PointToScreen(new Point(x, y));

        Console.WriteLine($"touch injection ready: {Native.InitializeTouchInjection(10, 3)}  tablets: {string.Join(", ", Tablet.TabletDevices.Cast<TabletDevice>().Select(t => t.Type + ":" + t.Name))}");
        await Section("one finger", async () => await Native.Touch(h, [[P(60, 60), P(200, 120)]]));
        await Section("two fingers", async () => await Native.Touch(h, [[P(60, 200), P(60, 100)], [P(160, 200), P(160, 100)]]));
        await Section("cancelled finger", async () => await Native.Touch(h, [[P(60, 200), P(60, 100)]], cancel: true));
        await Section("pen, pressure 0.8", async () => await Native.Pen(h, P(60, 60), P(200, 120), 820, false));
        await Section("pen eraser end", async () => await Native.Pen(h, P(60, 60), P(200, 120), 500, true));
        Selections = 0;
        await Section("mouse click", async () => { await Native.Click(h, P(100, 100)); });
        Console.WriteLine($"   caret moved by the mouse: {Selections > 0}, focus in text: {_box.IsKeyboardFocused}");

        // Does the caret pull the outer viewer along, and do ink and text share coordinates while scrolled?
        _box.CaretPosition = _box.Document.ContentEnd; _box.Focus(); await Idle();
        Console.WriteLine($"caret at the end scrolls the outer viewer to {_scroll.VerticalOffset:0} of {_scroll.ScrollableHeight:0} (own offset {_box.VerticalOffset:0})");
        Rect Line(int i) => ((Paragraph)_box.Document.Blocks.ElementAt(i)).ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var a = _box.TranslatePoint(Line(30).TopLeft, _surface); _scroll.ScrollToVerticalOffset(100); await Idle(); var b = _box.TranslatePoint(Line(30).TopLeft, _surface);
        Console.WriteLine($"line 30 on the surface before and after scrolling: {a.Y:0.00} / {b.Y:0.00}");
        ((Paragraph)_box.Document.Blocks.ElementAt(29)).Margin = new Thickness(0, 150, 0, 0); _surface.UpdateLayout();
        Console.WriteLine($"after giving line 30 a 150 top margin it moved by {_box.TranslatePoint(Line(30).TopLeft, _surface).Y - b.Y:0.00}");
        _box.CaretPosition = ((Paragraph)_box.Document.Blocks.ElementAt(29)).ContentStart; EditingCommands.EnterParagraphBreak.Execute(null, _box);
        Console.WriteLine($"Enter at the start copies the margin: {string.Join(" / ", _box.Document.Blocks.Skip(28).Take(3).Select(x => x.Margin.Top))}");
        _box.CaretPosition = ((Paragraph)_box.Document.Blocks.ElementAt(30)).ContentEnd; EditingCommands.EnterParagraphBreak.Execute(null, _box);
        Console.WriteLine($"Enter at the end copies the margin:   {string.Join(" / ", _box.Document.Blocks.Skip(28).Take(5).Select(x => x.Margin.Top))}");
        _w.Close();

        foreach (var outer in new[] { false, true })
            foreach (var lines in new[] { 200, 5000 })
            {
                Build(lines, outer);
                var clock = Stopwatch.StartNew(); _w.Show(); await Idle(); var open = clock.ElapsedMilliseconds;
                _box.CaretPosition = ((Paragraph)_box.Document.Blocks.ElementAt(lines / 2)).ContentEnd; await Idle();
                var keys = new List<double>();
                for (var i = 0; i < 15; i++) { clock.Restart(); _box.CaretPosition.InsertTextInRun("x"); await Idle(); keys.Add(clock.Elapsed.TotalMilliseconds); }
                clock.Restart(); _w.Width = 420; await Idle(); var resize = clock.ElapsedMilliseconds;
                Console.WriteLine($"{(outer ? "outer viewer" : "own scrolling")}, {lines} lines: open {open} ms, key median {keys.Order().ElementAt(7):0.0} ms, worst {keys.Max():0.0} ms, resize {resize} ms");
                _w.Close(); await Idle();
            }
    }

    static double Pressure; static Point Last; static int Selections;
    static async Task Section(string name, Func<Task> act) { Log.Clear(); await act(); await Task.Delay(150); await Idle(); Console.WriteLine($"{name}:\n   {string.Join("\n   ", Log)}"); }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO { public int Type; public uint Id, Frame, Flags; public nint Source, Target; public POINT Pixel, Himetric, PixelRaw, HimetricRaw; public uint Time, History; public int Data; public uint Keys; public ulong Perf; public int Button; }
    [StructLayout(LayoutKind.Sequential)] struct TOUCH { public POINTER_INFO Info; public uint Flags, Mask; public RECT Contact, ContactRaw; public uint Orientation, Pressure; }
    [StructLayout(LayoutKind.Sequential)] struct PEN { public POINTER_INFO Info; public uint Flags, Mask, Pressure, Rotation; public int TiltX, TiltY; }
    [StructLayout(LayoutKind.Explicit, Size = 152)] struct TYPEINFO { [FieldOffset(0)] public int Type; [FieldOffset(8)] public PEN Pen; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type, Align; public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }
    [DllImport("user32")] public static extern bool InitializeTouchInjection(uint max, uint mode);
    [DllImport("user32", SetLastError = true)] static extern bool InjectTouchInput(uint n, [In] TOUCH[] t);
    [DllImport("user32", SetLastError = true)] static extern nint CreateSyntheticPointerDevice(int type, uint max, int mode);
    [DllImport("user32", SetLastError = true)] static extern bool InjectSyntheticPointerInput(nint device, [In] TYPEINFO[] t, uint n);
    [DllImport("user32")] static extern void DestroySyntheticPointerDevice(nint device);
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] i, int size);

    static POINT Px(Point p) => new() { X = (int)p.X, Y = (int)p.Y };
    static void Guard(nint h, Point p) { if (GetAncestor(WindowFromPoint(Px(p)), 2) != h) throw new Exception("something else is in front"); }
    const uint InRange = 2, InContact = 4, Down = 0x10000, Update = 0x20000, Up = 0x40000, Canceled = 0x8000;

    public static async Task Touch(nint h, Point[][] fingers, bool cancel = false)
    {
        foreach (var f in fingers) foreach (var p in f) Guard(h, p);
        TOUCH[] At(double t, uint flags) => [.. fingers.Select((f, i) => { var q = Px(f[0] + (f[1] - f[0]) * t); return new TOUCH { Info = new() { Type = 2, Id = (uint)i, Flags = flags, Pixel = q }, Mask = 1, Contact = new() { L = q.X - 2, T = q.Y - 2, R = q.X + 2, B = q.Y + 2 } }; })];
        void Send(TOUCH[] t) { if (!InjectTouchInput((uint)t.Length, t)) Console.WriteLine("   inject failed " + Marshal.GetLastWin32Error()); }
        Send(At(0, Down | InRange | InContact));
        for (var i = 1; i <= 12; i++) { await Task.Delay(12); Send(At(i / 12.0, Update | InRange | InContact)); }
        await Task.Delay(12);
        Send(At(1, cancel ? Up | Canceled : Up));
    }

    public static async Task Pen(nint h, Point a, Point b, uint pressure, bool eraser)
    {
        Guard(h, a); Guard(h, b);
        var d = CreateSyntheticPointerDevice(3, 1, 3);
        if (d == 0) { Console.WriteLine("   no synthetic pen " + Marshal.GetLastWin32Error()); return; }
        void Send(double t, uint flags, uint press) { if (!InjectSyntheticPointerInput(d, [new() { Type = 3, Pen = new() { Info = new() { Type = 3, Flags = flags, Pixel = Px(a + (b - a) * t) }, Flags = eraser ? 6u : 0, Mask = 1, Pressure = press } }], 1)) Console.WriteLine("   pen inject failed " + Marshal.GetLastWin32Error()); }
        Send(0, Update | InRange, 0); await Task.Delay(30);
        Send(0, Down | InRange | InContact, pressure);
        for (var i = 1; i <= 12; i++) { await Task.Delay(12); Send(i / 12.0, Update | InRange | InContact, pressure); }
        Send(1, Up | InRange, 0); await Task.Delay(30); Send(1, Update, 0);
        await Task.Delay(50); DestroySyntheticPointerDevice(d);
    }

    public static async Task Click(nint h, Point p)
    {
        Guard(h, p); GetCursorPos(out var old); SetCursorPos((int)p.X, (int)p.Y); await Task.Delay(30);
        SendInput(2, [new() { Flags = 2 }, new() { Flags = 4 }], Marshal.SizeOf<INPUT>()); await Task.Delay(60); SetCursorPos(old.X, old.Y);
    }
}
