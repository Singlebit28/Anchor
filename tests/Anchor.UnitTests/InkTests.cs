using System.Collections.Immutable;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.UnitTests;

public class InkTests
{
    private const double Line = 20; // the height of a line of text in these tests

    private static InkStroke Stroke(params (double X, double Y)[] at) => new(Guid.NewGuid(), InkKind.Pen, 0xFF112233, 2, [.. at.Select(p => InkPoint.At(p.X, p.Y))]);
    private static InkStroke Under(Guid block, double bottomOfLine, double from, double to) => Stroke((10, from), (50, to)) with { Anchor = new(block, InkAnchor.Under, null, bottomOfLine) };
    private static InkStroke On(Guid block, int offset) => Stroke((10, 10), (50, 12)) with { Anchor = new(block, offset, 10, 0), Room = 0 };
    private static NoteDocument Text(params string[] lines) => new(lines.Select(DocumentBlock.New));
    private static Dictionary<Guid, double> Spaces(InkDocument ink, NoteDocument d) => ink.Spaces(d.Blocks.Select((b, i) => (b.Id, true, !b.IsBlank || i == d.Blocks.Length - 1)), Line).Where(s => s.Key != Guid.Empty).ToDictionary();
    private static InkAnchor After(InkStroke s, NoteDocument from, NoteDocument to) => Assert.Single(InkDocument.Loaded([s]).Follow(from, to).Strokes).Anchor;

    [Fact]
    public void Notes_start_typed_on_blank_paper_without_ink()
    {
        var n = new Note { Id = Guid.NewGuid() };
        Assert.Equal((InputMode.Note, PaperStyle.Blank, 0, true), (n.Input, n.Paper.Style, n.Ink.Count, n.Ink.IsLoaded));
        Assert.True(n.IsBlank);
        n = n with { Ink = InkDocument.Loaded([Stroke((1, 1))]) };
        Assert.False(n.IsBlank);
        Assert.Equal("Handwritten note", n.DisplayTitle);
    }

    [Fact]
    public void Bounds_include_the_thickness_and_the_pressure()
    {
        Assert.Equal(new InkRect(9, 19, 31, 41), Stroke((10, 20), (30, 40)).Bounds);
        var hard = new InkStroke(Guid.NewGuid(), InkKind.Pen, 0, 4, [InkPoint.At(10, 10, 1)]);
        Assert.Equal(new InkRect(6.5, 6.5, 13.5, 13.5), hard.Bounds);
    }

    // ---- Text goes on below a drawing ----

    [Fact]
    public void New_text_starts_just_below_the_lowest_drawing_and_blank_lines_count()
    {
        var d = Text("Operating Systems", "A process has multiple states.");
        var ink = InkDocument.Loaded([Under(d.Blocks[1].Id, 40, 60, 199), Under(d.Blocks[1].Id, 40, 70, 120)]);
        Assert.Empty(Spaces(ink, d)); // what was typed before stays where it is
        Assert.Equal(170, ink.Spaces(d.Blocks.Select(b => (b.Id, true, true)), Line)[Guid.Empty]); // and whatever follows the text, such as a button, is told to keep clear
        var typed = new NoteDocument(d.Blocks.Add(DocumentBlock.New("next")));
        Assert.Equal(160 + InkPlacement.Gap, Assert.Single(Spaces(ink, typed)).Value); // the ink ends at 200, 160 below the line
        var blanks = new NoteDocument(d.Blocks.Add(DocumentBlock.New()).Add(DocumentBlock.New()).Add(DocumentBlock.New("next")));
        Assert.Equal((blanks.Blocks[4].Id, 130.0), Assert.Single(Spaces(ink, blanks)) is var s ? (s.Key, s.Value) : default);
        // Enough blank lines already: nothing moves.
        Assert.Empty(Spaces(ink, new NoteDocument(d.Blocks.AddRange(Enumerable.Range(0, 9).Select(_ => DocumentBlock.New())).Add(DocumentBlock.New("next")))));
    }

