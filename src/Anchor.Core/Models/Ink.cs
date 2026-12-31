using System.Collections.Immutable;

namespace Anchor.Core.Models;

/// <summary>What typing, a finger, a pen and the mouse do in a note.</summary>
public enum InputMode { Note, Notepad, Both }

public enum InkKind { Pen, Pencil, Highlighter }

public enum InkTool { Pen, Pencil, Highlighter, Eraser, Lasso, Line, Hand, Text }

public enum PaperStyle { Blank, Ruled, Grid, Dotted, Margin }

public sealed record Paper
{
    public const double Narrow = 20, Medium = 28, Wide = 36, MinSpacing = 12, MaxSpacing = 80, DefaultOpacity = 0.35;

    public PaperStyle Style { get; init; }
    public double Spacing { get; init => field = double.IsFinite(value) ? Math.Clamp(value, MinSpacing, MaxSpacing) : Medium; } = Medium;
    public double Opacity { get; init => field = double.IsFinite(value) ? Math.Clamp(value, 0.1, 1) : DefaultOpacity; } = DefaultOpacity;
}

/// <summary>A rectangle in document units: device-independent, from the top left of the note's content, whatever is scrolled or zoomed.</summary>
public readonly record struct InkRect(double Left, double Top, double Right, double Bottom)
{
    public double Height => Bottom - Top;
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Top + Bottom) / 2;
    public InkRect Inflate(double by) => new(Left - by, Top - by, Right + by, Bottom + by);
    public InkRect Offset(double x, double y) => new(Left + x, Top + y, Right + x, Bottom + y);
    public InkRect Union(InkRect o) => new(Math.Min(Left, o.Left), Math.Min(Top, o.Top), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
    public bool Meets(InkRect o) => Left <= o.Right && o.Left <= Right && Top <= o.Bottom && o.Top <= Bottom;
}

/// <summary>One sample of a stroke. Places are kept to 1/64 unit, which is what the file stores.</summary>
/// <param name="Pressure">0 to 1. A finger and the mouse have none and use 0.5.</param>
public readonly record struct InkPoint(float X, float Y, float Pressure)
{
    public const float NoPressure = 0.5f;
    public const double Limit = 1_000_000;

    public static InkPoint At(double x, double y, double pressure = NoPressure) => new(Snap(x), Snap(y), pressure == NoPressure ? NoPressure : (float)(Math.Round(Math.Clamp(pressure, 0, 1) * 255) / 255));

    private static float Snap(double v) => (float)(Math.Round((double.IsFinite(v) ? Math.Clamp(v, -Limit, Limit) : 0) * 64) / 64);
}

/// <summary>
/// What a stroke stays with when the text around it moves. X and Y are where that place was when the stroke was drawn;
/// the stroke is shown shifted by however far the place has moved since.
/// </summary>
/// <param name="Block">The line of text, or <see cref="Guid.Empty"/> for the top of the note.</param>
/// <param name="Offset">A character in it, for an annotation. <see cref="Under"/> for a drawing that hangs below the line.</param>
/// <param name="X">Null if the stroke only follows up and down.</param>
public sealed record InkAnchor(Guid Block, int Offset, double? X, double Y)
{
    public const int Under = -1;
    public static readonly InkAnchor Top = new(Guid.Empty, Under, null, 0);
    public bool IsDrawing => Offset == Under;
}

/// <summary>One stroke. It never changes: an edit makes another stroke with another ID, so an ID in the file always means the same ink.</summary>
public sealed record InkStroke(Guid Id, InkKind Kind, uint Color, double Size, ImmutableArray<InkPoint> Points)
{
    public const double MinSize = 0.5, MaxSize = 60;

    public InkAnchor Anchor { get; init; } = InkAnchor.Top;

    /// <summary>For a drawing: how far below it the next text must start.</summary>
    public double Room { get; init; } = InkPlacement.Gap;

    /// <summary>The inked area as drawn, thickness included.</summary>
    public InkRect Bounds { get; } = Measure(Size, Points);

    /// <summary>The same stroke with something changed, under a new ID.</summary>
    public InkStroke Changed(ImmutableArray<InkPoint>? points = null, InkAnchor? anchor = null, double? room = null, double? size = null) =>
        new(Guid.NewGuid(), Kind, Color, size ?? Size, points ?? Points) { Anchor = anchor ?? Anchor, Room = room ?? Room };

    private static InkRect Measure(double size, ImmutableArray<InkPoint> points)
    {
        double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
        foreach (var p in points)
        {
            var half = size / 2 * (1.5 * p.Pressure + 0.25); // how WPF turns pressure into width
            (l, t, r, b) = (Math.Min(l, p.X - half), Math.Min(t, p.Y - half), Math.Max(r, p.X + half), Math.Max(b, p.Y + half));
        }
        return points.IsEmpty ? default : new(l, t, r, b);
    }

    public bool Equals(InkStroke? other) => Id == other?.Id;
    public override int GetHashCode() => Id.GetHashCode();
}

