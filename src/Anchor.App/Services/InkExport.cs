using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anchor.App.Controls;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.App.Services;

/// <summary>Pictures of ink: of a few strokes for the clipboard, or of a whole note for a file.</summary>
internal static class InkExport
{
    private const double Scale = 2; // pixels per unit: sharp on a high-DPI screen and in print
    private const int MaxSide = 16_000; // what WPF and most programs can still open; a longer note becomes several pictures

    /// <summary>Strokes alone on a transparent ground.</summary>
    public static BitmapSource Picture(IReadOnlyList<InkStroke> strokes, double scale)
    {
        var area = strokes.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b)).Inflate(4);
        var (w, h) = (area.Right - area.Left, area.Height);
        scale = Math.Min(scale, 4000 / Math.Max(w, h)); // smaller rather than more memory than the clipboard should take
        var layer = new InkLayer();
        layer.Show(strokes.Select(s => (s, new Vector(-area.Left, -area.Top))));
        layer.Measure(new Size(w, h));
        layer.Arrange(new Rect(0, 0, w, h));
        var picture = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * scale)), Math.Max(1, (int)Math.Ceiling(h * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(layer);
        picture.Freeze();
        return picture;
    }

    public static byte[] Png(BitmapSource picture)
    {
        using var stream = new MemoryStream();
        WritePng(picture, stream);
        return stream.ToArray();
    }

    private static void WritePng(BitmapSource picture, Stream stream)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        png.Save(stream);
    }

    /// <summary>Writes the whole note as a picture, or as several if it is very long. Returns the files. An existing file is replaced only if it is the named one.</summary>
    public static IReadOnlyList<string> SavePng(Note note, SettingsService settings, string path, bool paper)
    {
        using var page = new NotePicture(note, settings, paper);
        var files = new List<string>();
        for (var top = 0.0; top < page.Height;)
        {
            var end = page.Height - top <= MaxSide / Scale ? page.Height : page.BreakBefore(top, top + MaxSide / Scale);
            var file = path;
            for (var i = 2; files.Count > 0 && (files.Contains(file) || File.Exists(file)); i++) file = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}");
            using (var stream = File.Create(file)) WritePng(page.Render(top, end, Scale), stream);
            files.Add(file);
            top = end;
        }
        return files;
    }

    public static void SavePdf(Note note, SettingsService settings, string path, bool paper)
    {
        using var page = new NotePicture(note, settings, paper);
        // At its size on screen, or smaller if it is too wide for the paper.
        var points = Math.Min(0.75, (PdfWriter.PageWidth - 2 * PdfWriter.Margin) / page.Width);
        var room = (PdfWriter.PageHeight - 2 * PdfWriter.Margin) / points;
        using var file = File.Create(path);
        using var pdf = new PdfWriter(file);
        for (var top = 0.0; top < page.Height;)
        {
            var end = page.Height - top <= room ? page.Height : page.BreakBefore(top, top + room);
            var picture = new FormatConvertedBitmap(page.Render(top, end, Scale), PixelFormats.Rgb24, null, 0);
            var rgb = new byte[picture.PixelWidth * picture.PixelHeight * 3];
            picture.CopyPixels(rgb, picture.PixelWidth * 3, 0);
            pdf.AddPage(picture.PixelWidth, picture.PixelHeight, rgb, points / Scale);
            top = end;
        }
    }
}

/// <summary>A note laid out as in its window, but whole and off screen. It uses copies of the views, so nothing in an open note is touched.</summary>
internal sealed class NotePicture : IDisposable
{
    private const double HeaderSpace = 44;

    private readonly NoteViewModel _note;
    private readonly InkSurface _surface;
    private readonly Border _root;
    private readonly Brush _ground, _text;
    private readonly FontFamily _font;
    private readonly double _header;

    public NotePicture(Note note, SettingsService settings, bool paper)
    {
        _note = new NoteViewModel(note with { Input = InputMode.Note, Paper = paper ? note.Paper : new Paper() });
        INoteBody body = _note.IsChecklist ? new ChecklistView { FontSize = note.Appearance.FontSize } : new NoteEditor { FontSize = note.Appearance.FontSize, Padding = new Thickness(9, 2, 6, 8) };
        body.Attach(_note);
        _surface = new InkSurface(_note, settings, body) { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
        body.IsReadOnly = true; // hides "Add task"
        var width = note.Placements.TryGetValue(note.Pin.Mode, out var p) || note.Placements.TryGetValue(PinMode.Floating, out p) ? p.Width : WindowPlacement.DefaultWidth;
        _root = new Border { Child = _surface };
        (_ground, _text, _font) = ((Brush)_root.FindResource("Note." + note.Appearance.Color), (Brush)_root.FindResource("TextPrimary"), (FontFamily)_root.FindResource("TextFont"));
        _header = string.IsNullOrWhiteSpace(note.Title) ? 0 : HeaderSpace;
        _root.Measure(new Size(width, 400));
        _root.Arrange(new Rect(0, 0, width, 400));
        _surface.Settle();
    }

    public double Width => _surface.PageSize.Width;
    public double Height => _header + _surface.PageSize.Height;

    /// <summary>A place to cut near the end of the page that goes through no line of text and no stroke, if there is one in its last third.</summary>
    public double BreakBefore(double top, double limit)
    {
        var y = _surface.FreeAbove(limit - _header) + _header;
        return y < limit - (limit - top) / 3 ? limit : y;
    }

    public BitmapSource Render(double top, double bottom, double scale)
    {
        var picture = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(Width * scale)), Math.Max(1, (int)Math.Round((bottom - top) * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var ground = new DrawingVisual();
        using (var dc = ground.RenderOpen())
        {
            dc.DrawRectangle(_ground, null, new Rect(0, 0, Width + 1, bottom - top + 1));
            if (_header > 0 && top < _header)
            {
                var title = new FormattedText(_note.Title.Trim(), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(_font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 16, _text, scale) { MaxTextWidth = Math.Max(20, Width - 24), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(title, new Point(12, 12 - top));
            }
        }
        picture.Render(ground);
        _surface.RenderTo(picture, _header - top, new Rect(0, Math.Max(0, top - _header), Width, bottom - top), scale);
        picture.Freeze();
        return picture;
    }

    public void Dispose() { _surface.Detach(); _surface.Release().Detach(); }
}