    [Fact]
    public void Erasing_or_moving_a_drawing_changes_the_space_it_needs()
    {
        var d = Text("above", "below");
        var (low, high) = (Under(d.Blocks[0].Id, 20, 30, 219), Under(d.Blocks[0].Id, 20, 30, 79));
        var ink = InkDocument.Loaded([low, high]);
        Assert.Equal(210, Spaces(ink, d)[d.Blocks[1].Id]);
        var erased = ink.Replace(new Dictionary<Guid, IReadOnlyList<InkStroke>> { [low.Id] = [] });
        Assert.Equal(70, Spaces(erased, d)[d.Blocks[1].Id]);
        var cut = ink.Replace(new Dictionary<Guid, IReadOnlyList<InkStroke>> { [low.Id] = [low.Changed(points: [InkPoint.At(10, 30), InkPoint.At(12, 119)])] });
        Assert.Equal(110, Spaces(cut, d)[d.Blocks[1].Id]);
        Assert.Equal(high.Id, cut.Strokes[1].Id); // the order is kept
        Assert.Empty(Spaces(InkDocument.Empty, d));
        // Several drawings, each between its own lines; one at the top of the note.
        var many = InkDocument.Loaded([Stroke((5, 5), (5, 49)), high]);
        Assert.Equal((60.0, 70.0), (Spaces(many, d)[d.Blocks[0].Id], Spaces(many, d)[d.Blocks[1].Id]));
    }

    [Fact]
    public void A_drawing_in_a_blank_note_puts_the_first_line_below_it()
    {
        var d = NoteDocument.Empty();
        Assert.Equal(110, Assert.Single(Spaces(InkDocument.Loaded([Stroke((5, 5), (5, 99))]), d)).Value);
    }

    // ---- What ink belongs to ----

    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();
    private static readonly TextRow[] Rows = [new(A, 0, 20, 5, 200), new(A, 20, 40, 5, 120), new(B, 100, 120, 5, 200)];

    [Theory]
    [InlineData(40, 21, 90, 41, 1)] // a circle around words on the second row
    [InlineData(10, 38, 90, 40, 1)] // an underline below it
    [InlineData(10, 118, 90, 126, 2)] // an underline just below the letters of the last row
    [InlineData(20, 9, 120, 11, 0)] // a highlighted first row
    public void Marks_on_text_are_annotations_and_make_no_room(double l, double t, double r, double b, int row)
    {
        var p = InkPlacement.Of(new(l, t, r, b), Rows);
        Assert.Equal((Rows[row], true, false), (p.Row!.Value, p.Sideways, p.IsLast));
    }

    [Fact]
    public void Ink_beside_text_only_follows_it_up_and_down() => Assert.False(InkPlacement.Of(new(220, 22, 260, 38), Rows).Sideways);

    [Theory]
    [InlineData(5, 45, 80, true, 10, false)] // between the paragraphs
    [InlineData(5, 45, 97, true, 3, false)] // close to the text below, which must not move
    [InlineData(150, 25, 90, true, 10, false)] // starts beside the text and reaches far below it
    [InlineData(5, 130, 300, false, 10, true)] // below everything
    [InlineData(5, 105, 300, false, 10, true)] // starts on the last line and goes on far below it
    public void Ink_in_empty_space_is_a_drawing_that_keeps_room(double l, double t, double b, bool underA, double room, bool last)
    {
        var p = InkPlacement.Of(new(l, t, l + 100, b), Rows);
        Assert.Null(p.Row);
        Assert.Equal((underA ? A : B, room, last), (p.Under, p.Room, p.IsLast));
    }

    [Fact]
    public void Ink_above_all_text_or_without_text_hangs_from_the_top()
    {
        Assert.Equal((Guid.Empty, true), InkPlacement.Of(new(0, 0, 50, 300), []) is var p ? (p.Under, p.IsLast) : default);
        Assert.Equal((Guid.Empty, false), InkPlacement.Of(new(0, 0, 50, 60), [new(A, 100, 120, 5, 90)]) is var q ? (q.Under, q.IsLast) : default);
    }

    // ---- Editing the text ----

    [Fact]
    public void An_annotation_keeps_to_its_word_while_the_line_is_edited_split_and_joined()
    {
        var d = Text("first", "circle this word", "last");
        var id = d.Blocks[1].Id;
        var s = On(id, 7); // the t of "this"
        InkAnchor To(params DocumentBlock[] blocks) => After(s, d, new NoteDocument(blocks));
        Assert.Equal((id, 11), To(d.Blocks[0], d.Blocks[1] with { Text = "now circle this word" }, d.Blocks[2]) is var a ? (a.Block, a.Offset) : default);
        Assert.Equal(7, To(d.Blocks[0], d.Blocks[1] with { Text = "circle this word, twice" }, d.Blocks[2]).Offset);
        Assert.Equal(7, To(d.Blocks[0], d.Blocks[1] with { Text = "circle word" }, d.Blocks[2]).Offset); // the word is gone, the mark stays there
        var (split, _) = d.Split(id, 7);
        var moved = After(s, d, split);
        Assert.Equal((split.Blocks[2].Id, 0), (moved.Block, moved.Offset));
        var (joined, _) = d.Join(d.Blocks[0].Id, id);
        moved = After(s, d, joined);
        Assert.Equal((d.Blocks[0].Id, 12), (moved.Block, moved.Offset));
        moved = After(s, d, d.Remove(id));
        Assert.Equal((d.Blocks[0].Id, 5), (moved.Block, moved.Offset));
        moved = After(s, d, new NoteDocument([DocumentBlock.New("all new")]));
        Assert.Equal(0, moved.Offset);
    }

