using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anchor.Core.Models;
using Anchor.Windows.Display;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.App.Controls;

/// <summary>
/// Fingers, pen and mouse. Everything is decided when something touches the page: either the ink takes it until it is lifted, or the
/// text view gets it as if there were no ink.
/// </summary>
public sealed partial class InkSurface
{
    private enum Gesture { None, Draw, Line, Erase, Lasso, Move, Resize, Pan, Pinch, Ruler, TurnRuler, Spent }

    /// <summary>A stroke this young or short can still turn out to be the first finger of two.</summary>
    private const double ProvisionalTime = 300, ProvisionalLength = 24;
    /// <summary>After the pen was near, touches are taken for the resting hand.</summary>
    private const int PalmTime = 700;
    private const int LongestStroke = 20_000; // points; far below what the file allows

    private readonly Dictionary<int, Point> _fingers = []; // in the view, not on the page, which moves
    private readonly DispatcherTimer _edge = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private Gesture _gesture;
    private object? _by; // the device that draws
    private bool _byFinger, _tookStylus;
    private long _penSeen = -PalmTime, _started, _atEdge;
    private double _travelled;
    private Point? _tap; // where a finger with the text tool came down
    private Point _last, _viewLast; // on the page; in the view
    private (InkKind Kind, uint Color, double Size) _ink1;
    private Func<Point, Point>? _along;
    private Dictionary<Guid, IReadOnlyList<InkStroke>> _cut = [];
    private readonly List<Point> _loop = [];

