using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using Anchor.Core.Services;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.App.Controls;

/// <summary>Selected ink: moving, resizing, copying, pasting and deleting it; and the ruler.</summary>
public sealed partial class InkSurface
{
    private const string ClipboardFormat = "Anchor.Ink.1";

    private HashSet<Guid> _selected = [];
    private Matrix? _drag;
    private Point _grabbed;
    private Rect _frame; // around the selection when the drag began
    private Point _pivot;
    private StackPanel? _bar;
    private InkRuler? _ruler;

    public bool HasSelection => _selected.Count > 0;
    public bool HasInk => _note.Ink.Count > 0;

    private IReadOnlyList<InkStroke> Selected => _selected.Count == 0 ? [] : [.. _note.Ink.Strokes.Where(s => _selected.Contains(s.Id))];

    // ---- Selecting ----

    private void Select(IEnumerable<Guid> ids)
    {
        var next = ids.ToHashSet();
        if (next.Count == 0 && _selected.Count == 0) return;
        _selected = next;
        ShowSelection();
    }

    public void SelectAllInk() => Select(_note.Ink.Strokes.Where(s => ShiftOf(s) is not null).Select(s => s.Id));

    /// <summary>What lies mostly inside the loop. A tap selects the stroke it is on.</summary>
    private void SelectInside(IReadOnlyList<Point> loop)
    {
        if (loop.Count < 3)
        {
            var at = loop[0];
            var tapped = _note.Ink.Strokes.FindLast(s => ShiftOf(s) is { } v && s.Bounds.Offset(v.X, v.Y).Inflate(6).Meets(new(at.X, at.Y, at.X, at.Y)) && InkShapes.ToStroke(s).HitTest(at - v, 12));
            Select(tapped is null ? [] : [tapped.Id]);
            return;
        }
        var area = new InkRect(loop.Min(p => p.X), loop.Min(p => p.Y), loop.Max(p => p.X), loop.Max(p => p.Y));
        Select(_note.Ink.Strokes.Where(s => ShiftOf(s) is { } v && s.Bounds.Offset(v.X, v.Y).Meets(area) && InkShapes.ToStroke(s).HitTest(loop.Select(p => p - v), 70)).Select(s => s.Id));
    }

    private Rect Around()
    {
        var all = Rect.Empty;
        foreach (var s in Selected) if (PlaceOf(s) is { } r) all.Union(InkShapes.ToRect(r));
        return all;
    }

    private void ShowSelection()
    {
        var frame = _selected.Count == 0 ? Rect.Empty : _drag is { } m ? Rect.Transform(_frame, m) : Rect.Inflate(Around(), 4, 4);
        _marks.Frame = frame;
        if (frame.IsEmpty || _drag is not null) { if (_bar is not null) _bar.Visibility = Visibility.Collapsed; return; }
        if (_bar is null)
        {
            _bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            _bar.SetResourceReference(Panel.BackgroundProperty, "Surface");
            void Add(string icon, string name, Action action)
            {
                var b = new Button { Content = icon, ToolTip = name, Style = (Style)FindResource("IconButton"), Width = 32, Height = 32, Focusable = false, Cursor = Cursors.Arrow, ForceCursor = true };
                AutomationProperties.SetName(b, name);
                b.Click += (_, _) => action();
                _bar.Children.Add(b);
            }
            Add("\uE8C8", "Copy handwriting (Ctrl+C)", () => CopyInk());
            Add("\uE948", "Duplicate handwriting (Ctrl+D)", DuplicateInk);
            Add("\uE74D", "Delete handwriting (Del)", DeleteInk);
            _page.Children.Add(_bar);
        }
        _bar.Visibility = Visibility.Visible;
        // Above the selection, or below it if there is no room, and always in view.
        var view = Visible;
        var (w, h) = (96.0, 32.0);
        var y = frame.Top - h - 8 >= view.Top ? frame.Top - h - 8 : Math.Min(frame.Bottom + 8, Math.Max(view.Top, view.Bottom - h - 4));
        _bar.Margin = new Thickness(Math.Clamp(frame.Left, view.Left, Math.Max(view.Left, view.Right - w - 4)), Math.Max(0, y), 0, 0);
    }

    // ---- Moving and resizing ----

    /// <summary>Whether a press takes hold of the selection: a corner resizes it, inside moves it.</summary>
    private bool Grab(Point p)
    {
        _frame = _marks.Frame;
        if (_frame.IsEmpty) return false;
        var reach = (_byFinger ? 18 : 10) / Zoom;
        Point[] corners = [_frame.TopLeft, _frame.TopRight, _frame.BottomRight, _frame.BottomLeft];
        var corner = Array.FindIndex(corners, c => (c - p).Length <= reach);
        if (corner < 0 && !_frame.Contains(p)) return false;
        (_gesture, _grabbed, _pivot) = (corner < 0 ? Gesture.Move : Gesture.Resize, p, corner < 0 ? p : corners[(corner + 2) % 4]);
        _edge.Start();
        return true;
    }

