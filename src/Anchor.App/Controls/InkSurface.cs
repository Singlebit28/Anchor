using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.App.Controls;

/// <summary>
/// The page of a note with handwriting: paper, the note's own text view, and ink on top, in one coordinate system and one scrolling view.
/// A note without handwriting never has one. Places are in the note's units: independent of the screen, from the top left of the text view.
/// This part keeps ink and text together; InkSurface.Input.cs draws and InkSurface.Selection.cs changes what is drawn.
/// </summary>
public sealed partial class InkSurface : ScrollViewer
{
    private readonly NoteViewModel _note;
    private readonly SettingsService _settings;
    private readonly Grid _page = new() { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly PaperLayer _paper = new();
    private readonly InkLayer _ink = new();
    private readonly InkMarks _marks;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly Dictionary<InkAnchor, Vector?> _shift = [];
    private INoteBody _body;
    private bool _dirty = true, _settling, _redraw;
    private Rect _range = Rect.Empty;
    private InkDocument _shownInk;
    private bool _goOnBelow;

    public InkSurface(NoteViewModel note, SettingsService settings, INoteBody body)
    {
        (_note, _settings, _shownInk) = (note, settings, note.Ink);
        SetResourceReference(StyleProperty, typeof(ScrollViewer)); // implicit styles do not reach subclasses
        VerticalScrollBarVisibility = HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = true;
        FocusVisualStyle = null;
        AutomationProperties.SetName(this, "Handwriting");
        _marks = new InkMarks();
        _page.LayoutTransform = _scale;
        Content = _page;
        _body = body;
        Listen();
        note.PropertyChanged += OnNoteChanged;
        settings.InkChanged += OnToolsChanged;
        LayoutUpdated += OnLayoutUpdated;
        ScrollChanged += OnScrolled;
        _page.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Refresh()));
        Host(body);
    }

    /// <summary>Puts the note's text view on the page. It shows its whole height and this view does the scrolling.</summary>
    public void Host(INoteBody body)
    {
        ((FrameworkElement)_body).SizeChanged -= OnBodySized;
        _body = body;
        var view = (FrameworkElement)body;
        if (body is NoteEditor editor) editor.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        else view.VerticalAlignment = VerticalAlignment.Top; // so that "Add task" follows the last task
        view.HorizontalAlignment = HorizontalAlignment.Left;
        view.SizeChanged += OnBodySized;
        _page.Children.Clear();
        foreach (var layer in new UIElement?[] { _paper, view, _ink, _marks, _ruler, _bar }) if (layer is not null) _page.Children.Add(layer);
        UpdateMode();
        Refresh();
    }

    /// <summary>Takes the text view back off the page, as it was.</summary>
    public INoteBody Release()
    {
        Cancel();
        var view = (FrameworkElement)_body;
        view.SizeChanged -= OnBodySized;
        _page.Children.Clear();
        _body.SetSpaces(new Dictionary<Guid, double>());
        _body.IsReadOnly = false;
        view.Width = double.NaN;
        view.HorizontalAlignment = HorizontalAlignment.Stretch;
        view.VerticalAlignment = VerticalAlignment.Stretch;
        if (_body is NoteEditor editor) editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        return _body;
    }

    public void Detach()
    {
        Cancel();
        _note.PropertyChanged -= OnNoteChanged;
        _settings.InkChanged -= OnToolsChanged;
        LayoutUpdated -= OnLayoutUpdated;
    }

    /// <summary>Handwriting that could not be read must not be drawn on: the next save would have to choose between the old and the new.</summary>
    private InputMode Mode => _note.Ink.IsLoaded ? _note.Input : InputMode.Note;
    private InkSettings Tools => _settings.Ink;

    /// <summary>The tool that a pen, finger or drawing mouse uses in this note.</summary>
    public InkTool Tool => Tools.Tool == InkTool.Text && Mode != InputMode.Both ? InkTool.Pen : Tools.Tool;

    private void OnBodySized(object sender, SizeChangedEventArgs e) => Refresh();

    private void OnToolsChanged() { if (Tool != InkTool.Lasso) Select([]); UpdateMode(); }

    private void OnNoteChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NoteViewModel.Notice)) return;
        if (!ReferenceEquals(_note.Ink, _shownInk))
        {
            if (_gesture is not Gesture.Draw and not Gesture.Line) Cancel(); // undo, or typing that moved the ink's hold on the text
            _shownInk = _note.Ink;
            if (_selected.Count > 0) { var left = _shownInk.Strokes.Select(s => s.Id).ToHashSet(); Select(_selected.Where(left.Contains)); }
        }
        UpdateMode();
        Refresh();
    }

    // ---- Keeping ink and text together ----

    /// <summary>Text or ink changed. Everything is worked out again before the next frame, once.</summary>
    private void Refresh() { _dirty = _redraw = true; InvalidateArrange(); }

    private void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != this) return; // the text view inside reports its own
        if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) Refresh();
        else if (e.VerticalChange != 0 || e.HorizontalChange != 0) Draw();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!_dirty || _settling || ViewportWidth <= 0) return;
        _settling = true;
        try
        {
            // Text keeps the width of the note at any zoom, so its lines do not break differently.
            var view = (FrameworkElement)_body;
            if (double.IsNaN(view.Width) || Math.Abs(view.Width - ViewportWidth) > 0.01) { view.Width = ViewportWidth; return; } // this runs again after the layout that follows
            if (_body.SetSpaces(_note.Ink.Spaces(_body.Lines, _body.BlankHeight))) return; // while ink is dragged or erased, the text waits for the end of it
            _dirty = false;
            Follow(_shownInk);
            Grow();
            Draw();
        }
        finally { _settling = false; }
    }

    /// <summary>Works out how far each stroke's place in the text has moved since it was drawn.</summary>
    private void Follow(InkDocument ink)
    {
        var anchors = ink.Strokes.Select(s => s.Anchor).Distinct().ToList();
        var places = _body.Places(anchors);
        var before = _shift.ToDictionary();
        _shift.Clear();
        for (var i = 0; i < anchors.Count; i++)
        {
            var a = anchors[i];
            _shift[a] = places[i] is { } p ? new Vector(a.X is { } x ? p.X - x : 0, p.Y - a.Y)
                : IsHidden(a.Block) ? null // and so is what is written on it
                : before.GetValueOrDefault(a) ?? new Vector(); // the line was just deleted, is a blank one that a checklist does not show, or is unknown: ink never disappears for that
        }
    }

    /// <summary>Whether a line is a finished task that the user chose not to see.</summary>
    private bool IsHidden(Guid line) => _note.IsChecklist && _note.Note.Document.Tasks.Any(t => t.Id == line) && _note.Tasks.All(t => t.Id != line);

    /// <summary>How far a stroke is shown from where it was drawn, because its text moved. Null while it is hidden.</summary>
    internal Vector? ShiftOf(InkStroke s)
    {
        if (!_shift.TryGetValue(s.Anchor, out var v)) { Follow(_shownInk); v = _shift.GetValueOrDefault(s.Anchor); }
        return v;
    }

    /// <summary>Where a stroke is on the page now. Null while it is hidden.</summary>
    private InkRect? PlaceOf(InkStroke s) => ShiftOf(s) is { } v ? s.Bounds.Offset(v.X, v.Y) : null;

    /// <summary>The page always reaches past its content, so there is room to go on writing, and ink beside or below the text is never cut off.</summary>
    private void Grow()
    {
        var (right, bottom) = (0.0, ((FrameworkElement)_body).DesiredSize.Height);
        foreach (var s in _shownInk.Strokes) if (PlaceOf(s) is { } r) (right, bottom) = (Math.Max(right, r.Right + 8), Math.Max(bottom, r.Bottom));
        var (w, h) = (ViewportWidth / Zoom, ViewportHeight / Zoom);
        _page.MinWidth = Math.Max(Math.Max(ViewportWidth, w), right);
        _page.MinHeight = Math.Max(h, bottom + (Mode == InputMode.Note ? 12 : 0.4 * h));
    }

    /// <summary>Scrolls, but never past the end: WPF would remember that place, and jump there as soon as a new stroke makes the page longer.</summary>
    internal void ScrollTo(double x, double y)
    {
        ScrollToHorizontalOffset(Math.Clamp(x, 0, ScrollableWidth));
        ScrollToVerticalOffset(Math.Clamp(y, 0, ScrollableHeight));
    }

    private Rect Visible => new(HorizontalOffset / Zoom, VerticalOffset / Zoom, Math.Max(0, ViewportWidth / Zoom), Math.Max(0, ViewportHeight / Zoom));

    /// <summary>Draws what is near the visible part. While scrolling inside what is already drawn, nothing is done.</summary>
    private void Draw()
    {
        var view = Visible;
        if (!_redraw && _range.Contains(view)) return;
        _redraw = false;
        _range = Rect.Inflate(view, view.Width / 2, view.Height / 2);
        var near = new InkRect(_range.Left, _range.Top, _range.Right, _range.Bottom);
        _ink.Show(Near(near), _drag is { } m ? id => _selected.Contains(id) ? m : null : null);
        _paper.Show(_note.Note.Paper, Rect.Intersect(_range, new Rect(0, 0, 1e7, 1e7)), Zoom);
        ShowSelection();
    }

    private IEnumerable<(InkStroke, Vector)> Near(InkRect range)
    {
        foreach (var s in _shownInk.Strokes)
            if (ShiftOf(s) is { } v && (s.Bounds.Offset(v.X, v.Y).Meets(range) || _drag is not null && _selected.Contains(s.Id))) yield return (s, v);
    }

    // ---- For pictures of the whole note ----

    internal Size PageSize => new(_page.ActualWidth, _page.ActualHeight);

    /// <summary>Finishes the layout at once. Each round can move text, which needs another.</summary>
    internal void Settle() { for (var i = 0; i < 10 && _dirty; i++) { InvalidateArrange(); UpdateLayout(); if (_dirty) OnLayoutUpdated(null, EventArgs.Empty); } UpdateLayout(); }

    internal void RenderTo(System.Windows.Media.Imaging.RenderTargetBitmap picture, double down, Rect area, double scale)
    {
        _ink.Show(Near(new InkRect(area.Left, area.Top, area.Right, area.Bottom)));
        _paper.Show(_note.Note.Paper, area, scale);
        _page.RenderTransform = new TranslateTransform(0, down);
        UpdateLayout();
        picture.Render(_page);
    }

    /// <summary>The lowest place at or above a height where nothing is written.</summary>
    internal double FreeAbove(double y)
    {
        var things = _shownInk.Strokes.Select(PlaceOf).OfType<InkRect>().Select(r => (r.Top, r.Bottom)).Concat(_body.Rows(0, y).Select(r => (r.Top, r.Bottom))).ToList();
        for (var moved = true; moved;)
        {
            moved = false;
            foreach (var (top, bottom) in things) if (top < y && y < bottom) (y, moved) = (top, true);
        }
        return y;
    }

    // ---- Adding ink to the note ----

    /// <summary>
    /// Adds strokes that lie on the page as given, all as one step of undo. Here it is decided whether they mark text or stand on their own.
    /// </summary>
    /// <param name="make">Gets the note's ink and says what stays of it, and what is put where.</param>
    private IReadOnlyList<InkStroke> Commit(Func<InkDocument, (InkDocument Kept, IReadOnlyList<InkStroke> Placed)> make)
    {
        _note.Flush();
        var (rest, placed) = make(_note.Ink);
        if (placed.Count == 0) { _note.EditInk(rest); return []; }
        // Laid out without the new ink first: moved ink must not hold on to the space it leaves.
        _body.SetSpaces(rest.Spaces(_body.Lines, _body.BlankHeight));
        UpdateLayout();
        var bounds = placed.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
        var place = InkPlacement.Of(bounds, _body.Rows(bounds.Top, bounds.Bottom));
        InkStroke? Touching(bool drawing) => rest.Strokes.FindLast(s => s.Anchor.IsDrawing == drawing && PlaceOf(s) is { } r && r.Inflate(4).Meets(bounds));
        InkAnchor anchor;
        var room = place.Room;
        if (place.Row is not { } row) (anchor, _goOnBelow) = (new InkAnchor(place.Under, InkAnchor.Under, null, 0), _goOnBelow || place.IsLast);
        else if (!place.Sideways && Touching(drawing: true) is { } part) (anchor, room) = (part.Anchor, part.Room); // beside the text and touching a drawing: a part of the drawing
        else anchor = Touching(drawing: false)?.Anchor // strokes that touch, such as the parts of an arrow, stay with the same character
            ?? new InkAnchor(row.Block, _body.CharacterAt(row, place.Sideways ? bounds.CenterX : row.Left), place.Sideways ? 0 : null, 0);
        anchor = At(anchor);
        var final = placed.ToDictionary(s => s.Id, s => s.Changed(anchor: anchor, room: room));
        // Moved strokes go back to their depth among the others; new ones go on top.
        _note.EditInk(_note.Ink.Strokes.Any(s => final.ContainsKey(s.Id)) ? _note.Ink.With([.. _note.Ink.Strokes.Select(s => final.GetValueOrDefault(s.Id, s))]) : rest.Add(final.Values));
        return [.. final.Values];

        InkAnchor At(InkAnchor a) => _body.Places([a])[0] is { } p ? a with { X = a.X is null ? null : p.X, Y = p.Y } : a with { Block = Guid.Empty, Offset = InkAnchor.Under, X = null, Y = 0 };
    }

    // ---- Going on with typing below a drawing ----

    /// <summary>
    /// If the last thing that happened was a drawing below all text, typing goes on below it. Placing the caret by hand cancels that.
    /// </summary>
    private Below GoOnBelow(string text)
    {
        if (!_goOnBelow) return Below.No;
        _goOnBelow = false;
        if (Mode != InputMode.Both || !Tools.ContinueBelow) return Below.No;
        _note.Flush();
        // The drawing may be erased or undone by now, or have text below it.
        var blocks = _note.Note.Document.Blocks;
        var last = blocks.Length - 1;
        while (last >= 0 && blocks[last].IsBlank) last--;
        var under = blocks.Skip(Math.Max(last, 0)).Select(b => b.Id).ToHashSet();
        if (last < 0) under.Add(Guid.Empty);
        if (!_note.Ink.Strokes.Any(s => s.Anchor.IsDrawing && under.Contains(s.Anchor.Block))) return Below.No;
        ((UIElement)_body).Focus();
        return _body.ContinueAtEnd(text) ? Below.Typed : Below.CaretMoved;
    }

    private enum Below { No, CaretMoved, Typed }

    // ---- Zoom ----

    public const double MinZoom = 0.5, MaxZoom = 4;
    public double Zoom => _scale.ScaleX;
    public event Action? ZoomChanged;

    /// <summary>Makes text, ink and paper larger together around a place in the view. Nothing in the note changes.</summary>
    public void SetZoom(double zoom, Point? around = null)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(zoom - 1) < 0.04) zoom = 1;
        if (zoom == Zoom) return;
        var at = around ?? new Point(ViewportWidth / 2, ViewportHeight / 2);
        var (x, y) = ((HorizontalOffset + at.X) / Zoom, (VerticalOffset + at.Y) / Zoom);
        _scale.ScaleX = _scale.ScaleY = zoom;
        Refresh();
        UpdateLayout();
        ScrollTo(x * zoom - at.X, y * zoom - at.Y);
        ZoomChanged?.Invoke();
    }
}