/// <summary>
/// A note's handwriting: an immutable list of strokes, oldest first. Lists share what did not change, so undo steps are cheap.
/// The strokes of a closed note stay in the file; <see cref="IsLoaded"/> is then false, and such a value is never written back.
/// </summary>
public sealed class InkDocument
{
    public static readonly InkDocument Empty = new([], true, 0, []);

    private Dictionary<Guid, double>? _reach;

    private InkDocument(ImmutableList<InkStroke> strokes, bool loaded, int count, ImmutableArray<string> damaged) => (Strokes, IsLoaded, Count, Damaged) = (strokes, loaded, count, damaged);

    public ImmutableList<InkStroke> Strokes { get; }
    public bool IsLoaded { get; }
    public int Count { get; }

    /// <summary>IDs of strokes in the file that could not be read. They are left there.</summary>
    public ImmutableArray<string> Damaged { get; }

    public static InkDocument Loaded(IEnumerable<InkStroke> strokes, IEnumerable<string>? damaged = null) { var list = strokes.ToImmutableList(); return new(list, true, list.Count, [.. damaged ?? []]); }

    public static InkDocument Stored(int count) => count == 0 ? Empty : new([], false, count, []);

    public InkDocument With(ImmutableList<InkStroke> strokes) =>
        !IsLoaded ? throw new InvalidOperationException("This handwriting is not loaded.") : ReferenceEquals(strokes, Strokes) ? this : new(strokes, true, strokes.Count, Damaged);

    public InkDocument Add(IEnumerable<InkStroke> strokes) => With(Strokes.AddRange(strokes));

    /// <summary>Swaps some strokes for others at the same depth. A stroke swapped for nothing is erased.</summary>
    public InkDocument Replace(IReadOnlyDictionary<Guid, IReadOnlyList<InkStroke>> changes) =>
        changes.Count == 0 ? this : With(Strokes.SelectMany(s => changes.TryGetValue(s.Id, out var next) ? next : [s]).ToImmutableList());

    /// <summary>For a copy of a note, whose lines have new IDs in the same order.</summary>
    public InkDocument Rebind(NoteDocument from, NoteDocument to) => Map(a => from.IndexOf(a.Block) is >= 0 and var i ? a with { Block = to.Blocks[i].Id } : a);

    // ---- Drawings keep the text below them clear ----

    /// <summary>
    /// The extra space above each line that keeps text below the drawings before it. It is worked out, never stored, so erasing,
    /// moving and undo need no special care. Blank lines between a drawing and the next text count as space already there.
    /// </summary>
    /// <param name="blankHeight">The height of a blank line.</param>
    /// <returns>The space for each line that needs some. Under <see cref="Guid.Empty"/>: what the drawings after the last line need.</returns>
    public Dictionary<Guid, double> Spaces(IEnumerable<(Guid Id, bool Shown, bool Solid)> lines, double blankHeight)
    {
        var result = new Dictionary<Guid, double>();
        _reach ??= Strokes.Where(s => s.Anchor.IsDrawing).GroupBy(s => s.Anchor.Block).ToDictionary(g => g.Key, g => g.Max(s => s.Bounds.Bottom - s.Anchor.Y + s.Room));
        if (_reach.Count == 0) return result;
        var owed = _reach.GetValueOrDefault(Guid.Empty);
        foreach (var (id, shown, solid) in lines)
        {
            if (shown && solid) { if (owed > 0.5) result[id] = owed; owed = 0; }
            else if (shown) owed -= blankHeight;
            owed = Math.Max(owed, _reach.GetValueOrDefault(id, double.MinValue));
        }
        if (owed > 0.5) result[Guid.Empty] = owed;
        return result;
    }

    // ---- Ink stays with its text when the text is edited ----

