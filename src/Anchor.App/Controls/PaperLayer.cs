using System.Windows;
using System.Windows.Media;
using Anchor.Core.Models;

namespace Anchor.App.Controls;

/// <summary>The lines of the paper, drawn for the visible part only and set on whole screen pixels, so they stay thin and sharp.</summary>
internal sealed class PaperLayer : FrameworkElement
{
    public const double MarginAt = 40;

    private Paper _paper = new();
    private Rect _range;
    private double _zoom = 1;

    public PaperLayer() => IsHitTestVisible = false;

    /// <summary>Paper lines use the theme's own colours, so they suit every note colour and both themes.</summary>
    public void Show(Paper paper, Rect range, double zoom)
    {
        if (paper == _paper && zoom == _zoom && (range == _range || paper.Style == PaperStyle.Blank)) return;
        (_paper, _range, _zoom) = (paper, range, zoom);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc) =>
        Draw(dc, _paper, _range, _zoom * VisualTreeHelper.GetDpi(this).DpiScaleX, (Brush)FindResource("TextSecondary"), (Brush)FindResource("Danger"));

    /// <param name="scale">Screen pixels per unit.</param>
    public static void Draw(DrawingContext dc, Paper paper, Rect range, double scale, Brush line, Brush margin)
    {
        if (paper.Style == PaperStyle.Blank || range.IsEmpty || range.Width <= 0 || range.Height <= 0) return;
        var step = paper.Spacing;
        double Sharp(double v) => (Math.Floor(v * scale) + 0.5) / scale;
        var pen = new Pen(line, 1 / scale);
        pen.Freeze();
        dc.PushOpacity(paper.Opacity);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            void Line(Point a, Point b) { g.BeginFigure(a, false, false); g.LineTo(b, true, false); }
            var (firstRow, firstColumn) = (Math.Max(1, Math.Ceiling(range.Top / step)), Math.Max(1, Math.Ceiling(range.Left / step)));
            if (paper.Style == PaperStyle.Dotted)
            {
                var dot = Math.Max(1, Math.Round(1.5 * scale)) / scale;
                for (var y = firstRow * step; y <= range.Bottom; y += step)
                    for (var x = firstColumn * step; x <= range.Right; x += step) Line(new(Sharp(x) - dot / 2, Sharp(y)), new(Sharp(x) + dot / 2, Sharp(y)));
                pen = new Pen(line, dot);
                pen.Freeze();
            }
            else
            {
                for (var y = firstRow * step; y <= range.Bottom; y += step) Line(new(range.Left, Sharp(y)), new(range.Right, Sharp(y)));
                if (paper.Style == PaperStyle.Grid) for (var x = firstColumn * step; x <= range.Right; x += step) Line(new(Sharp(x), range.Top), new(Sharp(x), range.Bottom));
            }
        }
        shape.Freeze();
        dc.DrawGeometry(null, pen, shape);
        if (paper.Style == PaperStyle.Margin) dc.DrawLine(new Pen(margin, 1 / scale), new(Sharp(MarginAt), range.Top), new(Sharp(MarginAt), range.Bottom));
        dc.Pop();
    }
}