    private void Listen()
    {
        Stylus.SetIsFlicksEnabled(_page, false);
        _page.PreviewStylusDown += OnStylusDown;
        _page.PreviewStylusMove += OnStylusMove;
        _page.PreviewStylusUp += OnStylusUp;
        _page.PreviewStylusInAirMove += (_, e) => SeePen(e.StylusDevice);
        _page.PreviewStylusInRange += (_, e) => SeePen(e.StylusDevice);
        _page.LostStylusCapture += OnStylusLost;
        _page.PreviewMouseDown += OnMouseDown;
        _page.PreviewMouseMove += OnMouseMove;
        _page.PreviewMouseUp += OnMouseUp;
        _page.MouseLeave += (_, _) => _marks.Eraser = null;
        _page.LostMouseCapture += (_, _) => { if (_by is MouseDevice) End(true); };
        _edge.Tick += OnEdge;
        // Typing: the ink never takes the keyboard, but after a drawing below the text, the text goes on below the drawing.
        AddHandler(PreviewTextInputEvent, new TextCompositionEventHandler((_, e) => { if (InText(e) && e.Text.Length > 0 && !char.IsControl(e.Text[0])) e.Handled = GoOnBelow(e.Text) == Below.Typed; }));
        CommandManager.AddPreviewExecutedHandler(this, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste || !InText(e) || GoOnBelow("") == Below.No || _body.Editor is not { } box) return;
            e.Handled = true;
            box.Paste();
        });
    }

    /// <summary>What the mouse, a finger and a pen do can differ, so all of it is set in one place.</summary>
    private void UpdateMode()
    {
        _body.IsReadOnly = Mode == InputMode.Notepad;
        var free = Mode != InputMode.Note && Tool != InkTool.Text;
        var fingerDraws = free && Takes(finger: true, mouse: false);
        PanningMode = fingerDraws ? PanningMode.None : PanningMode.Both; // otherwise WPF scrolls with a finger as in any list
        Stylus.SetIsPressAndHoldEnabled(_page, !free);
        Stylus.SetIsTapFeedbackEnabled(_page, !free);
        Stylus.SetIsTouchFeedbackEnabled(_page, !free);
        _page.ForceCursor = Takes(finger: false, mouse: true);
        _page.Cursor = !_page.ForceCursor ? null : Tool switch { InkTool.Hand => Cursors.SizeAll, InkTool.Lasso or InkTool.Line => Cursors.Cross, InkTool.Eraser => Cursors.None, _ => Cursors.Pen };
        if (Tool != InkTool.Eraser || !_page.ForceCursor) _marks.Eraser = null;
        if (Mode == InputMode.Note) { ShowRuler(false); Select([]); }
    }

    private bool Takes(bool finger, bool mouse) => Mode switch
    {
        InputMode.Note => false,
        InputMode.Notepad => true, // a finger that may not draw scrolls
        _ when Tool == InkTool.Text => false,
        _ when finger => FingerDraws || Tool == InkTool.Hand,
        _ when mouse => Tools.MouseDraws || Tool is InkTool.Eraser or InkTool.Lasso or InkTool.Line or InkTool.Hand,
        _ => true,
    };

    private bool FingerDraws => Tools is { FingerDraws: true, PenOnly: false };

    /// <summary>Whether a press is on something of its own: the buttons at a selection, or with the hand tool a checkbox or button of the note.</summary>
    private bool IsOnControl(object source)
    {
        for (var e = source as DependencyObject; e is not null && e != _page; e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
            if (e == _bar || Tool == InkTool.Hand && e is ButtonBase) return true;
        return false;
    }

    private static bool IsOnButton(object source)
    {
        for (var e = source as DependencyObject; e is not null; e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e)) if (e is ButtonBase) return true;
        return false;
    }

    private static bool IsFinger(StylusDevice d) => d.TabletDevice?.Type == TabletDeviceType.Touch;
    private static bool InText(RoutedEventArgs e) => e.OriginalSource is NoteTextBox or FlowDocument or TextElement;

    private void SeePen(StylusDevice d) { if (!IsFinger(d)) _penSeen = Environment.TickCount64; }

    // ---- Pen and fingers ----

    private void OnStylusDown(object sender, StylusDownEventArgs e)
    {
        var (device, finger) = (e.StylusDevice, IsFinger(e.StylusDevice));
        SeePen(device);
        _tookStylus = Takes(finger, mouse: false) && !IsOnControl(e.OriginalSource);
        if (!_tookStylus)
        {
            _goOnBelow = false;
            Select([]);
            _tap = finger && Tool == InkTool.Text && Mode == InputMode.Both ? e.GetPosition(this) : null;
            return;
        }
        e.Handled = true;
        var (page, view) = (e.GetPosition(_page), e.GetPosition(this));
        if (finger)
        {
            if (Environment.TickCount64 - _penSeen < PalmTime || _by is not null && !_byFinger) return;
            _fingers[device.Id] = view;
            device.Capture(_page);
            if (_fingers.Count == 2 && _gesture is not Gesture.Spent and not Gesture.None && IsProvisional)
            {
                // The first finger was not writing after all: whatever it did so far is taken back.
                var ruler = _gesture == Gesture.Ruler;
                Cancel();
                _gesture = ruler ? Gesture.TurnRuler : Gesture.Pinch;
                _by = device;
                _byFinger = true;
            }
            else if (_gesture == Gesture.None && _fingers.Count == 1) Begin(device, page, view, InkPoint.NoPressure, finger: true, erase: false);
            return;
        }
        if (_byFinger) { _fingers.Clear(); Cancel(); } // the hand landed before the pen
        if (_gesture != Gesture.None) return;
        device.Capture(_page);
        Begin(device, page, view, e.GetStylusPoints(_page).FirstOrDefault().PressureFactor, finger: false, erase: device.Inverted);
    }

    private void OnStylusMove(object sender, StylusEventArgs e)
    {
        SeePen(e.StylusDevice);
        if (!_tookStylus) return;
        e.Handled = true;
        var view = e.GetPosition(this);
        if (_gesture is Gesture.Pinch or Gesture.TurnRuler) { if (_fingers.ContainsKey(e.StylusDevice.Id)) MoveTwo(e.StylusDevice.Id, view); return; }
        if (_by != e.StylusDevice) return;
        if (_byFinger) _fingers[e.StylusDevice.Id] = view;
        Continue([.. e.GetStylusPoints(_page).Select(p => (p.ToPoint(), _byFinger ? InkPoint.NoPressure : p.PressureFactor))], view);
    }

    private void OnStylusUp(object sender, StylusEventArgs e)
    {
        // A tap with the text tool asks for the touch keyboard. By itself WPF shows it only when the text did not have the focus yet.
        if (_tap is { } tap && (e.GetPosition(this) - tap).Length < 10 && !IsOnButton(e.OriginalSource) && PresentationSource.FromVisual(this) is HwndSource window)
            Dispatcher.BeginInvoke(() => TouchKeyboard.Show(window.Handle));
        _tap = null;
        if (!_tookStylus) return;
        // Not marked as handled: WPF would take the press for unfinished, and swallow the next tap, on whatever button that is. OnMouseUp stops its copy.
        Lift(e.StylusDevice, done: true);
        e.StylusDevice.Capture(null);
    }

    /// <summary>Windows took the touch away, for example for a system gesture. What was really drawn is kept; a mere touch was not meant.</summary>
    private void OnStylusLost(object sender, StylusEventArgs e) => Lift(e.StylusDevice, done: false);

    private void Lift(StylusDevice device, bool done)
    {
        _fingers.Remove(device.Id);
        if (_gesture is Gesture.Pinch or Gesture.TurnRuler) (_gesture, _by) = (Gesture.Spent, null); // the other finger must not start to write
        else if (_by == device) End(done || !_byFinger || _travelled >= ProvisionalLength);
        if (_gesture == Gesture.Spent && _fingers.Count == 0) (_gesture, _byFinger) = (Gesture.None, false);
    }

    private bool IsProvisional => _byFinger && (Environment.TickCount64 - _started < ProvisionalTime || _travelled < ProvisionalLength);

    /// <summary>Two fingers scroll, and zoom if that is turned on. On the ruler they move and turn it.</summary>
    private void MoveTwo(int id, Point view)
    {
        if (_fingers.Count < 2) return;
        var (was, other) = (_fingers[id], _fingers.First(f => f.Key != id).Value);
        _fingers[id] = view;
        var (before, after) = (was - other, view - other);
        var middle = other + after / 2;
        if (_gesture == Gesture.TurnRuler)
        {
            _ruler!.MoveTo(_ruler.Center + (view - was) / 2 / Zoom);
            if (before.Length > 20 && after.Length > 20) _ruler.Turn(Vector.AngleBetween(before, after));
            return;
        }
        ScrollTo(HorizontalOffset - (view.X - was.X) / 2, VerticalOffset - (view.Y - was.Y) / 2);
        if (Tools.PinchZoom && before.Length > 20 && after.Length > 20) { UpdateLayout(); SetZoom(Zoom * after.Length / before.Length, middle); }
    }

    // ---- Mouse ----

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        // WPF repeats every touch as a mouse press. If the ink took the touch, the text must not see that.
        if (e.StylusDevice is not null) { e.Handled = _tookStylus; return; }
        if (!Takes(finger: false, mouse: true) || IsOnControl(e.OriginalSource)) { if (e.ChangedButton == MouseButton.Left && !IsOnControl(e.OriginalSource)) { _goOnBelow = false; Select([]); } return; }
        e.Handled = true;
        if (e.ChangedButton != MouseButton.Left || _gesture != Gesture.None) return;
        // Who draws with the mouse here goes on with it after a change to Both.
        if (Mode == InputMode.Notepad && Tool is InkTool.Pen or InkTool.Pencil or InkTool.Highlighter) _settings.UpdateTools(t => t with { MouseDraws = true });
        _page.CaptureMouse();
        Begin(e.MouseDevice, e.GetPosition(_page), e.GetPosition(this), InkPoint.NoPressure, finger: false, erase: false);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice is not null) { e.Handled = _tookStylus; return; }
        var at = e.GetPosition(_page);
        if (_by is MouseDevice) { e.Handled = true; Continue([(at, InkPoint.NoPressure)], e.GetPosition(this)); }
        if (Tool == InkTool.Eraser && _page.ForceCursor) _marks.Eraser = (at, Tools.EraserSize);
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null) { e.Handled = _tookStylus; return; }
        if (e.ChangedButton == MouseButton.Right && Takes(finger: false, mouse: true) && !IsOnControl(e.OriginalSource)) { e.Handled = true; OpenInkMenu(); return; }
        if (_by is not MouseDevice || e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        End(true);
        _page.ReleaseMouseCapture();
    }

    /// <summary>The text view inside shows its whole height, so it must not swallow the wheel.</summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_ruler is not null && _ruler.Covers(e.GetPosition(_page))) _ruler.Nudge(Math.Sign(e.Delta) * (Keyboard.Modifiers == ModifierKeys.Shift ? 5 : 1));
        else if (Keyboard.Modifiers == ModifierKeys.Control && Tools.PinchZoom) SetZoom(Zoom * Math.Pow(1.1, e.Delta / 120.0), e.GetPosition(this));
        else if (Keyboard.Modifiers == ModifierKeys.Shift) ScrollTo(HorizontalOffset - e.Delta * 0.4, VerticalOffset);
        else ScrollTo(HorizontalOffset, VerticalOffset - e.Delta / 120.0 * (SystemParameters.WheelScrollLines < 0 ? ViewportHeight : SystemParameters.WheelScrollLines * 16));
    }

    // ---- What a press does, whichever device it came from ----

    private void Begin(object by, Point page, Point view, double pressure, bool finger, bool erase)
    {
        UpdateLayout(); // a stroke right after typing must see where the text is now
        (_by, _byFinger, _started, _travelled, _last, _viewLast, _atEdge) = (by, finger, Environment.TickCount64, 0, page, view, 0);
        if (!IsKeyboardFocusWithin) Focus(); // never moves the caret, and never brings up the touch keyboard
        if (_ruler is not null && _ruler.Covers(page)) { _gesture = Gesture.Ruler; return; }
        var tool = erase ? InkTool.Eraser : finger && !FingerDraws ? InkTool.Hand : Tool;
        if (tool == InkTool.Lasso && _selected.Count > 0 && Grab(page)) return;
        if (tool != InkTool.Lasso) Select([]);
        _gesture = tool switch { InkTool.Eraser => Gesture.Erase, InkTool.Lasso => Gesture.Lasso, InkTool.Line => Gesture.Line, InkTool.Hand => Gesture.Pan, _ => Gesture.Draw };
        switch (_gesture)
        {
            case Gesture.Draw or Gesture.Line:
                _ink1 = Brush(tool);
                _along = _ruler?.EdgeNear(page, _ink1.Size / 2);
                if (_along is not null) { _gesture = Gesture.Line; _last = _along(page); }
                _ink.Begin(_ink1.Kind, _ink1.Color, _ink1.Size);
                _ink.Extend([Sample(_last, pressure)]);
                break;
            case Gesture.Erase:
                _note.Flush();
                _cut = [];
                Erase(page, page);
                break;
            case Gesture.Lasso:
                Select([]);
                _loop.Clear();
                _loop.Add(page);
                break;
        }
        if (_gesture != Gesture.Pan) _edge.Start();
    }

    private void Continue(IReadOnlyList<(Point At, float Pressure)> points, Point view)
    {
        if (points.Count == 0) return;
        _travelled += (view - _viewLast).Length;
        var moved = view - _viewLast;
        _viewLast = view;
        var at = points[^1].At;
        switch (_gesture)
        {
            case Gesture.Pan:
                ScrollTo(HorizontalOffset - moved.X, VerticalOffset - moved.Y);
                break;
            case Gesture.Ruler: _ruler!.MoveTo(_ruler.Center + moved / Zoom); break;
            case Gesture.Draw:
                var next = new List<InkPoint>();
                foreach (var (p, pressure) in points)
                {
                    // Closer samples than this are noise from the screen's own grid.
                    if ((p - _last).Length < 0.6) continue;
                    next.Add(Sample(_last = p, pressure));
                }
                if (next.Count > 0) _ink.Extend(next);
                if (_ink.LivePoints.Count >= LongestStroke) { var (by, finger) = (_by!, _byFinger); End(true); Begin(by, at, view, points[^1].Pressure, finger, erase: false); }
                break;
            case Gesture.Line: _ink.Redraw([_ink.LivePoints[0], Sample(Straight(at), InkPoint.NoPressure)]); break;
            case Gesture.Erase:
                foreach (var (p, _) in points) { Erase(_last, p); _last = p; }
                _marks.Eraser = (at, Tools.EraserSize);
                break;
            case Gesture.Lasso:
                if ((at - _loop[^1]).Length > 2) { _loop.Add(at); _marks.Loop = _loop; }
                break;
            case Gesture.Move or Gesture.Resize: Drag(at); break;
        }
    }

    private void End(bool keep)
    {
        var gesture = _gesture;
        if (gesture == Gesture.None) return;
        _edge.Stop();
        (_gesture, _by) = (_byFinger && _fingers.Count > 0 ? Gesture.Spent : Gesture.None, null);
        if (_gesture == Gesture.None) _byFinger = false;
        switch (gesture)
        {
            case Gesture.Draw or Gesture.Line:
                var points = _ink.End();
                if (!keep || points.Count == 0) break;
                if (gesture == Gesture.Line && points.Count < 2) break;
                Commit(ink => (ink, [new InkStroke(Guid.NewGuid(), _ink1.Kind, _ink1.Color, _ink1.Size, [.. points])]));
                UpdateLayout(); // the finished stroke replaces the live one in the same frame
                break;
            case Gesture.Erase:
                if (!Takes(finger: false, mouse: true)) _marks.Eraser = null;
                var cut = _cut;
                _cut = [];
                if (cut.Count == 0) break;
                _shownInk = _note.Ink;
                if (keep) _note.EditInk(_note.Ink.Replace(cut));
                Refresh();
                break;
            case Gesture.Lasso:
                _marks.Loop = [];
                if (keep) SelectInside(_loop);
                break;
            case Gesture.Move or Gesture.Resize: LetGo(keep); break;
        }
    }

    /// <summary>Drops whatever is being done, as if the page had not been touched.</summary>
    public void Cancel()
    {
        var mouse = _by is MouseDevice;
        End(false);
        if (_fingers.Count == 0) _gesture = Gesture.None;
        if (mouse) _page.ReleaseMouseCapture(); // only then: WPF would let go of every finger as well
    }

    private InkPoint Sample(Point p, double pressure) =>
        InkPoint.At(Math.Clamp(p.X, 0, Math.Max(_page.ActualWidth, 1)), Math.Max(p.Y, 0), Tools.Pressure && _ink1.Kind != InkKind.Highlighter && pressure > 0 ? pressure : InkPoint.NoPressure);

    private Point Straight(Point p)
    {
        if (_along is not null) return _along(p);
        var v = p - new Point(_ink.LivePoints[0].X, _ink.LivePoints[0].Y);
        var angle = Math.Atan2(v.Y, v.X) * 180 / Math.PI;
        var stop = Math.Round(angle / 15) * 15;
        // Level and upright lines come out exact by themselves; Shift does it for every 15 degrees.
        if (Keyboard.Modifiers != ModifierKeys.Shift && (stop % 90 != 0 || Math.Abs(angle - stop) > 2)) return p;
        return p - v + new Vector(Math.Cos(stop * Math.PI / 180), Math.Sin(stop * Math.PI / 180)) * v.Length;
    }

    /// <summary>What a drawing tool draws with now. A straight line uses the pen.</summary>
    public (InkKind Kind, uint Color, double Size) Brush(InkTool tool) => tool switch
    {
        InkTool.Pencil => (InkKind.Pencil, Tools.PencilColor, Tools.PencilSize),
        InkTool.Highlighter => (InkKind.Highlighter, Tools.HighlighterColor, Tools.HighlighterSize),
        _ => (InkKind.Pen, Tools.PenColor, Tools.PenSize),
    };

    private void Erase(Point from, Point to)
    {
        var half = Tools.EraserSize / 2;
        var area = new InkRect(Math.Min(from.X, to.X) - half, Math.Min(from.Y, to.Y) - half, Math.Max(from.X, to.X) + half, Math.Max(from.Y, to.Y) + half);
        var shape = new System.Windows.Ink.EllipseStylusShape(Tools.EraserSize, Tools.EraserSize);
        var changed = false;
        foreach (var s in _shownInk.Strokes)
        {
            if (ShiftOf(s) is not { } v || !s.Bounds.Offset(v.X, v.Y).Meets(area)) continue;
            var stroke = InkShapes.ToStroke(s);
            Point[] path = [from - v, to - v];
            if (!stroke.HitTest(path, shape)) continue;
            IReadOnlyList<InkStroke> left = Tools.EraseStrokes ? [] : [.. stroke.GetEraseResult(path, shape).Select(InkShapes.ToPoints).Where(p => p.Length > 0).Select(p => s.Changed(points: p))];
            // A piece of a stroke that was already cut in this gesture still belongs to the stroke in the note.
            if (_cut.FirstOrDefault(c => c.Value.Contains(s)) is { Value: { } pieces } origin) _cut[origin.Key] = [.. pieces.SelectMany(p => p == s ? left : [p])];
            else _cut[s.Id] = left;
            changed = true;
        }
        if (!changed) return;
        _shownInk = _note.Ink.Replace(_cut);
        _redraw = true;
        Draw();
    }

    /// <summary>
    /// Holding the pen at the top or bottom edge scrolls slowly, so a line can be longer than the window. Only after a moment there:
    /// ordinary writing often touches the last line.
    /// </summary>
    private void OnEdge(object? sender, EventArgs e)
    {
        const double edge = 10;
        const int wait = 350;
        var by = _viewLast.Y < edge ? -6 : _viewLast.Y > ViewportHeight - edge ? 6 : 0;
        if (by == 0 || _gesture is Gesture.Pan or Gesture.Ruler) { _atEdge = 0; return; }
        if (_atEdge == 0) _atEdge = Environment.TickCount64;
        if (Environment.TickCount64 - _atEdge < wait) return;
        if (by > 0 && VerticalOffset + by > ScrollableHeight) { _page.MinHeight += ViewportHeight / 2 / Zoom; UpdateLayout(); }
        var before = VerticalOffset;
        ScrollTo(HorizontalOffset, before + by);
        UpdateLayout();
        if (VerticalOffset == before) return;
        var view = new Point(_viewLast.X, Math.Clamp(_viewLast.Y, 0, ViewportHeight));
        Continue([(TranslatePoint(view, _page), InkPoint.NoPressure)], _viewLast);
    }

    // ---- Keyboard ----

    /// <summary>With the keyboard on the page itself, typing goes to the text.</summary>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || e.OriginalSource != this || Mode != InputMode.Both || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
        e.Handled = true;
        if (GoOnBelow(e.Text) == Below.Typed) return;
        if (!((UIElement)_body).IsKeyboardFocusWithin) _body.FocusAt(null);
        if (_body.Editor is { } box && Keyboard.FocusedElement == box) TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, e.Text));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || !InText(e)) return;
        switch (e.Key)
        {
            case Key.Enter when Keyboard.Modifiers == ModifierKeys.None: e.Handled = GoOnBelow("") != Below.No; break;
            case Key.ImeProcessed when e.ImeProcessedKey is >= Key.D0 and <= Key.Z: GoOnBelow(""); break; // before an input method starts to compose
            case Key.PageUp or Key.PageDown when _body is NoteEditor editor:
                // The text view shows its whole height, so to it a page would be the whole note.
                e.Handled = true;
                TurnPage(editor, e.Key == Key.PageDown ? 1 : -1);
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.Back or Key.Delete: _goOnBelow = false; break;
        }
    }

    private void TurnPage(NoteEditor editor, int by)
    {
        _goOnBelow = false;
        var step = by * Math.Max(20, ViewportHeight / Zoom - 20);
        ScrollTo(HorizontalOffset, VerticalOffset + step * Zoom);
        if (editor.IsReadOnly) return;
        var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
        if (editor.GetPositionFromPoint(new Point(caret.X, caret.Y + caret.Height / 2 + step), true) is not { } to) return;
        if (Keyboard.Modifiers == ModifierKeys.Shift) editor.Selection.Select(editor.CaretPosition.CompareTo(editor.Selection.End) == 0 ? editor.Selection.Start : editor.Selection.End, to);
        else editor.CaretPosition = to;
    }
}
