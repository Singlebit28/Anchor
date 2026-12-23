using Anchor.Core.Models;

namespace Anchor.Core.Pinning;

/// <summary>A rectangle in physical screen pixels.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;

    public long OverlapArea(PixelRect o) =>
        Math.Max(0L, Math.Min(Right, o.Right) - Math.Max(Left, o.Left)) * Math.Max(0L, Math.Min(Bottom, o.Bottom) - Math.Max(Top, o.Top));
}

/// <param name="Scale">1.0 at 100%, 1.25 at 125% and so on.</param>
public sealed record MonitorInfo(string Name, PixelRect WorkArea, double Scale, bool IsPrimary);

/// <summary>Pure window-position arithmetic, kept free of Win32 so it can be tested without a screen.</summary>
public static class Placement
{
    /// <summary>The monitor showing most of the rectangle, else the primary one.</summary>
    public static MonitorInfo MonitorFor(PixelRect rect, IReadOnlyList<MonitorInfo> monitors)
    {
        var best = monitors.MaxBy(m => m.WorkArea.OverlapArea(rect))!;
        return best.WorkArea.OverlapArea(rect) > 0 ? best : Primary(monitors);
    }

    public static MonitorInfo Primary(IReadOnlyList<MonitorInfo> monitors) => monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

    public static WindowPlacement ToPlacement(PixelRect rect, IReadOnlyList<MonitorInfo> monitors)
    {
        var m = MonitorFor(rect, monitors);
        return new WindowPlacement(m.Name, (rect.Left - m.WorkArea.Left) / m.Scale, (rect.Top - m.WorkArea.Top) / m.Scale, rect.Width / m.Scale, rect.Height / m.Scale);
    }

    /// <summary>Turns a saved placement back into pixels, moved onto a visible monitor if its own is gone.</summary>
    public static PixelRect ToPixels(WindowPlacement p, IReadOnlyList<MonitorInfo> monitors)
    {
        var m = monitors.FirstOrDefault(x => x.Name == p.Monitor) ?? Primary(monitors);
        double w = Math.Max(Finite(p.Width, WindowPlacement.DefaultWidth), WindowPlacement.MinWidth), h = Math.Max(Finite(p.Height, WindowPlacement.DefaultHeight), 40);
        var rect = new PixelRect(m.WorkArea.Left + Px(Finite(p.X, 0), m.Scale), m.WorkArea.Top + Px(Finite(p.Y, 0), m.Scale), Px(w, m.Scale), Px(h, m.Scale));
        return IsReachable(rect, monitors, m.Scale) ? rect : Clamp(rect, m.WorkArea);
    }

    /// <summary>True if enough of the title bar is on a screen to grab the window with the mouse.</summary>
    public static bool IsReachable(PixelRect rect, IReadOnlyList<MonitorInfo> monitors, double scale)
    {
        int strip = Px(32, scale), grip = Px(80, scale);
        return monitors.Any(m =>
            Math.Min(rect.Right, m.WorkArea.Right) - Math.Max(rect.Left, m.WorkArea.Left) >= Math.Min(grip, rect.Width)
            && rect.Top >= m.WorkArea.Top && rect.Top + strip <= m.WorkArea.Bottom);
    }

    /// <summary>Moves the rectangle fully inside the area, shrinking it only if it cannot fit.</summary>
    public static PixelRect Clamp(PixelRect r, PixelRect area)
    {
        int w = Math.Min(r.Width, area.Width), h = Math.Min(r.Height, area.Height);
        return new PixelRect(Math.Clamp(r.Left, area.Left, area.Right - w), Math.Clamp(r.Top, area.Top, area.Bottom - h), w, h);
    }

    /// <summary>Measures a note against its target's nearest corner, so a note at the right edge stays there on resize.</summary>
    public static AttachOffset OffsetFrom(PixelRect target, PixelRect note, double scale)
    {
        bool right = Math.Abs(target.Right - note.Right) < Math.Abs(note.Left - target.Left);
        bool bottom = Math.Abs(target.Bottom - note.Bottom) < Math.Abs(note.Top - target.Top);
        return new AttachOffset(right, bottom,
            (right ? target.Right - note.Right : note.Left - target.Left) / scale,
            (bottom ? target.Bottom - note.Bottom : note.Top - target.Top) / scale);
    }

    /// <summary>Where an attached note belongs now. It is kept on screen without changing the stored offset.</summary>
    public static PixelRect Attached(PixelRect target, AttachOffset o, int noteWidth, int noteHeight, double scale, IReadOnlyList<MonitorInfo> monitors)
    {
        int dx = Px(o.Dx, scale), dy = Px(o.Dy, scale);
        var rect = new PixelRect(
            o.FromRight ? target.Right - dx - noteWidth : target.Left + dx,
            o.FromBottom ? target.Bottom - dy - noteHeight : target.Top + dy, noteWidth, noteHeight);
        return Clamp(rect, MonitorFor(monitors.Any(m => m.WorkArea.OverlapArea(rect) > 0) ? rect : target, monitors).WorkArea);
    }

    private static int Px(double dip, double scale) => (int)Math.Round(Math.Clamp(dip * scale, -100_000, 100_000));
    private static double Finite(double v, double fallback) => double.IsFinite(v) ? v : fallback;
}