    [Fact]
    public void A_drawing_keeps_its_place_between_the_lines()
    {
        var d = Text("one", "two", "three");
        var s = Under(d.Blocks[1].Id, 40, 50, 90);
        Assert.Equal(d.Blocks[0].Id, After(s, d, d.Remove(d.Blocks[1].Id)).Block);
        var (end, _) = d.Split(d.Blocks[1].Id, 3); // Enter at the end of the line above it: the new line comes after the drawing
        Assert.Equal(d.Blocks[1].Id, After(s, d, end).Block);
        var (middle, _) = d.Split(d.Blocks[1].Id, 1); // Enter inside that line: both halves stay above the drawing
        Assert.Equal(middle.Blocks[2].Id, After(s, d, middle).Block);
        // A moved task takes its marks along; drawings stay between the same positions.
        var moved = d.MoveTask(d.Blocks[1].Id, 0);
        Assert.Equal(d.Blocks[0].Id, After(s, d, moved).Block);
        Assert.Equal(d.Blocks[1].Id, After(On(d.Blocks[1].Id, 1), d, moved).Block);
        Assert.Equal(Guid.Empty, After(s, d, new NoteDocument([DocumentBlock.New("new")])).Block);
    }

    [Fact]
    public void Conversion_to_a_checklist_and_unrelated_edits_leave_ink_untouched()
    {
        var d = Text("one", "", "three");
        var ink = InkDocument.Loaded([On(d.Blocks[0].Id, 1), Under(d.Blocks[2].Id, 60, 70, 90)]);
        Assert.Same(ink, ink.Follow(d, d.ForChecklist()));
        Assert.Same(ink, ink.Follow(d, d.Replace(d.Blocks[1] with { Text = "two" })));
    }

    [Fact]
    public void A_copy_of_a_note_has_its_own_ink()
    {
        var d = Text("one", "two");
        var copy = d.Duplicate();
        var ink = InkDocument.Loaded([On(d.Blocks[1].Id, 1)]).Rebind(d, copy);
        Assert.Equal(copy.Blocks[1].Id, ink.Strokes[0].Anchor.Block);
    }

    [Fact]
    public void Handwriting_that_is_not_loaded_cannot_be_edited()
    {
        var stored = InkDocument.Stored(3);
        Assert.Equal((false, 3), (stored.IsLoaded, stored.Count));
        Assert.Throws<InvalidOperationException>(() => stored.Add([Stroke((1, 1))]));
    }

    // ---- Undo ----

    [Fact]
    public void Typing_and_ink_are_undone_in_the_order_they_happened()
    {
        var (first, typed) = (NoteDocument.Empty(), NoteDocument.FromText("heading"));
        var circle = InkDocument.Loaded([Stroke((1, 1))]);
        var history = new UndoHistory(new EditState(first, NoteKind.Text, null, InkDocument.Empty));
        Assert.True(history.Commit(new EditState(typed, NoteKind.Text, null, InkDocument.Empty)));
        Assert.True(history.Commit(new EditState(typed, NoteKind.Text, null, circle)));
        Assert.False(history.Commit(new EditState(typed, NoteKind.Text, null, circle)));
        Assert.True(history.Commit(new EditState(typed, NoteKind.Text, null, circle.With(circle.Strokes.Clear()))));
        Assert.Same(circle, history.Undo()!.Ink);
        Assert.Equal((typed, 0), history.Undo() is var s ? (s!.Document, s.Ink.Count) : default);
        Assert.Equal(first, history.Undo()!.Document);
        Assert.Equal(typed, history.Redo()!.Document);
        Assert.Same(circle, history.Redo()!.Ink);
    }

    // ---- Stored form ----