/// <summary>What is on screen only while working: the lasso, the frame around selected ink, and the eraser's outline.</summary>
internal sealed class InkMarks : FrameworkElement
{
    public const double Handle = 10;

    private IReadOnlyList<Point> _loop = [];
    private Rect _frame = Rect.Empty;
    private (Point At, double Size)? _eraser;

    public InkMarks() => IsHitTestVisible = false;

    public IReadOnlyList<Point> Loop { set { _loop = value; InvalidateVisual(); } }
    public Rect Frame { get => _frame; set { if (_frame != value) { _frame = value; InvalidateVisual(); } } }
    public (Point At, double Size)? Eraser { set { if (_eraser != value) { _eraser = value; InvalidateVisual(); } } }

    protected override void OnRender(DrawingContext dc)
    {
        var accent = (Brush)FindResource("Accent");
        if (_loop.Count > 1)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(_loop[0], false, false); c.PolyLineTo([.. _loop.Skip(1)], true, true); }
            dc.DrawGeometry(null, new Pen(accent, 1.5) { DashStyle = new DashStyle([3, 2], 0) }, g);
        }
        if (!_frame.IsEmpty)
        {
            dc.DrawRectangle(null, new Pen(accent, 1) { DashStyle = new DashStyle([3, 2], 0) }, _frame);
            foreach (var p in new[] { _frame.TopLeft, _frame.TopRight, _frame.BottomLeft, _frame.BottomRight })
                dc.DrawRectangle((Brush)FindResource("Surface"), new Pen(accent, 1.5), new Rect(p.X - Handle / 2, p.Y - Handle / 2, Handle, Handle));
        }
        if (_eraser is { } e) dc.DrawEllipse(null, new Pen((Brush)FindResource("TextSecondary"), 1), e.At, e.Size / 2, e.Size / 2);
    }
}
