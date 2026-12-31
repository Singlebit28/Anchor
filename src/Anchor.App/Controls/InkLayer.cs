using System.Collections.Immutable;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using Anchor.Core.Models;

namespace Anchor.App.Controls;

/// <summary>Between Anchor's strokes, which are plain data, and WPF's, which know how to draw, hit and cut a line.</summary>
internal static class InkShapes
{
    public static Stroke ToStroke(IEnumerable<InkPoint> points, double size) => new(
        new StylusPointCollection(points.Select(p => new StylusPoint(p.X, p.Y, p.Pressure))),
        new DrawingAttributes { Width = size, Height = size, StylusTip = StylusTip.Ellipse, FitToCurve = true });

    public static Stroke ToStroke(InkStroke s) => ToStroke(s.Points, s.Size);

    public static ImmutableArray<InkPoint> ToPoints(Stroke stroke) => [.. stroke.StylusPoints.Select(p => InkPoint.At(p.X, p.Y, p.PressureFactor))];

    public static Geometry Outline(Stroke stroke) { var g = stroke.GetGeometry(); g.Freeze(); return g; }

    public static Color ToColor(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    public static uint FromColor(Color c) => 0xFF000000 | (uint)(c.R << 16 | c.G << 8 | c.B);

    public static Brush ToBrush(uint c) { var b = new SolidColorBrush(ToColor(c)); b.Freeze(); return b; }

    public static Rect ToRect(InkRect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}

/// <summary>
/// Draws the strokes near the visible part of the note, one visual each, so that a change redraws only what it touches.
/// Highlighter lies under the pen, and all of one colour shares one opacity, so going over a word twice does not make it darker.
/// </summary>
internal sealed class InkLayer : FrameworkElement
{
    public const double MarkerOpacity = 0.4, PencilOpacity = 0.65;

    private readonly VisualCollection _children;
    private readonly Dictionary<uint, ContainerVisual> _markers = [];
    private readonly ContainerVisual _markerRoot = new(), _lines = new();
    private readonly Dictionary<Guid, DrawingVisual> _drawn = [];
    private readonly Dictionary<uint, Brush> _brushes = [];
    private readonly SolidColorBrush _automatic = new(); // not frozen: a new theme changes it, and with it every stroke in that colour

    private static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(Brush), typeof(InkLayer), new PropertyMetadata(null, (d, e) => { if (e.NewValue is SolidColorBrush b) ((InkLayer)d)._automatic.Color = b.Color; }));
    private LiveStroke? _live;

    public InkLayer()
    {
        _children = new VisualCollection(this) { _markerRoot, _lines };
        IsHitTestVisible = false;
        _brushes[InkSettings.Automatic] = _automatic;
        SetResourceReference(TextProperty, "TextPrimary");
    }

    protected override int VisualChildrenCount => _children.Count;
    protected override Visual GetVisualChild(int index) => _children[index];

    /// <summary>How many strokes have a visual now.</summary>
    public int DrawnCount => _drawn.Count;

    private Brush Brush(uint color) => _brushes.TryGetValue(color, out var b) ? b : _brushes[color] = InkShapes.ToBrush(color);

    private ContainerVisual Home(InkKind kind, uint color)
    {
        if (kind != InkKind.Highlighter) return _lines;
        if (_markers.TryGetValue(color, out var home)) return home;
        _markerRoot.Children.Add(home = new ContainerVisual { Opacity = MarkerOpacity });
        return _markers[color] = home;
    }

    /// <param name="strokes">The strokes to draw, oldest first, each with how far it is moved. The caller leaves out what is far from view.</param>
    /// <param name="dragged">For strokes that follow the pointer now, how they are changed on top of that.</param>
    public void Show(IEnumerable<(InkStroke Stroke, Vector Shift)> strokes, Func<Guid, Matrix?>? dragged = null)
    {
        var wanted = new Dictionary<ContainerVisual, List<Visual>>();
        var keep = new HashSet<Guid>();
        foreach (var (s, shift) in strokes)
        {
            keep.Add(s.Id);
            if (!_drawn.TryGetValue(s.Id, out var v))
            {
                _drawn[s.Id] = v = new DrawingVisual { Opacity = s.Kind == InkKind.Pencil ? PencilOpacity : 1 };
                using var dc = v.RenderOpen();
                dc.DrawGeometry(Brush(s.Color), null, InkShapes.Outline(InkShapes.ToStroke(s)));
            }
            if (v.Offset != shift) v.Offset = shift;
            // A visual's transform comes before its offset, but the drag is in the note's units.
            var drag = dragged?.Invoke(s.Id) is { } m ? new MatrixTransform(new Matrix(1, 0, 0, 1, shift.X, shift.Y) * m * new Matrix(1, 0, 0, 1, -shift.X, -shift.Y)) : null;
            if (drag is not null || v.Transform is not null) v.Transform = drag;
            var home = Home(s.Kind, s.Color);
            if (!wanted.TryGetValue(home, out var list)) wanted[home] = list = [];
            list.Add(v);
        }
        foreach (var id in _drawn.Keys.Where(id => !keep.Contains(id)).ToList()) _drawn.Remove(id);
        if (_live is { } live) { if (!wanted.TryGetValue(live.Home, out var list)) wanted[live.Home] = list = []; list.Add(live.Root); }
        foreach (var home in _markers.Values.Append(_lines)) Sync(home.Children, wanted.GetValueOrDefault(home) ?? []);
        foreach (var (color, home) in _markers.Where(m => m.Value.Children.Count == 0).ToList()) { _markerRoot.Children.Remove(home); _markers.Remove(color); }
    }

    /// <summary>Changes only what differs: a new stroke is one insertion, whatever else is on the page.</summary>
    private static void Sync(VisualCollection now, List<Visual> wanted)
    {
        var set = wanted.ToHashSet();
        for (var i = now.Count - 1; i >= 0; i--) if (!set.Contains(now[i])) now.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < now.Count && now[i] == wanted[i]) continue;
            if (VisualTreeHelper.GetParent(wanted[i]) is not null) now.Remove(wanted[i]);
            now.Insert(i, wanted[i]);
        }
    }

    // ---- The stroke being drawn ----

    private sealed record LiveStroke(ContainerVisual Home, ContainerVisual Root, Brush Brush, double Size)
    {
        public List<InkPoint> Points { get; } = [];
        public int Settled { get; set; }
        public DrawingVisual Tail { get; set; } = new();
    }

    public IReadOnlyList<InkPoint> LivePoints => _live?.Points ?? (IReadOnlyList<InkPoint>)[];

    public void Begin(InkKind kind, uint color, double size)
    {
        var root = new ContainerVisual { Opacity = kind == InkKind.Pencil ? PencilOpacity : 1 };
        _live = new LiveStroke(Home(kind, color), root, Brush(color), size);
        root.Children.Add(_live.Tail);
        _live.Home.Children.Add(root);
    }

    /// <summary>Only the last few points are drawn again, so a long stroke costs no more than a short one.</summary>
    public void Extend(IEnumerable<InkPoint> points)
    {
        const int piece = 32;
        if (_live is not { } live) return;
        live.Points.AddRange(points);
        while (live.Points.Count - live.Settled > 2 * piece)
        {
            Draw(live, live.Points.GetRange(live.Settled, piece + 1));
            live.Settled += piece;
            live.Root.Children.Add(live.Tail = new DrawingVisual());
        }
        Draw(live, live.Points.GetRange(live.Settled, live.Points.Count - live.Settled));
    }

    /// <summary>For a straight line, which is not extended but replaced.</summary>
    public void Redraw(IReadOnlyList<InkPoint> points)
    {
        if (_live is not { } live) return;
        live.Points.Clear();
        live.Points.AddRange(points);
        Draw(live, live.Points);
    }

    private static void Draw(LiveStroke live, List<InkPoint> points)
    {
        using var dc = live.Tail.RenderOpen();
        dc.DrawGeometry(live.Brush, null, InkShapes.Outline(InkShapes.ToStroke(points, live.Size)));
    }

    public IReadOnlyList<InkPoint> End()
    {
        if (_live is not { } live) return [];
        live.Home.Children.Remove(live.Root);
        _live = null;
        return live.Points;
    }
}
