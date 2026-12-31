using System.Collections.Immutable;
using Anchor.Core.Models;

namespace Anchor.Core.Services;

/// <summary>
/// The points of a stroke as bytes: a version, flags, the number of points, then the change from point to point in 1/64 units,
/// with one byte of pressure each if the pen gave any. Described in docs/anchor-ink/data-format.md.
/// </summary>
public static class InkCodec
{
    private const byte Version = 1, HasPressure = 1;
    public const int MaxPoints = 100_000;

    public static byte[] Write(ImmutableArray<InkPoint> points)
    {
        var pressure = points.Any(p => p.Pressure != InkPoint.NoPressure);
        var bytes = new List<byte>(points.Length * 4 + 8) { Version, pressure ? HasPressure : (byte)0 };
        Number((uint)points.Length);
        var (x, y) = (0, 0);
        foreach (var p in points)
        {
            var (nx, ny) = ((int)Math.Round(p.X * 64.0), (int)Math.Round(p.Y * 64.0));
            Number(Zigzag(nx - x));
            Number(Zigzag(ny - y));
            if (pressure) bytes.Add((byte)Math.Round(p.Pressure * 255));
            (x, y) = (nx, ny);
        }
        return [.. bytes];

        void Number(uint v) { for (; v >= 0x80; v >>= 7) bytes.Add((byte)(v | 0x80)); bytes.Add((byte)v); }
        static uint Zigzag(int v) => (uint)((v << 1) ^ (v >> 31));
    }

    /// <summary>Null if the bytes are not a whole, valid stroke. Nothing is allocated for a size that the data cannot contain.</summary>
    public static ImmutableArray<InkPoint>? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 5 || bytes[0] != Version || bytes[1] > HasPressure) return null;
        var pressure = bytes[1] == HasPressure;
        var at = 2;
        if (Number(bytes, ref at) is not (> 0 and <= MaxPoints and var count) || count * 2 > bytes.Length - at) return null;
        var points = ImmutableArray.CreateBuilder<InkPoint>((int)count);
        long x = 0, y = 0;
        for (var i = 0; i < count; i++)
        {
            if (Number(bytes, ref at) is not { } dx || Number(bytes, ref at) is not { } dy || pressure && at >= bytes.Length) return null;
            (x, y) = (x + Unzigzag(dx), y + Unzigzag(dy));
            if (Math.Abs(x) > InkPoint.Limit * 64 || Math.Abs(y) > InkPoint.Limit * 64) return null;
            points.Add(new((float)(x / 64.0), (float)(y / 64.0), pressure ? bytes[at++] / 255f : InkPoint.NoPressure));
        }
        return at == bytes.Length ? points.MoveToImmutable() : null;

        static uint? Number(ReadOnlySpan<byte> bytes, ref int at)
        {
            uint v = 0;
            for (var shift = 0; shift < 35; shift += 7)
            {
                if (at >= bytes.Length) return null;
                var b = bytes[at++];
                v |= (uint)(b & 0x7F) << shift;
                if (b < 0x80) return v;
            }
            return null;
        }
        static int Unzigzag(uint v) => (int)(v >> 1) ^ -(int)(v & 1);
    }

    // ---- Strokes on the clipboard ----

    private const int MaxClipboard = 20_000_000;

    /// <summary>Strokes as they lie on screen, for pasting into another note. What they were attached to stays behind.</summary>
    public static byte[] Pack(IEnumerable<InkStroke> strokes)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        foreach (var s in strokes)
        {
            var points = Write(s.Points);
            w.Write((byte)s.Kind); w.Write(s.Color); w.Write(s.Size); w.Write(points.Length); w.Write(points);
        }
        return stream.ToArray();
    }

    /// <summary>Null if anything about the data is wrong: another program may have put it there.</summary>
    public static IReadOnlyList<InkStroke>? Unpack(byte[] data)
    {
        if (data.Length is 0 or > MaxClipboard) return null;
        var result = new List<InkStroke>();
        using var r = new BinaryReader(new MemoryStream(data));
        try
        {
            while (r.BaseStream.Position < data.Length)
            {
                var (kind, color, size, length) = ((InkKind)r.ReadByte(), r.ReadUInt32(), r.ReadDouble(), r.ReadInt32());
                if (length < 0 || length > data.Length - r.BaseStream.Position || Make(Guid.NewGuid(), kind, color, size, r.ReadBytes(length)) is not { } stroke) return null;
                result.Add(stroke);
            }
        }
        catch (EndOfStreamException) { return null; }
        return result;
    }

    /// <summary>A stroke from outside data, or null if it is not one Anchor could have made.</summary>
    public static InkStroke? Make(Guid id, InkKind kind, uint color, double size, ReadOnlySpan<byte> points) =>
        Enum.IsDefined(kind) && size is >= InkStroke.MinSize and <= InkStroke.MaxSize && Read(points) is { } p ? new InkStroke(id, kind, color == InkSettings.Automatic ? color : color | 0xFF000000, size, p) : null;
}