    private void Drag(Point p)
    {
        var m = Matrix.Identity;
        if (_gesture == Gesture.Move)
        {
            var by = p - _grabbed;
            // Not off the left or the top, where it could not be reached any more.
            m.Translate(Math.Max(by.X, 8 - _frame.Right), Math.Max(by.Y, 8 - _frame.Bottom));
        }
        else
        {
            var (now, then) = (p - _pivot, _grabbed - _pivot);
            var size = Math.Clamp(now * then / then.LengthSquared, Math.Min(1, 16 / Math.Max(_frame.Width, _frame.Height)), 20);
            m.ScaleAt(size, size, _pivot.X, _pivot.Y);
        }
        _drag = m;
        _redraw = true;
        Draw();
    }

    private void LetGo(bool keep)
    {
        var drag = _drag;
        _drag = null;
        if (keep && drag is { } m && !m.IsIdentity)
        {
            var moved = Selected.Where(s => ShiftOf(s) is not null).Select(s => Changed(s, m)).ToList();
            var ids = moved.Select(s => s.Id).ToHashSet();
            Select(Commit(ink => (ink.With(ink.Strokes.RemoveAll(s => ids.Contains(s.Id))), moved)).Select(s => s.Id));
        }
        Refresh();
    }

    /// <summary>A stroke as it lies on the page, after a move or a change of size. It keeps its ID, so that it can go back to its place among the others.</summary>
    private InkStroke Changed(InkStroke s, Matrix m)
    {
        var shift = ShiftOf(s) ?? new Vector();
        var points = s.Points.Select(p => { var q = m.Transform(new Point(p.X, p.Y) + shift); return InkPoint.At(Math.Max(0, q.X), Math.Max(0, q.Y), p.Pressure); });
        return new InkStroke(s.Id, s.Kind, s.Color, Math.Clamp(s.Size * m.M11, InkStroke.MinSize, InkStroke.MaxSize), [.. points]);
    }

    private void Nudge(double x, double y)
    {
        _frame = _marks.Frame;
        _gesture = Gesture.Move;
        _grabbed = new Point();
        Drag(new Point(x, y));
        _gesture = Gesture.None;
        LetGo(true);
    }

    // ---- Commands ----

    public void DeleteInk()
    {
        var ids = _selected;
        Select([]);
        if (ids.Count > 0) _note.EditInk(_note.Ink.With(_note.Ink.Strokes.RemoveAll(s => ids.Contains(s.Id))));
    }

    /// <summary>Removes all handwriting of the note as one step that can be undone. The caller has asked.</summary>
    public void ClearInk() { Cancel(); Select([]); _note.Flush(); _note.EditInk(_note.Ink.With([])); }

    public void DuplicateInk() => Put([.. Selected.Select(s => Changed(s, Matrix.Identity))], 16);

    /// <summary>Copies the selection twice: as strokes for Anchor, and as a picture for everything else.</summary>
    public bool CopyInk()
    {
        var strokes = Selected.Select(s => Changed(s, Matrix.Identity)).ToList();
        if (strokes.Count == 0) return false;
        var data = new DataObject();
        data.SetData(ClipboardFormat, new MemoryStream(InkCodec.Pack(strokes)));
        var picture = InkExport.Picture(strokes, 2);
        data.SetImage(picture);
        data.SetData("PNG", new MemoryStream(InkExport.Png(picture)));
        try { Clipboard.SetDataObject(data, true); return true; }
        catch (ExternalException) { ClipboardBusy(); return false; }
    }

    public static bool CanPasteInk { get { try { return Clipboard.ContainsData(ClipboardFormat); } catch (ExternalException) { return false; } } }

    public bool PasteInk()
    {
        try
        {
            if (Clipboard.GetData(ClipboardFormat) is not MemoryStream stream) return false;
            if (InkCodec.Unpack(stream.ToArray()) is not { Count: > 0 } strokes) { _note.Notice = new Notice("The handwriting on the clipboard is damaged and was not pasted.", IsError: true); return true; }
            Put(strokes, 0);
            return true;
        }
        catch (ExternalException) { ClipboardBusy(); return true; }
    }

    private void ClipboardBusy() => _note.Notice = new Notice("Another program is using the clipboard. Try again.", IsError: true);