    [Fact]
    public void Points_survive_storage_exactly()
    {
        var random = new Random(7);
        var plain = Enumerable.Range(0, 500).Select(_ => InkPoint.At(random.NextDouble() * 4000 - 50, random.NextDouble() * 90000)).ToImmutableArray();
        Assert.Equal(plain.ToArray(), InkCodec.Read(InkCodec.Write(plain))!.Value.ToArray());
        var pressed = plain.Select(p => InkPoint.At(p.X, p.Y, random.NextDouble())).ToImmutableArray();
        Assert.Equal(pressed.ToArray(), InkCodec.Read(InkCodec.Write(pressed))!.Value.ToArray());
        ImmutableArray<InkPoint> far = [InkPoint.At(double.PositiveInfinity, double.NaN), InkPoint.At(1e300, -1e300)];
        Assert.Equal(far.ToArray(), InkCodec.Read(InkCodec.Write(far))!.Value.ToArray());
        var written = Enumerable.Range(0, 100).Select(i => InkPoint.At(100 + i * 1.3, 200 + i * 0.7)).ToImmutableArray();
        Assert.True(InkCodec.Write(written).Length < 5 * written.Length, "handwriting should take only a few bytes for each point");
    }

    [Fact]
    public void Damaged_or_hostile_bytes_are_refused()
    {
        var good = InkCodec.Write([InkPoint.At(1, 2, 0.3), InkPoint.At(300, 4, 0.9)]);
        for (var length = 0; length < good.Length; length++) Assert.Null(InkCodec.Read(good.AsSpan(0, length)));
        Assert.Null(InkCodec.Read([.. good, 0]));
        Assert.Null(InkCodec.Read([9, .. good[1..]]));
        Assert.Null(InkCodec.Read([1, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x0F, 1, 1])); // claims four billion points
        Assert.Null(InkCodec.Read([1, 0, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80]));
        var random = new Random(3);
        for (var i = 0; i < 5000; i++) { var noise = new byte[random.Next(40)]; random.NextBytes(noise); if (noise.Length > 1) noise[0] = 1; InkCodec.Read(noise); InkCodec.Unpack(noise); }
        Assert.Null(InkCodec.Make(Guid.NewGuid(), (InkKind)9, 0, 2, good));
        Assert.Null(InkCodec.Make(Guid.NewGuid(), InkKind.Pen, 0, double.NaN, good));
        Assert.Null(InkCodec.Make(Guid.NewGuid(), InkKind.Pen, 0, 1e9, good));
    }

    [Fact]
    public void Copied_strokes_come_back_with_new_identities()
    {
        var s = Stroke((1, 2), (3, 4)) with { Anchor = new(Guid.NewGuid(), 3, 1, 1) };
        var back = Assert.Single(InkCodec.Unpack(InkCodec.Pack([s]))!);
        Assert.Equal((s.Kind, s.Color, s.Size, InkAnchor.Top), (back.Kind, back.Color, back.Size, back.Anchor));
        Assert.Equal(s.Points.ToArray(), back.Points.ToArray());
        Assert.NotEqual(s.Id, back.Id);
    }

    [Fact]
    public void Paper_and_preferences_keep_to_their_limits()
    {
        Assert.Equal((Paper.MinSpacing, 1.0), new Paper { Spacing = -5, Opacity = 7 } is var p ? (p.Spacing, p.Opacity) : default);
        Assert.Equal(Paper.Medium, new Paper { Spacing = double.NaN }.Spacing);
        Assert.Equal((2.0, InkStroke.MaxSize), new InkSettings { PenSize = double.NaN, EraserSize = 1e9 } is var s ? (s.PenSize, s.EraserSize) : default);
    }

    [Fact]
    public void A_PDF_has_its_pages_and_a_table_that_finds_every_object()
    {
        using var file = new MemoryStream();
        using (var pdf = new PdfWriter(file))
        {
            pdf.AddPage(3, 2, new byte[18], 0.5);
            pdf.AddPage(1, 1, [255, 0, 0], 100);
            Assert.Throws<ArgumentException>(() => pdf.AddPage(4, 4, new byte[5], 1));
        }
        var text = System.Text.Encoding.Latin1.GetString(file.ToArray());
        Assert.Contains("/Count 2 ", text);
        var table = int.Parse(text.Split("startxref\n")[1].Split('\n')[0]);
        var lines = text[table..].Split('\n');
        Assert.Equal("xref", lines[0]);
        var count = int.Parse(lines[1].Split(' ')[1]);
        for (var i = 1; i < count; i++) Assert.StartsWith($"{i} 0 obj\n", text[int.Parse(lines[2 + i][..10])..]);
    }

    [Fact]
    public void A_stroke_in_the_automatic_colour_stays_automatic()
    {
        var points = InkCodec.Write([InkPoint.At(1, 2, 0.5), InkPoint.At(3, 4, 0.5)]);
        Assert.Equal(InkSettings.Automatic, InkCodec.Make(Guid.NewGuid(), InkKind.Pen, InkSettings.Automatic, 2, points)!.Color);
        Assert.Equal(0xFF123456, InkCodec.Make(Guid.NewGuid(), InkKind.Pen, 0x123456, 2, points)!.Color);
    }
}
