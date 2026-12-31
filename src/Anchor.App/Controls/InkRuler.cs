using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace Anchor.App.Controls;

/// <summary>A ruler that lies on the note to draw along. It is only on screen: never saved, copied or exported.</summary>
internal sealed class InkRuler : FrameworkElement
{
    private const double HalfLength = 150, HalfWidth = 26, SnapWithin = 3;
    private static readonly double[] Stops = [0, 30, 45, 60, 90, 120, 135, 150, 180];

    private double _turned;

    public InkRuler()
    {
        Focusable = true;
        IsHitTestVisible = false; // the note's surface decides what a press on it means
        SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        FocusVisualStyle = null; // drawn below, turned with the ruler
        Announce();
    }

    /// <summary>In the note's units.</summary>
    public Point Center { get; private set; }

    /// <summary>0 to below 180, clockwise from level, after snapping.</summary>
    public double Angle { get; private set; }

    public event Action? Dismissed;

    public void MoveTo(Point center) { Center = center; InvalidateVisual(); }

    /// <summary>Turns by any amount. It rests on common angles until it is turned clearly past them.</summary>
    public void Turn(double by)
    {
        _turned = ((_turned + by) % 180 + 180) % 180;
        var stop = Stops.MinBy(s => Math.Abs(s - _turned));
        Angle = Math.Abs(stop - _turned) <= SnapWithin ? stop % 180 : Math.Round(_turned);
        Announce();
        InvalidateVisual();
    }

    private void Announce() => AutomationProperties.SetName(this, $"Ruler, {Angle:0} degrees");

    private (Vector Along, Vector Across) Axes
    {
        get { var a = Angle * Math.PI / 180; return (new(Math.Cos(a), Math.Sin(a)), new(-Math.Sin(a), Math.Cos(a))); }
    }

    public bool Covers(Point p) { var (along, across) = Axes; var v = p - Center; return Math.Abs(v * along) <= HalfLength && Math.Abs(v * across) <= HalfWidth; }

    /// <summary>For a press just outside a long edge: puts any point on that edge, so that a line drawn from there is straight.</summary>
    /// <param name="half">Half the thickness of the line, which must lie beside the ruler and not under it.</param>
    public Func<Point, Point>? EdgeNear(Point p, double half)
    {
        var (along, across) = Axes;
        var v = p - Center;
        if (Math.Abs(v * along) > HalfLength + 8 || Math.Abs(v * across) is < HalfWidth or > HalfWidth + 16) return null;
        var side = Math.Sign(v * across) * (HalfWidth + half);
        return q => Center + along * Math.Clamp((q - Center) * along, -HalfLength, HalfLength) + across * side;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var line = (Brush)FindResource("TextSecondary");
        dc.PushTransform(new MatrixTransform(new RotateTransform(Angle).Value * new TranslateTransform(Center.X, Center.Y).Value));
        var box = new Rect(-HalfLength, -HalfWidth, 2 * HalfLength, 2 * HalfWidth);
        dc.PushOpacity(0.85);
        dc.DrawRoundedRectangle((Brush)FindResource("Surface"), new Pen(IsKeyboardFocused ? (Brush)FindResource("Accent") : line, IsKeyboardFocused ? 2 : 1), box, 4, 4);
        dc.Pop();
        var pen = new Pen(line, 1);
        for (var i = 1; i < 2 * HalfLength / 10; i++)
        {
            var (x, length) = (i * 10 - HalfLength + 0.5, i % 5 == 0 ? 9 : 5);
            dc.DrawLine(pen, new(x, -HalfWidth), new(x, length - HalfWidth));
            dc.DrawLine(pen, new(x, HalfWidth), new(x, HalfWidth - length));
        }
        var text = new FormattedText($"{Angle:0}°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("TextFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 14, (Brush)FindResource("TextPrimary"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (Angle is > 90 and < 180) dc.PushTransform(new RotateTransform(180)); // never upside down
        dc.DrawText(text, new(-text.Width / 2, -text.Height / 2));
        if (Angle is > 90 and < 180) dc.Pop();
        dc.Pop();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    /// <summary>Arrows move it, Ctrl with Left or Right turns it, Esc puts it away.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        var turn = Keyboard.Modifiers == ModifierKeys.Control;
        var step = Keyboard.Modifiers == ModifierKeys.Shift ? 1 : 8;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Left when turn: Nudge(-1); break;
            case Key.Right when turn: Nudge(1); break;
            case Key.Left: MoveTo(Center + new Vector(-step, 0)); break;
            case Key.Right: MoveTo(Center + new Vector(step, 0)); break;
            case Key.Up: MoveTo(Center + new Vector(0, -step)); break;
            case Key.Down: MoveTo(Center + new Vector(0, step)); break;
            case Key.Escape: Dismissed?.Invoke(); break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>One step of exactly a degree, for the keyboard and the mouse wheel, where resting on an angle would hold it there.</summary>
    public void Nudge(double by) { _turned = ((Angle + by) % 180 + 180) % 180; Angle = _turned; Announce(); InvalidateVisual(); }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