    /// <summary>Adds copies where they came from if that is in view, or else in the middle of the view, and selects them.</summary>
    private void Put(IReadOnlyList<InkStroke> strokes, double aside)
    {
        if (strokes.Count == 0) return;
        Cancel();
        UpdateLayout();
        var from = strokes.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
        var view = Visible;
        var by = view.Contains(new Point(from.CenterX, from.CenterY)) ? new Vector(aside, aside)
            : new Vector(Math.Max(8, view.Left + (view.Width - (from.Right - from.Left)) / 2) - from.Left, Math.Max(8, view.Top + (view.Height - from.Height) / 2) - from.Top);
        var placed = strokes.Select(s => new InkStroke(Guid.NewGuid(), s.Kind, s.Color, s.Size, [.. s.Points.Select(p => InkPoint.At(Math.Max(0, p.X + by.X), Math.Max(0, p.Y + by.Y), p.Pressure))])).ToList();
        var added = Commit(ink => (ink, placed));
        _settings.UpdateTools(t => t with { Tool = InkTool.Lasso }); // so that they can be moved at once
        Select(added.Select(s => s.Id));
        Refresh();
    }

    private void OpenInkMenu()
    {
        var some = HasSelection;
        var menu = Menus.Of(
            Menus.Item("Cu_t", () => { if (CopyInk()) DeleteInk(); }, "Ctrl+X", enabled: some), Menus.Item("_Copy", () => CopyInk(), "Ctrl+C", enabled: some),
            Menus.Item("_Paste", () => PasteInk(), "Ctrl+V", enabled: CanPasteInk), Menus.Item("_Duplicate", DuplicateInk, "Ctrl+D", enabled: some),
            Menus.Item("De_lete", DeleteInk, "Del", enabled: some),
            new Separator(),
            Menus.Item("Select _all handwriting", () => { _settings.UpdateTools(t => t with { Tool = InkTool.Lasso }); SelectAllInk(); }, "Ctrl+A", enabled: HasInk));
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    /// <summary>Shortcuts that mean the ink and not the text. The note window asks here first.</summary>
    public bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (Mode == InputMode.Note) return false;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            if (_gesture != Gesture.None) { Cancel(); return true; }
            if (HasSelection) { Select([]); return true; }
            return false;
        }
        if (_ruler is { IsKeyboardFocused: true }) return false;
        var onPage = !((UIElement)_body).IsKeyboardFocusWithin || Mode == InputMode.Notepad;
        Action? action = (key, modifiers) switch
        {
            (Key.V, ModifierKeys.Control) when CanPasteInk && Keyboard.FocusedElement is not TextBox => () => PasteInk(),
            (Key.A, ModifierKeys.Control) when onPage && HasInk && Keyboard.FocusedElement is not TextBox => () => { _settings.UpdateTools(t => t with { Tool = InkTool.Lasso }); SelectAllInk(); },
            _ when !HasSelection || Keyboard.FocusedElement is TextBox => null,
            (Key.C, ModifierKeys.Control) => () => CopyInk(),
            (Key.X, ModifierKeys.Control) => () => { if (CopyInk()) DeleteInk(); },
            (Key.D, ModifierKeys.Control) => DuplicateInk,
            (Key.Delete or Key.Back, ModifierKeys.None) => DeleteInk,
            (Key.Left, ModifierKeys.None or ModifierKeys.Shift) => () => Nudge(modifiers == ModifierKeys.Shift ? -10 : -1, 0),
            (Key.Right, ModifierKeys.None or ModifierKeys.Shift) => () => Nudge(modifiers == ModifierKeys.Shift ? 10 : 1, 0),
            (Key.Up, ModifierKeys.None or ModifierKeys.Shift) => () => Nudge(0, modifiers == ModifierKeys.Shift ? -10 : -1),
            (Key.Down, ModifierKeys.None or ModifierKeys.Shift) => () => Nudge(0, modifiers == ModifierKeys.Shift ? 10 : 1),
            _ => null,
        };
        action?.Invoke();
        return action is not null;
    }

    // ---- Ruler ----

    public bool RulerShown => _ruler is not null;
    public event Action? RulerChanged;

    public void ShowRuler(bool show)
    {
        if (show == RulerShown) return;
        if (_ruler is { } old) { if (old.IsKeyboardFocused) Focus(); _page.Children.Remove(old); _ruler = null; }
        else
        {
            _ruler = new InkRuler();
            _ruler.Dismissed += () => ShowRuler(false);
            var view = Visible;
            _ruler.MoveTo(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
            _page.Children.Add(_ruler);
        }
        RulerChanged?.Invoke();
    }
}
