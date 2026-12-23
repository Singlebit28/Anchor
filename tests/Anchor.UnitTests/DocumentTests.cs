using Anchor.Core.Models;

namespace Anchor.UnitTests;

public class DocumentTests
{
    private static string[] Texts(NoteDocument d) => [.. d.Blocks.Select(b => b.Text)];
    private static string[] TaskTexts(NoteDocument d) => [.. d.Tasks.Select(b => b.Text)];

    [Fact]
    public void Each_non_empty_line_becomes_one_task_and_blank_lines_are_kept_hidden()
    {
        var d = NoteDocument.FromText("Complete DSA assignment\r\n\nFinish docs\n   \nTest prototype").ForChecklist();
        Assert.Equal(["Complete DSA assignment", "Finish docs", "Test prototype"], TaskTexts(d));
        Assert.Equal(5, d.Blocks.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("one")]
    [InlineData("one\n\n\ntwo\n")]
    [InlineData("\n\nleading")]
    [InlineData("same\nsame\nsame")]
    [InlineData("  indented\t\nनमस्ते 👩‍👩‍👧 café ✓\n[ ] literal")]
    public void Repeated_round_trips_change_nothing(string text)
    {
        var start = NoteDocument.FromText(text);
        var d = start;
        for (var i = 0; i < 5; i++) d = d.ForChecklist().ForNote();
        Assert.Equal(text, d.ToPlainText());
        Assert.Equal(start, d);
    }

    [Fact]
    public void Completion_and_formatting_survive_a_round_trip()
    {
        var a = DocumentBlock.New("bold task").WithText("bold task", [new(0, 4, TextStyle.Bold)]);
        var d = new NoteDocument([a, DocumentBlock.New("other")]).ForChecklist().SetDone(a.Id, true).ForNote();
        Assert.DoesNotContain("[", d.ToPlainText());
        d = d.ForChecklist();
        Assert.True(d.Blocks[0].Done);
        Assert.Equal(new FormatRun(0, 4, TextStyle.Bold), Assert.Single(d.Blocks[0].Runs));
    }

    [Fact]
    public void Tasks_with_identical_text_are_independent()
    {
        var d = NoteDocument.FromText("milk\nmilk\nmilk").ForChecklist();
        d = d.SetDone(d.Blocks[1].Id, true);
        Assert.Equal([false, true, false], d.Blocks.Select(b => b.Done));
    }

    [Fact]
    public void Blank_note_offers_one_task_to_type_into()
    {
        Assert.Single(NoteDocument.Empty().ForChecklist().Tasks);
        Assert.Single(NoteDocument.FromText("\n\n").ForChecklist().Tasks);
    }

    [Fact]
    public void Split_keeps_identity_on_the_first_part_and_divides_formatting()
    {
        var b = DocumentBlock.New().WithText("hello world", [new(3, 5, TextStyle.Italic)]) with { Done = true };
        var (d, caret) = new NoteDocument([b]).Split(b.Id, 5);
        Assert.Equal(["hello", " world"], Texts(d));
        Assert.Equal((b.Id, true), (d.Blocks[0].Id, d.Blocks[0].Done));
        Assert.False(d.Blocks[1].Done);
        Assert.Equal(new FormatRun(3, 2, TextStyle.Italic), d.Blocks[0].Runs.Single());
        Assert.Equal(new FormatRun(0, 3, TextStyle.Italic), d.Blocks[1].Runs.Single());
        Assert.Equal(new CaretPosition(d.Blocks[1].Id, 0), caret);
    }

    [Fact]
    public void Split_at_start_inserts_an_empty_task_above_and_text_keeps_its_id()
    {
        var b = DocumentBlock.New("hello") with { Done = true };
        var (d, caret) = new NoteDocument([b]).Split(b.Id, 0);
        Assert.Equal(["", "hello"], Texts(d));
        Assert.Equal((b.Id, true), (d.Blocks[1].Id, d.Blocks[1].Done));
        Assert.Equal(b.Id, caret.BlockId);
    }

    [Fact]
    public void Join_restores_a_split_line()
    {
        var b = DocumentBlock.New().WithText("hello world", [new(3, 5, TextStyle.Bold)]);
        var (split, _) = new NoteDocument([b]).Split(b.Id, 5);
        var (joined, caret) = split.Join(split.Blocks[0].Id, split.Blocks[1].Id);
        Assert.Equal(b, joined.Blocks.Single());
        Assert.Equal(new CaretPosition(b.Id, 5), caret);
    }

    [Fact]
    public void Editor_split_duplicates_are_resolved_in_favour_of_the_text()
    {
        var id = Guid.NewGuid();
        var d = new NoteDocument([new(id, "", true), new(id, "text", true), new(id, "more", true)]);
        Assert.Equal(id, d.Blocks[1].Id);
        Assert.Equal(3, d.Blocks.Select(b => b.Id).Distinct().Count());
        Assert.Equal([false, true, false], d.Blocks.Select(b => b.Done));
    }

    [Fact]
    public void Reordering_moves_tasks_and_leaves_blank_lines_in_place()
    {
        var d = NoteDocument.FromText("a\n\nb\nc").ForChecklist();
        Assert.Equal(["c", "", "a", "b"], Texts(d.MoveTask(d.Blocks[3].Id, 0)));
        Assert.Equal(["b", "", "c", "a"], Texts(d.MoveTask(d.Blocks[0].Id, 99)));
        Assert.Same(d, d.MoveTask(d.Blocks[0].Id, 0));
        Assert.Same(d, d.MoveTask(Guid.NewGuid(), 1));
    }

    [Fact]
    public void Removing_and_clearing_always_leave_a_task()
    {
        var d = NoteDocument.FromText("a\n\nb").ForChecklist();
        Assert.Equal(["b"], TaskTexts(d.Remove(d.Blocks[0].Id)));
        var all = d.SetDone(d.Blocks[0].Id, true).SetDone(d.Blocks[2].Id, true);
        Assert.Equal([""], TaskTexts(all.ClearDone()));
        Assert.Same(d, d.ClearDone());
    }

    [Fact]
    public void Progress_ignores_empty_tasks()
    {
        var d = NoteDocument.FromText("a\nb\nc").ForChecklist();
        d = d.SetDone(d.Blocks[0].Id, true).InsertTaskAfter(null, DocumentBlock.New());
        Assert.Equal((1, 3), d.Progress);
    }

    [Fact]
    public void Paste_joins_the_surrounding_text_and_never_reuses_ids()
    {
        var d = NoteDocument.FromText("hello");
        var source = NoteDocument.FromText("X\nY");
        var (r, caret) = d.InsertBlocks(new(d.Blocks[0].Id, 2), source.Blocks);
        Assert.Equal(["heX", "Yllo"], Texts(r));
        Assert.Equal(d.Blocks[0].Id, r.Blocks[0].Id);
        Assert.Equal(new CaretPosition(r.Blocks[1].Id, 1), caret);
        Assert.DoesNotContain(source.Blocks[1].Id, r.Blocks.Select(b => b.Id));
    }

    [Fact]
    public void Runs_are_clipped_and_merged()
    {
        var runs = DocumentBlock.Normalize([new(4, 10, TextStyle.Bold), new(0, 4, TextStyle.Bold), new(2, 1, TextStyle.None)], 6);
        Assert.Equal(new FormatRun(0, 6, TextStyle.Bold), runs.Single());
    }

    [Fact]
    public void Display_title_prefers_title_then_first_text_and_never_splits_an_emoji()
    {
        var n = new Note { Id = Guid.NewGuid(), Document = NoteDocument.FromText("\n  first line") };
        Assert.Equal("first line", n.DisplayTitle);
        Assert.Equal("T", (n with { Title = "T" }).DisplayTitle);
        Assert.Equal("Empty note", new Note { Id = Guid.NewGuid() }.DisplayTitle);
        var cut = (n with { Title = new string('a', 58) + "😀😀" }).DisplayTitle;
        Assert.False(char.IsHighSurrogate(cut[^2]));
    }

    [Fact]
    public void Appearance_rejects_unusable_values()
    {
        var a = new NoteAppearance { FontSize = 900, Opacity = 0 };
        Assert.Equal((NoteAppearance.MaxFontSize, NoteAppearance.MinOpacity), (a.FontSize, a.Opacity));
        Assert.Equal(1, new NoteAppearance { Opacity = double.NaN }.Opacity);
    }
}