    /// <summary>
    /// Moves each stroke's hold on the text from one version to the next. An annotation keeps to its character; if that was deleted, to where
    /// it was. A drawing keeps its place between the lines, also when tasks are reordered. No stroke is ever removed.
    /// </summary>
    public InkDocument Follow(NoteDocument from, NoteDocument to)
    {
        if (ReferenceEquals(from, to) || Strokes.All(s => s.Anchor.Block == Guid.Empty)) return this;
        var now = new Dictionary<Guid, int>();
        for (var i = 0; i < to.Blocks.Length; i++) now[to.Blocks[i].Id] = i;
        var known = from.Blocks.Select(b => b.Id).ToHashSet();
        var reordered = from.Blocks.Length == to.Blocks.Length && from.Blocks.All(b => now.ContainsKey(b.Id)) && !from.Blocks.Select(b => b.Id).SequenceEqual(to.Blocks.Select(b => b.Id));
        return Map(Move);

        InkAnchor Move(InkAnchor a)
        {
            var was = from.IndexOf(a.Block);
            if (was < 0) return a;
            if (a.IsDrawing && reordered) return a with { Block = to.Blocks[was].Id };
            var old = from.Blocks[was].Text;
            if (now.TryGetValue(a.Block, out var i)) return to.Blocks[i].Text == old ? a : Within(a, old, i);
            // The line is gone: joined with the one above it, or deleted.
            var above = was - 1;
            while (above >= 0 && !now.ContainsKey(from.Blocks[above].Id)) above--;
            if (above < 0) return a.IsDrawing ? a with { Block = Guid.Empty } : a with { Block = to.Blocks[0].Id, Offset = 0 };
            var host = to.Blocks[now[from.Blocks[above].Id]];
            if (a.IsDrawing) return a with { Block = host.Id };
            var joined = old.Length > 0 && host.Text.Length >= from.Blocks[above].Text.Length + old.Length && host.Text.EndsWith(old, StringComparison.Ordinal);
            return a with { Block = host.Id, Offset = host.Text.Length - (joined ? old.Length - Math.Min(a.Offset, old.Length) : 0) };
        }

        // The line was edited, or split into itself and new lines below it: one change, found by what is the same before and after it.
        InkAnchor Within(InkAnchor a, string old, int i)
        {
            var last = i;
            while (last + 1 < to.Blocks.Length && !known.Contains(to.Blocks[last + 1].Id)) last++;
            var next = string.Join('\n', to.Blocks.AsSpan(i, last - i + 1).ToArray().Select(b => b.Text));
            var (start, end) = (0, 0);
            while (start < old.Length && start < next.Length && old[start] == next[start]) start++;
            while (end < old.Length - start && end < next.Length - start && old[^(end + 1)] == next[^(end + 1)]) end++;
            var at = a.IsDrawing ? old.Length : Math.Min(a.Offset, old.Length);
            var moved = at < start || start == old.Length ? at : at >= old.Length - end ? at + next.Length - old.Length : start;
            for (; i < last && moved > to.Blocks[i].Text.Length; i++) moved -= to.Blocks[i].Text.Length + 1;
            return a with { Block = to.Blocks[i].Id, Offset = a.IsDrawing ? InkAnchor.Under : moved };
        }
    }

    private InkDocument Map(Func<InkAnchor, InkAnchor> change)
    {
        var seen = new Dictionary<InkAnchor, InkAnchor>();
        var next = Strokes;
        var i = 0;
        foreach (var s in Strokes)
        {
            if (!seen.TryGetValue(s.Anchor, out var a)) seen[s.Anchor] = a = change(s.Anchor);
            if (a != s.Anchor) next = next.SetItem(i, s.Changed(anchor: a));
            i++;
        }
        return With(next);
    }
}

/// <summary>A line of text as it is on screen, in document units. A long paragraph is several of them.</summary>
public readonly record struct TextRow(Guid Block, double Top, double Bottom, double Left, double Right);

/// <summary>Decides what new or moved ink belongs to: the text it marks, or the empty space it fills.</summary>
/// <param name="Row">The text an annotation belongs to. Null for a drawing.</param>
/// <param name="Sideways">Whether an annotation also follows its text left and right. Ink beside the text does not.</param>
/// <param name="Under">The line a drawing hangs below, or <see cref="Guid.Empty"/>.</param>
/// <param name="IsLast">Whether no text comes after a drawing, so that typing should go on below it.</param>
public readonly record struct InkPlacement(TextRow? Row, bool Sideways, Guid Under, double Room, bool IsLast)
{
    /// <summary>Between a drawing and the text that is typed below it.</summary>
    public const double Gap = 10;

    /// <param name="rows">The rows with text that share some height with the ink, and at least the nearest one above and below, in order.</param>
    public static InkPlacement Of(InkRect ink, IReadOnlyList<TextRow> rows)
    {
        // A line just below the letters is an underline, so a row reaches a little further down than up.
        bool Touches(TextRow r) => r.Top + 0.2 * (r.Bottom - r.Top) < ink.Bottom && ink.Top < r.Bottom + 0.35 * (r.Bottom - r.Top);
        var last = -1;
        for (var i = 0; i < rows.Count; i++) if (Touches(rows[i])) last = i;
        if (last >= 0 && ink.Bottom - rows[last].Bottom <= 0.75 * (rows[last].Bottom - rows[last].Top))
        {
            var row = rows.Where(Touches).MinBy(r => Math.Abs((r.Top + r.Bottom) / 2 - ink.CenterY));
            return new(row, rows.Where(Touches).Any(r => r.Left < ink.Right && ink.Left < r.Right), default, 0, false);
        }
        var above = last;
        if (above < 0) for (var i = 0; i < rows.Count; i++) if (rows[i].Bottom <= ink.CenterY) above = i;
        // Text that is already below stays where it is, however close it is.
        double? next = above + 1 < rows.Count ? rows[above + 1].Top : null;
        return new(null, false, above >= 0 ? rows[above].Block : Guid.Empty, next is { } n ? Math.Clamp(n - ink.Bottom, 0, Gap) : Gap, next is null);
    }
}
