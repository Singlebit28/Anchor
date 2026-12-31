using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Anchor.Core.Services;

/// <summary>
/// Writes a PDF whose pages are one picture each. That is all Anchor needs, and small enough to need no library.
/// Text in it is part of the picture, so it cannot be searched or copied.
/// </summary>
public sealed class PdfWriter : IDisposable
{
    /// <summary>A4 in points, 1/72 inch.</summary>
    public const double PageWidth = 595, PageHeight = 842, Margin = 36;

    private readonly Stream _file;
    private readonly List<long> _objects = [0, 0]; // 1 is the catalogue and 2 the list of pages; both are written last
    private readonly List<int> _pages = [];
    private long _at;

    public PdfWriter(Stream file) { _file = file; Raw("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n"); }

    /// <summary>Adds a page with one picture at its top left margin.</summary>
    /// <param name="rgb">Three bytes per pixel, row by row from the top, without padding.</param>
    /// <param name="points">Points per pixel.</param>
    public void AddPage(int width, int height, byte[] rgb, double points)
    {
        if (rgb.Length != (long)width * height * 3) throw new ArgumentException("The picture has the wrong size.", nameof(rgb));
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(rgb);
        var image = Begin();
        Raw($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {packed.Length} >>\nstream\n");
        packed.Position = 0;
        packed.CopyTo(_file);
        _at += packed.Length;
        Raw("\nendstream\nendobj\n");
        var (w, h) = (width * points, height * points);
        var draw = string.Create(CultureInfo.InvariantCulture, $"q {w:0.###} 0 0 {h:0.###} {Margin:0.###} {PageHeight - Margin - h:0.###} cm /P Do Q");
        var content = Begin();
        Raw($"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream\nendobj\n");
        _pages.Add(Begin());
        Raw(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /XObject << /P {image} 0 R >> >> /Contents {content} 0 R >>\nendobj\n"));
    }

    public void Dispose()
    {
        Begin(1);
        Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        Raw($"<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select(p => $"{p} 0 R"))}] >>\nendobj\n");
        var table = _at;
        Raw($"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in _objects) Raw($"{o:0000000000} 00000 n \n");
        Raw($"trailer\n<< /Size {_objects.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        _file.Flush();
    }

    private int Begin(int id = 0)
    {
        if (id == 0) { _objects.Add(0); id = _objects.Count; }
        _objects[id - 1] = _at;
        Raw($"{id} 0 obj\n");
        return id;
    }

    private void Raw(string text) { var b = Encoding.Latin1.GetBytes(text); _file.Write(b); _at += b.Length; }
}
