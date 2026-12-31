using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Anchor.App.Controls;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.Windows.Tests;

/// <summary>Handwriting in the real windows, drawn by simulated fingers, pen and mouse.</summary>
public class InkTests
{
    private const ModifierKeys Ctrl = ModifierKeys.Control;

    private static async Task<(NoteViewModel, InkSurface)> Open(AppHost app, InputMode mode, params string[] lines)
    {
        var n = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        for (var i = 0; i < lines.Length; i++) { if (i > 0) await AppHost.Press(Key.Enter); await AppHost.Type(lines[i]); }
        n.SetInput(mode);
        await AppHost.Idle();
        return (n, Page(app, n));
    }

    private static InkSurface Page(AppHost app, NoteViewModel n) => Assert.IsType<InkSurface>(app.WindowOf(n).BodyHost.Content);
    private static string[] Lines(NoteViewModel n) { n.Flush(); return [.. n.Note.Document.Blocks.Select(b => b.Text)]; }
    private static NoteEditor Editor(InkSurface page) => (NoteEditor)((Grid)page.Content).Children.OfType<NoteEditor>().Single();

    /// <summary>Top and bottom of a line of text on the page.</summary>
    private static (double Top, double Bottom) Line(InkSurface page, int i)
    {
        page.UpdateLayout();
        var p = Editor(page).Document.Blocks.OfType<Paragraph>().ElementAt(i);
        return (p.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top, p.ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom);
    }

    private static Point[] Circle(double x, double y, double rx, double ry) => [.. Enumerable.Range(0, 25).Select(i => new Point(x + rx * Math.Cos(i * Math.PI / 12), y + ry * Math.Sin(i * Math.PI / 12)))];

    [Fact]
    public Task A_finger_writes_and_the_ink_is_saved_and_comes_back() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad, "typed text stays");
        await Pointer.Finger(page, new(60, 100), new(200, 160));
        var s = Assert.Single(n.Ink.Strokes);
        Assert.InRange(s.Bounds.Left, 56, 62);
        Assert.InRange(s.Bounds.Bottom, 158, 164);
        Assert.All(s.Points, p => Assert.Equal(InkPoint.NoPressure, p.Pressure));
        Assert.Equal(["typed text stays"], Lines(n));
        await AppHost.Type("x"); // the text is read-only here
        Assert.Equal(["typed text stays"], Lines(n));
        Assert.True(await app.Saved());
        app.Workspace.CloseNote(n);
        Assert.True(await Ui.Until(() => !n.Ink.IsLoaded), "ink of a closed note stays in memory");
        app.Workspace.Open(n);
        await AppHost.Idle();
        Assert.Equal(s.Id, Assert.Single(n.Ink.Strokes).Id);
        Assert.Equal(InputMode.Notepad, n.Input);
    });

    [Fact]
    public Task Typing_after_a_drawing_goes_on_below_it() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "Operating Systems", "A process has multiple states.");
        await Pointer.Finger(page, Circle(100, 110, 40, 30));
        await Pointer.Finger(page, Circle(220, 120, 40, 40));
        Assert.Equal(2, n.Ink.Count);
        await AppHost.Shot("ink-01-drawing");
        await AppHost.Type("New");
        await AppHost.Type(" text");
        Assert.Equal(["Operating Systems", "A process has multiple states.", "New text"], Lines(n)); // no blank lines
        var bottom = n.Ink.Strokes.Max(s => s.Bounds.Bottom);
        Assert.InRange(Line(page, 2).Top - bottom, 6, 14);
        await AppHost.Shot("ink-02-typed-below");

        // A second drawing further down works again.
        var y = Line(page, 2).Bottom + 20;
        await Pointer.Finger(page, new(40, y), new(200, y + 50));
        await AppHost.Type("More");
        Assert.Equal(4, Lines(n).Length);
        Assert.InRange(Line(page, 3).Top - (y + 51), 4, 14);

        // Undo goes back in the order things happened.
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal((3, 3), (Lines(n).Length, n.Ink.Count));
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal((3, 2), (Lines(n).Length, n.Ink.Count));
        for (var i = 0; i < 6 && n.Note.Document.Blocks.Length > 2; i++) await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal((2, 2), (Lines(n).Length, n.Ink.Count));
        await AppHost.Press(Key.Z, Ctrl);
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(0, n.Ink.Count);
        for (var i = 0; i < 8; i++) await AppHost.Press(Key.Y, Ctrl);
        Assert.Equal((4, 3), (Lines(n).Length, n.Ink.Count));
    });

    [Fact]
    public Task Marking_text_moves_nothing_and_typing_goes_on_where_it_was() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "first line", "second line here");
        var before = Line(page, 1);
        await Pointer.Finger(page, Circle(40, (before.Top + before.Bottom) / 2, 30, 12));
        await Pointer.Finger(page, new(12, before.Bottom + 1), new(110, before.Bottom + 1));
        Assert.Equal(2, n.Ink.Count);
        Assert.All(n.Ink.Strokes, s => Assert.False(s.Anchor.IsDrawing));
        Assert.Equal(before, Line(page, 1));
        await AppHost.Type("!");
        Assert.Equal(["first line", "second line here!"], Lines(n));
        await AppHost.Shot("ink-03-annotated");
    });

    [Fact]
    public Task A_click_in_the_text_wins_over_going_on_below() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "first", "second");
        await Pointer.Finger(page, Circle(150, 130, 40, 30));
        await Pointer.Mouse(page, new Point(200, (Line(page, 0).Top + Line(page, 0).Bottom) / 2));
        await AppHost.Type("!");
        Assert.Equal(["first!", "second"], Lines(n));
        Assert.Equal(1, n.Ink.Count); // the mouse wrote nothing
    });

    private static RadioButton ToolButton(AppHost app, NoteViewModel n, InkTool tool) =>
        ((InkToolbar)app.WindowOf(n).ToolsHost.Content).Children.OfType<StackPanel>().Single().Children.OfType<RadioButton>().Single(b => b.Tag is InkTool t && t == tool);

    [Fact]
    public Task Choosing_the_pen_with_the_mouse_makes_the_mouse_draw_in_Both() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        await Pointer.Mouse(page, new(60, 100), new(200, 160));
        Assert.Equal(0, n.Ink.Count); // until then the mouse belongs to the text
        var pen = ToolButton(app, n, InkTool.Pen);
        await Pointer.Mouse(pen, new Point(16, 16)); // it looks chosen already
        await Pointer.Mouse(page, new(60, 100), new(200, 160));
        Assert.Equal(1, n.Ink.Count);
        await AppHost.Type("below");
        Assert.Equal(["text", "below"], Lines(n));
        await Pointer.Mouse(ToolButton(app, n, InkTool.Text), new Point(16, 16)); // the way back to the caret
        await Pointer.Mouse(page, new Point(200, (Line(page, 0).Top + Line(page, 0).Bottom) / 2));
        await AppHost.Type("!");
        Assert.Equal(["text!", "below"], Lines(n));
        Assert.Equal(1, n.Ink.Count);
    });

    [Fact]
    public Task Choosing_the_pen_with_a_finger_leaves_the_mouse_to_the_text() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        await Pointer.Finger(ToolButton(app, n, InkTool.Highlighter), new Point(16, 16));
        Assert.True(await Ui.Until(() => app.Workspace.Settings.Ink.Tool == InkTool.Highlighter), "the tap chose nothing"); // WPF turns a touch into a click a little later
        await Pointer.Mouse(page, new(60, 100), new(200, 160));
        Assert.Equal(0, n.Ink.Count);
    });

    [Fact]
    public Task The_first_tap_after_drawing_or_scrolling_is_not_lost() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, [.. Enumerable.Range(1, 40).Select(i => $"line {i}")]);
        async Task Tap(InkTool tool)
        {
            await Pointer.Finger(ToolButton(app, n, tool), new Point(16, 16));
            Assert.True(await Ui.Until(() => app.Workspace.Settings.Ink.Tool == tool, 1000), $"the tap on {tool} was lost");
        }
        await Pointer.Finger(page, new(60, 100), new(200, 160));
        await Tap(InkTool.Highlighter);
        await Pointer.Fingers(page, [[new(100, 200), new(100, 100)], [new(180, 200), new(180, 100)]]);
        await Tap(InkTool.Eraser);
        await Tap(InkTool.Pen);
        await Pointer.Pen(page, 500, false, new(60, 130), new(200, 190));
        await Task.Delay(800); // the pen's palm time
        await Tap(InkTool.Highlighter);
        Assert.Equal(2, n.Ink.Count);
    });

    [Fact]
    public Task A_mouse_that_drew_in_Notepad_goes_on_drawing_in_Both() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        await Pointer.Mouse(page, new(60, 60), new(200, 90));
        n.SetInput(InputMode.Both);
        await AppHost.Idle();
        await Pointer.Mouse(page, new(60, 120), new(200, 160));
        Assert.Equal(2, n.Ink.Count);
        await AppHost.Type("typed");
        Assert.Contains("typed", Lines(n));
    });

    [Fact]
    public Task Two_fingers_scroll_and_leave_no_mark() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, [.. Enumerable.Range(1, 40).Select(i => $"line {i}")]);
        page.ScrollToVerticalOffset(0);
        await AppHost.Idle();
        await Pointer.Fingers(page, [[new(80, 250), new(80, 100)], [new(180, 250), new(180, 100)]]);
        Assert.InRange(page.VerticalOffset, 100, 160);
        Assert.Equal(0, n.Ink.Count);
        await Pointer.Fingers(page, [[new(80, 250), new(80, 150)], [new(180, 250), new(180, 150)]], late: 90);
        Assert.InRange(page.VerticalOffset, 180, 270);
        Assert.Equal(0, n.Ink.Count);
        // Afterwards one finger writes again, at the right place of the scrolled page.
        var top = page.VerticalOffset;
        await Pointer.Finger(page, new(200, 60), new(280, 60));
        Assert.InRange(Assert.Single(n.Ink.Strokes).Bounds.Top - top, 55, 62);
    });

    [Fact]
    public Task A_touch_that_Windows_takes_away_is_kept_only_if_it_was_a_stroke() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        for (var i = 0; i < 3; i++)
        {
            await Pointer.Fingers(page, [[new(80, 100), new(84, 102)]], cancel: true);
            if (n.Ink.Count == 0) break;
            n.Undo(); // about one time in 50 Windows reports an ordinary lift, and then it is a dot like any other
            Assert.True(i < 2, "touches that were taken away are kept");
        }
        Assert.Equal(0, n.Ink.Count);
        await Pointer.Fingers(page, [[new(40, 100), new(290, 100), new(40, 160), new(290, 200)]], cancel: true);
        Assert.Equal(1, n.Ink.Count);
        await Pointer.Finger(page, new(60, 60), new(120, 60)); // nothing is stuck
        Assert.Equal(2, n.Ink.Count);
        await Pointer.Finger(page, new Point(200, 60)); // a dot
        Assert.Equal(3, n.Ink.Count);
    });

    [Fact]
    public Task A_pen_gives_pressure_erases_with_its_other_end_and_makes_the_hand_harmless() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        await Pointer.Pen(page, 820, false, new(60, 60), new(220, 60));
        Assert.InRange(Assert.Single(n.Ink.Strokes).Points[5].Pressure, 0.75f, 0.85f);
        await Pointer.Finger(page, new(60, 200), new(200, 200)); // the hand that holds the pen
        Assert.Equal(1, n.Ink.Count);
        await Pointer.Pen(page, 500, true, new(140, 30), new(140, 90));
        Assert.Equal(2, n.Ink.Count); // cut in two
        await Task.Delay(800);
        await Pointer.Finger(page, new(60, 200), new(200, 200)); // the pen is gone: a finger again
        Assert.Equal(3, n.Ink.Count);
    });

    private static void Use(AppHost app, Func<InkSettings, InkSettings> change) => app.Workspace.Settings.UpdateTools(change);

    [Fact]
    public Task Switching_modes_keeps_everything_and_a_plain_note_has_no_page() => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        await AppHost.Type("hello world");
        var w = app.WindowOf(n);
        Assert.IsType<NoteEditor>(w.BodyHost.Content);
        AppHost.Click(w.MoreButton);
        await AppHost.Shot("ink-04-menu");
        AppHost.OpenSubmenu("Input mode");
        await AppHost.Shot("ink-04b-submenu");
        await AppHost.Choose("Input mode", "Both");
        Assert.Equal(InputMode.Both, n.Input);
        await AppHost.Type("!"); // the caret stayed where it was, and so did the keyboard
        Assert.Equal(["hello world!"], Lines(n));
        await AppHost.Press(Key.Left);
        AppHost.Click(w.MoreButton);
        await AppHost.Choose("Input mode", "Note");
        Assert.IsType<NoteEditor>(w.BodyHost.Content); // without ink the page is gone again
        await AppHost.Type("?");
        Assert.Equal(["hello world?!"], Lines(n));

        AppHost.Click(w.MoreButton);
        await AppHost.Choose("Input mode", "Notepad");
        await Pointer.Mouse(Page(app, n), new(50, 100), new(200, 150));
        var ink = n.Ink;
        Assert.Equal(1, ink.Count);
        AppHost.Click(w.MoreButton);
        await AppHost.Choose("Input mode", "Note");
        Assert.Same(ink, n.Ink);
        Assert.Null(w.ToolsHost.Content);
        await Pointer.Finger(Page(app, n), new(50, 200), new(200, 200)); // shown, but nothing is drawn any more
        Assert.Equal(1, n.Ink.Count);
        await Pointer.Mouse(Page(app, n), new Point(280, 12));
        await AppHost.Type("*");
        Assert.Equal(["hello world?!*"], Lines(n));
        await AppHost.Shot("ink-05-note-mode");
        for (var i = 0; i < 12; i++) n.SetInput((InputMode)(i % 3));
        Assert.Equal((1, "hello world?!*"), (n.Ink.Count, Lines(n)[0]));
    });

    [Fact]
    public Task Mouse_tools_work_without_touching_the_text() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad, "some text");
        var text = n.Note.Document;
        await Pointer.Mouse(page, new(40, 100), new(240, 100));
        await Pointer.Mouse(page, new(40, 140), new(240, 140));

        Use(app, t => t with { Tool = InkTool.Eraser, EraseStrokes = true });
        await Pointer.Mouse(page, new(100, 90), new(100, 110));
        Assert.Equal(1, n.Ink.Count);
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(2, n.Ink.Count);
        Use(app, t => t with { EraseStrokes = false });
        await Pointer.Mouse(page, new(100, 80), new(100, 160), new(180, 160), new(180, 80)); // one gesture through both, twice
        Assert.Equal(6, n.Ink.Count);
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(2, n.Ink.Count);

        Use(app, t => t with { Tool = InkTool.Lasso });
        await Pointer.Mouse(page, new(20, 80), new(280, 80), new(280, 118), new(20, 118), new(20, 82));
        Assert.True(page.HasSelection);
        await AppHost.Shot("ink-06-selected");
        await Pointer.Mouse(page, new(140, 100), new(140, 200));
        Assert.InRange(n.Ink.Strokes[0].Bounds.Top, 196, 202); // moved, and still the lowest in the stack
        Assert.InRange(n.Ink.Strokes[1].Bounds.Top, 136, 142);
        await Pointer.Mouse(page, new(244, 206), new(144, 206)); // by its corner
        Assert.InRange(n.Ink.Strokes[0].Bounds.Right, 120, 170);
        Assert.InRange(n.Ink.Strokes[0].Bounds.Left, 36, 44);
        await AppHost.Press(Key.D, Ctrl);
        Assert.Equal(3, n.Ink.Count);
        Assert.Single(app.Workspace.Notes); // the ink was duplicated, not the note
        await AppHost.Press(Key.Delete);
        Assert.Equal(2, n.Ink.Count);
        await AppHost.Press(Key.A, Ctrl);
        await AppHost.Press(Key.Delete);
        Assert.Equal(0, n.Ink.Count);
        for (var i = 0; i < 5; i++) await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(2, n.Ink.Count);

        Use(app, t => t with { Tool = InkTool.Line });
        await Pointer.Mouse(page, new(40, 60), new(200, 63));
        Assert.Equal(2, n.Ink.Strokes[^1].Points.Length);
        Assert.Equal(n.Ink.Strokes[^1].Points[0].Y, n.Ink.Strokes[^1].Points[1].Y); // nearly level is level
        Assert.Equal(text, n.Note.Document);
    });

    [Fact]
    public Task Ink_follows_its_text_and_drawings_push_text_apart() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "alpha beta gamma", "delta");
        var y = Line(page, 0);
        await Pointer.Finger(page, Circle(62, (y.Top + y.Bottom) / 2, 18, 9)); // "beta"
        await Pointer.Finger(page, Circle(150, 130, 60, 30)); // below everything
        await AppHost.Type("after");
        var drawing = n.Ink.Strokes[1].Bounds;

        // A line typed at the top moves the text, the mark on it and the drawing below it together.
        await Pointer.Mouse(page, new Point(12, (y.Top + y.Bottom) / 2));
        await AppHost.Press(Key.Home);
        await AppHost.Type("new");
        await AppHost.Press(Key.Enter);
        Assert.Equal(["new", "alpha beta gamma", "delta", "after"], Lines(n));
        page.UpdateLayout();
        var down = Line(page, 1).Top - y.Top;
        Assert.True(down > 10);
        foreach (var s in n.Ink.Strokes) Assert.Equal(down, Shift(page, s).Y, 1.0);
        Assert.InRange(Line(page, 3).Top - (drawing.Bottom + down), 6, 14);
        await AppHost.Shot("ink-07-followed");

        // A narrow window wraps the text; ink is neither stretched nor left behind.
        var w = app.WindowOf(n);
        w.Width = 220;
        await AppHost.Idle();
        Assert.Equal(drawing, n.Ink.Strokes[1].Bounds);
        Assert.True(Line(page, 3).Top >= drawing.Bottom + Shift(page, n.Ink.Strokes[1]).Y);
        Assert.True(page.ScrollableWidth > 0 || drawing.Right < page.ViewportWidth); // nothing is out of reach
        n.ChangeFontSize(6);
        await AppHost.Idle();
        Assert.True(Line(page, 3).Top >= drawing.Bottom + Shift(page, n.Ink.Strokes[1]).Y);
        await AppHost.Shot("ink-08-narrow");

        // Erasing the drawing gives its space back.
        n.EditInk(n.Ink.With(n.Ink.Strokes.RemoveAt(1)));
        await AppHost.Idle();
        Assert.InRange(Line(page, 3).Top - Line(page, 2).Bottom, -1, 1);
    });

    private static Vector Shift(InkSurface page, InkStroke s) => page.ShiftOf(s)!.Value;

    [Fact]
    public Task Checklists_and_ink_live_together() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "milk", "bread", "eggs");
        var y = Line(page, 1);
        await Pointer.Finger(page, new(12, y.Bottom + 1), new(50, y.Bottom + 1)); // underlines "bread"
        await Pointer.Finger(page, Circle(150, 200, 60, 30));
        await AppHost.Press(Key.L, Ctrl | ModifierKeys.Shift);
        Assert.True(n.IsChecklist);
        Assert.Same(page, app.WindowOf(n).BodyHost.Content);
        Assert.Equal(2, n.Ink.Count);
        await AppHost.Shot("ink-09-checklist");

        // A finger across a checkbox writes and does not tick it; the mouse ticks it.
        await Pointer.Finger(page, new(16, 16), new(100, 30));
        Assert.Equal((3, 0), (n.Ink.Count, n.Note.Document.Progress.Done));
        await Pointer.Mouse(page, new Point(24, 16));
        Assert.Equal(1, n.Note.Document.Progress.Done);

        // What is written on a task moves and hides with it; the drawing below stays.
        var bread = n.Ink.Strokes.Single(s => s.Anchor.Block == n.Tasks[1].Id && !s.Anchor.IsDrawing);
        var before = Shift(page, bread).Y;
        n.MoveTask(n.Tasks[1].Id, 2);
        await AppHost.Idle();
        Assert.True(Shift(page, bread).Y > before + 15);
        n.SetDone(n.Tasks[2].Id, true);
        n.ToggleHideCompleted();
        await AppHost.Idle();
        Assert.Equal(3, n.Ink.Count);
        Assert.Null(page.ShiftOf(n.Ink.Strokes.Single(s => s.Anchor == bread.Anchor)));
        n.ToggleHideCompleted();
        await AppHost.Idle();
        n.RemoveTask(n.Tasks[2].Id);
        await AppHost.Idle();
        Assert.Equal(3, n.Ink.Count); // deleting a task deletes no ink

        // Typing after a drawing makes a new task below it.
        await Pointer.Finger(page, new(60, 260), new(200, 268));
        await AppHost.Type("jam");
        n.Flush();
        Assert.Equal("jam", n.Tasks[^1].Block.Text);
        await AppHost.Shot("ink-10-checklist-below");
        await AppHost.Press(Key.L, Ctrl | ModifierKeys.Shift);
        Assert.Equal(4, n.Ink.Count);
    });

    [Fact]
    public Task Copied_ink_can_be_pasted_into_another_note_and_as_a_picture() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        await Pointer.Mouse(page, new(40, 100), new(200, 180));
        await AppHost.Press(Key.A, Ctrl);
        var old = new DataObject(); // whatever the user had copied is given back afterwards
        if (Clipboard.GetDataObject() is { } d) foreach (var f in d.GetFormats(false)) try { if (d.GetData(f, false) is { } x) old.SetData(f, x); } catch (Exception) { } // a format that cannot be read
        try
        {
            await AppHost.Press(Key.C, Ctrl);
            Assert.True(Clipboard.ContainsImage());
            var (other, target) = await Open(app, InputMode.Both, "typed");
            await AppHost.Press(Key.V, Ctrl);
            Assert.Equal(1, other.Ink.Count);
            Assert.NotEqual(n.Ink.Strokes[0].Id, other.Ink.Strokes[0].Id);
            Assert.True(target.HasSelection);
            Clipboard.SetData("Anchor.Ink.1", new MemoryStream([1, 2, 3]));
            await AppHost.Press(Key.V, Ctrl);
            Assert.Equal(1, other.Ink.Count);
            Assert.Contains("damaged", other.Notice!.Text);
        }
        finally { if (old.GetFormats().Length == 0) Clipboard.Clear(); else Clipboard.SetDataObject(old, true); }
    });

    [Fact]
    public Task A_whole_note_becomes_a_picture_a_PDF_or_Markdown() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, [.. Enumerable.Range(1, 60).Select(i => $"line {i} of a long note")]);
        n.Title = "Process states";
        n.SetPaper(new() { Style = PaperStyle.Grid });
        await Pointer.Finger(page, Circle(200, 200, 60, 40));
        await AppHost.Type("The end");
        n.Flush();
        await AppHost.Shot("ink-11-long");
        var seen = n.Note;
        string At(string f) => Path.Combine(app.Folder, f);
        Assert.Equal(1, app.Workspace.Write(n.Note, ExportKind.Png, At("a.png"), true));
        var size = BitmapFrame.Create(new Uri(At("a.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.True(size.PixelHeight > 2 * page.ExtentHeight * 0.7 && size.PixelWidth > 600, $"{size.PixelWidth} x {size.PixelHeight}");
        app.Workspace.Write(n.Note, ExportKind.Pdf, At("a.pdf"), false);
        Assert.StartsWith("%PDF-1.4", File.ReadAllText(At("a.pdf")));
        Assert.Equal(2, app.Workspace.Write(n.Note, ExportKind.Markdown, At("a.md"), true)); // a.png exists, so the picture gets another name
        Assert.Contains("![Handwriting](<a (2).png>)", File.ReadAllText(At("a.md")));
        Assert.Same(seen, n.Note);
        if (AppHost.ShotFolder is { } shots) foreach (var f in new[] { "a.png", "a.pdf" }) File.Copy(At(f), Path.Combine(shots, "export-" + f), true);
    });

    [Fact]
    public Task The_ruler_makes_straight_lines_and_is_never_part_of_the_note() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        page.ShowRuler(true);
        await AppHost.Idle();
        await AppHost.Shot("ink-12-ruler");
        var middle = page.ViewportHeight / 2;
        await Pointer.Mouse(page, new(60, middle - 32), new(120, middle - 60), new(220, middle - 40)); // starts at its upper edge, then strays
        var line = Assert.Single(n.Ink.Strokes);
        Assert.Equal(line.Points[0].Y, line.Points[^1].Y);
        await Pointer.Mouse(page, new(60, middle), new(60, middle + 60)); // taken by its body, it moves
        Assert.Equal(1, n.Ink.Count);
        await Pointer.Fingers(page, [[new(60, middle + 60), new(75, middle + 20)], [new(240, middle + 60), new(225, middle + 100)]]);
        await AppHost.Shot("ink-13-ruler-turned");
        Assert.Equal(1, n.Ink.Count);
        page.ShowRuler(false);
        Assert.False(page.RulerShown);
    });

    [Fact]
    public Task Locked_pinned_and_dressed_up_notes_can_be_written_on() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        var w = app.WindowOf(n);
        n.Update(n.Note with { Pin = n.Note.Pin with { Locked = true } });
        var place = (w.Left, w.Top, w.Width, w.Height);
        var count = 0;
        foreach (var look in new[] { new NoteAppearance { Color = NoteColor.Sand }, new() { Compact = true }, new() { Frosted = true, Opacity = 0.8 }, new() { Opacity = 0.6, Color = NoteColor.Sky } })
        {
            n.SetAppearance(look);
            await AppHost.Idle();
            await Pointer.Finger(page, new(60, 100 + 30 * count), new(200, 100 + 30 * count));
            Assert.Equal(++count, n.Ink.Count);
            await AppHost.Shot($"ink-14-{count}");
        }
        Assert.Equal(place, (w.Left, w.Top, w.Width, w.Height));
        n.SetAppearance(new());
        foreach (var pin in new[] { "Keep always on top", "Pin to desktop" })
        {
            await AppHost.Press(Key.P, Ctrl);
            await AppHost.Choose(pin);
            w.Reveal(true);
            await Task.Delay(300); // the menu fades out over the note
            await Pointer.Finger(page, new(60, 60), new(200, 60));
            Assert.True(++count == n.Ink.Count, $"{pin}: {n.Ink.Count} strokes, note is {n.Note.Pin.Mode}, page {page.VerticalOffset}, same page {page == app.WindowOf(n).BodyHost.Content}, last {n.Ink.Strokes[^1].Bounds}");
        }
    });

    [Fact]
    public Task Closing_right_after_a_stroke_keeps_it_and_ink_alone_is_a_note() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad);
        await Pointer.Finger(page, new(60, 100), new(200, 160));
        app.Workspace.CloseNote(n);
        Assert.True(await app.Saved());
        Assert.Equal("Handwritten note", n.DisplayTitle);
        Assert.Equal(1, app.Store.LoadInk(n.Id).Count);
        app.Workspace.Duplicate(n);
        var copy = app.Workspace.Notes[^1];
        await AppHost.Idle();
        Assert.Equal(1, copy.Ink.Count);
        copy.EditInk(copy.Ink.With([]));
        Assert.True(await app.Saved());
        Assert.Equal((1, 0), (app.Store.LoadInk(n.Id).Count, app.Store.LoadInk(copy.Id).Count));
    });

    [Fact]
    public Task The_toolbar_fits_a_small_window_and_its_panels_open() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        var w = app.WindowOf(n);
        var bar = (InkToolbar)w.ToolsHost.Content;
        w.Width = 220;
        w.Height = 200;
        await AppHost.Idle();
        await AppHost.Shot("ink-15-small");
        var buttons = bar.Children.OfType<StackPanel>().Single().Children.OfType<Control>().ToList();
        Assert.All(buttons.Where(b => b.IsVisible), b => Assert.True(b.TranslatePoint(new(b.ActualWidth, 0), bar).X <= bar.ActualWidth - InkToolbar.Button + 0.5));
        AppHost.Click(bar.Children.OfType<Button>().Single());
        await AppHost.Shot("ink-16-more");
        await AppHost.Choose("Paper", "Ruled with margin");
        Assert.Equal(PaperStyle.Margin, n.Note.Paper.Style);
        w.Width = 460;
        w.Height = 420;
        await AppHost.Idle();
        AppHost.Click(buttons.OfType<Button>().First());
        await Task.Delay(200);
        await AppHost.Shot("ink-17-colours");
        await Pointer.Mouse(page, new Point(100, 100)); // closes the panel
        AppHost.Click(w.MoreButton);
        await AppHost.Choose("Input mode", "Note");
        Assert.Null(w.ToolsHost.Content);
    });

    [Fact]
    public Task Each_note_keeps_its_own_mode_across_a_restart_and_only_new_notes_take_the_default() => TwoRuns(async app =>
    {
        var plain = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        await AppHost.Type("plain");
        app.Workspace.Settings.Update(s => s with { Ink = s.Ink with { DefaultMode = InputMode.Both, DefaultPaper = new() { Style = PaperStyle.Dotted } } });
        var both = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        await Pointer.Finger(Page(app, both), new(60, 100), new(200, 160));
        await AppHost.Type("both");
        var pad = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        await AppHost.Type("pad");
        pad.SetInput(InputMode.Notepad);
        Assert.Equal((InputMode.Note, PaperStyle.Blank), (plain.Input, plain.Note.Paper.Style));
        Assert.Equal((InputMode.Both, PaperStyle.Dotted), (both.Input, both.Note.Paper.Style));
    }, async app =>
    {
        await AppHost.Idle();
        NoteViewModel Of(string text) => app.Workspace.Notes.Single(n => n.Note.Document.Blocks.Any(b => b.Text == text));
        Assert.Equal((InputMode.Note, InputMode.Both, InputMode.Notepad), (Of("plain").Input, Of("both").Input, Of("pad").Input));
        app.Workspace.Open(Of("both"));
        await AppHost.Idle();
        Assert.Equal(1, Of("both").Ink.Count);
        Assert.Equal(PaperStyle.Dotted, Of("both").Note.Paper.Style);
    });

    private static async Task TwoRuns(Func<AppHost, Task> first, Func<AppHost, Task> second)
    {
        var folder = Directory.CreateTempSubdirectory("anchor-test-").FullName;
        try { await AppHost.Run(first, folder); await AppHost.Run(second, folder); }
        finally { Directory.Delete(folder, true); }
    }

    [Theory, InlineData(true), InlineData(false)]
    public Task A_finger_that_may_not_draw_scrolls(bool penOnly) => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad, [.. Enumerable.Range(1, 40).Select(i => $"line {i}")]);
        app.Workspace.Settings.Update(s => s with { Ink = s.Ink with { PenOnly = penOnly, FingerDraws = penOnly } });
        page.ScrollToVerticalOffset(0);
        await AppHost.Idle();
        await Pointer.Finger(page, new(100, 250), new(100, 100));
        Assert.InRange(page.VerticalOffset, 100, 170);
        Assert.Equal(0, n.Ink.Count);
        await Pointer.Pen(page, 500, false, new(60, 60), new(200, 60));
        Assert.Equal(1, n.Ink.Count);
    });

    [Fact]
    public Task Zoom_scales_the_view_and_never_the_ink() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text", "more");
        await Pointer.Finger(page, new(40, 100), new(140, 100));
        var ink = n.Ink;
        page.SetZoom(2);
        await AppHost.Idle();
        Assert.Same(ink, n.Ink);
        await AppHost.Shot("ink-18-zoomed");
        await Pointer.Finger(page, new(80, 240), new(280, 240)); // half as long on the page
        Assert.Equal((240 + page.VerticalOffset) / 2, n.Ink.Strokes[1].Bounds.CenterY, 1.5);
        Assert.Equal((80 + page.HorizontalOffset) / 2 - 1, n.Ink.Strokes[1].Bounds.Left, 1.5);
        Assert.Equal(102, n.Ink.Strokes[1].Bounds.Right - n.Ink.Strokes[1].Bounds.Left, 1.5);
        Assert.Equal(n.Ink.Strokes[0].Size, n.Ink.Strokes[1].Size);
        page.SetZoom(1);
        await AppHost.Idle();
        app.Workspace.Settings.Update(s => s with { Ink = s.Ink with { PinchZoom = true } });
        await Pointer.Fingers(page, [[new(140, 200), new(60, 200)], [new(180, 200), new(260, 200)]]);
        Assert.InRange(page.Zoom, 2, 4.1);
        Assert.Equal(2, n.Ink.Count);
    });

    [Fact]
    public Task Drawing_at_the_end_of_a_note_does_not_make_the_page_jump() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Notepad, [.. Enumerable.Range(1, 40).Select(i => $"line {i}")]);
        for (var i = 0; i < 30; i++) { page.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent }); await AppHost.Idle(); }
        var top = page.VerticalOffset;
        Assert.Equal(page.ScrollableHeight, top, 1.0);
        await Pointer.Finger(page, new(60, 280), new(200, 285));
        await Pointer.Finger(page, new(60, 295), new(200, 300));
        Assert.True(page.ScrollableHeight > top + 5, "the page did not grow");
        Assert.Equal(top, page.VerticalOffset, 1.0);
        Assert.Equal(2, n.Ink.Count);
    });

    [Fact]
    public Task Typing_during_a_stroke_loses_neither() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "a", "b");
        var stroke = Pointer.Finger(page, [.. Enumerable.Range(0, 40).Select(i => new Point(40 + 6 * i, 140 + 20 * (i % 2)))]);
        for (var i = 0; i < 12; i++) { await AppHost.Type("x"); await Task.Delay(20); }
        await stroke;
        Assert.Equal(1, n.Ink.Count);
        Assert.Equal(12, string.Concat(Lines(n)).Count(c => c == 'x'));
        Assert.True(await app.Saved());
        var stored = app.Store.LoadNotes().Single();
        Assert.Equal(n.Note.Document.Blocks.Select(b => b.Text), stored.Document.Blocks.Select(b => b.Text));
        Assert.Equal(1, app.Store.LoadInk(n.Id).Count);
    });

    [Fact]
    public Task Without_automatic_continuation_typing_stays_at_the_caret() => AppHost.Run(async app =>
    {
        app.Workspace.Settings.Update(s => s with { Ink = s.Ink with { ContinueBelow = false } });
        var (n, page) = await Open(app, InputMode.Both, "first", "second");
        await Pointer.Finger(page, Circle(150, 130, 40, 30));
        await AppHost.Type("!");
        Assert.Equal(["first", "second!"], Lines(n));
    });

    [Fact]
    public Task Clearing_ink_asks_first_and_can_be_undone() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        await Pointer.Finger(page, Circle(150, 130, 40, 30));
        AppHost.Click(((InkToolbar)app.WindowOf(n).ToolsHost.Content).Children.OfType<Button>().Single());
        await AppHost.Idle();
        await AppHost.During<DialogWindow>(() => AppHost.Choose("Clear"), async d => { await AppHost.Shot("ink-19-clear"); await AppHost.Press(Key.Escape); });
        Assert.Equal(1, n.Ink.Count);
        page.ClearInk();
        Assert.Equal((0, "text"), (n.Ink.Count, Lines(n)[0]));
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(1, n.Ink.Count);
    });

    [Theory, InlineData(ThemeChoice.Light), InlineData(ThemeChoice.Dark)]
    public Task Every_drawing_tool_looks_right_in(ThemeChoice theme) => AppHost.Run(async app =>
    {
        app.Workspace.Settings.Update(s => s with { Theme = theme });
        var (n, page) = await Open(app, InputMode.Both, "Highlighted words stay readable", "and a pen line crosses them", "Pencil is lighter than the pen");
        n.SetAppearance(new() { Color = NoteColor.Sand });
        await AppHost.Idle();
        async Task Stroke(Func<InkSettings, InkSettings> change, params Point[] path) { Use(app, change); Use(app, t => t with { MouseDraws = true }); await Pointer.Mouse(page, path); }
        var y = (Line(page, 0).Top + Line(page, 0).Bottom) / 2;
        await Stroke(t => t with { Tool = InkTool.Highlighter }, new(14, y), new(110, y));
        await Stroke(t => t, new(80, y), new(200, y)); // overlap
        await Stroke(t => t with { Tool = InkTool.Pen, PenColor = 0xFFD13438, PenSize = 3 }, new(14, 30), new(200, 38));
        await Stroke(t => t with { PenColor = InkSettings.Automatic }, Circle(80, 130, 40, 25));
        await Stroke(t => t with { Tool = InkTool.Pencil, PencilSize = 3 }, Circle(200, 130, 40, 25));
        await Stroke(t => t with { Tool = InkTool.Line, PenSize = 5, PenColor = 0xFF0F6CBD }, new(30, 190), new(250, 210));
        Assert.Equal([InkKind.Highlighter, InkKind.Highlighter, InkKind.Pen, InkKind.Pen, InkKind.Pencil, InkKind.Pen], n.Ink.Strokes.Select(s => s.Kind));
        await AppHost.Shot($"ink-20-{theme}");
        Assert.True(await app.Saved());
        Assert.Equal(n.Ink.Strokes.Select(s => s.Color), app.Store.LoadInk(n.Id).Strokes.Select(s => s.Color));
        var before = n.Ink.Strokes.Select(s => s.Color).ToArray();
        Assert.Equal(InkSettings.Automatic, before[3]); // follows the text, so it is readable in the other theme too
        Assert.True(((InkToolbar)app.WindowOf(n).ToolsHost.Content).Children.OfType<StackPanel>().Single().Children.OfType<RadioButton>().Single(b => b.IsChecked == true).IsVisible, "the tool in use is hidden");
        app.Workspace.Settings.Update(s => s with { Theme = theme == ThemeChoice.Light ? ThemeChoice.Dark : ThemeChoice.Light });
        Assert.Equal(before, n.Ink.Strokes.Select(s => s.Color));
        var settings = new SettingsWindow(app.Workspace, app.Paths, app.Backups, _ => true, true);
        settings.Show();
        settings.ShowTab("Handwriting");
        await AppHost.Shot($"ink-21-settings-{theme}");
        settings.Close();
    });

    [Fact]
    public Task Handwriting_that_cannot_be_read_is_not_drawn_over_and_comes_back_later() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        await Pointer.Finger(page, new(60, 100), new(200, 100));
        Assert.Equal(1, n.Ink.Count);
        async Task Reopen(string sql)
        {
            app.Workspace.CloseNote(n);
            Assert.True(await app.Saved());
            Assert.True(await Ui.Until(() => !n.Ink.IsLoaded), "the ink of a closed note stayed in memory");
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={app.Paths.Database};Pooling=False")) { c.Open(); using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery(); }
            app.Workspace.Open(n);
            await AppHost.Idle();
        }
        await Pointer.Finger(page, new(20, Line(page, 0).Top + 8), new(60, Line(page, 0).Top + 8)); // and a mark on the word
        Assert.Equal([true, false], n.Ink.Strokes.Select(s => s.Anchor.IsDrawing));
        await Reopen("ALTER TABLE InkStrokes RENAME TO Away");
        Assert.True(n.Notice is { IsError: true });
        await Pointer.Finger(Page(app, n), new(60, 140), new(200, 140));
        await AppHost.Press(Key.V, Ctrl);
        Editor(Page(app, n)).Focus();
        await AppHost.Type("more ");
        n.Flush();
        Assert.Contains("more", string.Join("", Lines(n)));
        n.Edit(NoteDocument.FromText("the line that the ink was on\nis gone")); // nobody could tell the ink
        Assert.False(n.Ink.IsLoaded);
        await Reopen("ALTER TABLE Away RENAME TO InkStrokes");
        Assert.True(n.Ink.IsLoaded);
        Assert.Equal(2, n.Ink.Count);
        Assert.All(n.Ink.Strokes, s => Assert.Equal(new Vector(), Page(app, n).ShiftOf(s))); // so it stays where it was drawn
        n.ToggleChecklist();
        await AppHost.Idle();
        Assert.All(n.Ink.Strokes, s => Assert.Equal(new Vector(), Page(app, n).ShiftOf(s)));
    });

    [Fact]
    public Task Only_a_hidden_task_hides_its_marks() => AppHost.Run(async app =>
    {
        var (n, page) = await Open(app, InputMode.Both, "above", "", "marked", "below");
        await Pointer.Finger(page, new(20, Line(page, 2).Top + 8), new(60, Line(page, 2).Top + 8));
        n.ToggleChecklist();
        await AppHost.Idle();
        var task = n.Ink.Strokes.Single().Anchor.Block;
        n.Edit(n.Note.Document.SetDone(task, true));
        n.ToggleHideCompleted();
        await AppHost.Idle();
        Assert.Null(Page(app, n).ShiftOf(n.Ink.Strokes.Single()));
        n.ToggleHideCompleted();
        await AppHost.Idle();
        Assert.NotNull(Page(app, n).ShiftOf(n.Ink.Strokes.Single()));
        n.Edit(new NoteDocument([.. n.Note.Document.Blocks.Where(b => b.Id != task)])); // the line above it is a blank one, which a checklist does not show
        await AppHost.Idle();
        Assert.True(n.Note.Document.Blocks.Single(b => b.Id == n.Ink.Strokes.Single().Anchor.Block).Spacer);
        Assert.NotNull(Page(app, n).ShiftOf(n.Ink.Strokes.Single()));
    });

    [Fact]
    public Task Exporting_all_notes_never_writes_one_picture_over_another() => AppHost.Run(async app =>
    {
        var line = new InkStroke(Guid.NewGuid(), InkKind.Pen, 0, 2, [InkPoint.At(20, 40), InkPoint.At(200, 60)]);
        foreach (var lines in new[] { 600, 1 }) // the first needs two pictures, and the second has the same name
        {
            var n = app.Workspace.Create(NoteKind.Text);
            n.Title = "a";
            n.Edit(NoteDocument.FromText(string.Join('\n', Enumerable.Range(0, lines).Select(i => $"line {i}"))));
            n.EditInk(n.Ink.Add([line.Changed()]));
            await AppHost.Idle();
        }
        var folder = Path.Combine(app.Folder, "all");
        Assert.Equal(2, app.Workspace.WriteAll(folder, markdown: false));
        Assert.Equal(2, Directory.GetFiles(folder, "*.txt").Length);
        Assert.Equal(3, Directory.GetFiles(folder, "*.png").Length);
    });

    [Fact]
    public Task Writing_on_a_note_attached_to_a_window_leaves_the_windows_as_they_are() => AppHost.Run(async app =>
    {
        using var peer = new Peer("Ink target");
        using var other = new Peer("Uninvolved");
        Assert.True(await peer.Ready && await other.Ready);
        await peer.Front();
        await DrawWhileAttached(app, peer.Handle, "Ink target");
    });

    /// <summary>Attaches a note to a window, writes on it with a finger, a pen and the mouse, and checks that nothing changes places.</summary>
    internal static async Task DrawWhileAttached(AppHost app, nint target, string name)
    {
        var (n, page) = await Open(app, InputMode.Both, "text");
        var w = app.WindowOf(n);
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        await AppHost.Press(Key.P, Ctrl);
        await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async picker =>
        {
            picker.Windows.SelectedItem = picker.Windows.Items.Cast<WindowPickerWindow.Entry>().Single(e => e.Target.Handle == target);
            AppHost.Click(picker.PinButton);
            await AppHost.Idle();
        });
        await Task.Delay(400);
        Assert.Equal(PinMode.Window, n.Note.Pin.Mode);
        Win.GetWindowRect(h, out var place);
        void Unchanged(string after)
        {
            Assert.True(n.Note.Pin.Mode == PinMode.Window && Win.IsWindowVisible(h), $"{name}, {after}: the note let go or is hidden");
            Assert.True(Win.Z(h) < Win.Z(target), $"{name}, {after}: the note is behind its window");
            Win.GetWindowRect(h, out var now);
            Assert.True(now.Equals(place), $"{name}, {after}: the note moved");
        }
        Use(app, t => t with { MouseDraws = true });
        for (var round = 0; round < 3; round++)
        {
            var y = 60 + 60 * round;
            await Pointer.Finger(page, new(60, y), new(200, y));
            Unchanged("finger");
            await Pointer.Pen(page, 500, false, new(60, y + 15), new(200, y + 15));
            Unchanged("pen");
            await Task.Delay(200);
            await Pointer.Mouse(page, new(60, y + 30), new(200, y + 30));
            Unchanged("mouse");
            await Task.Delay(300); // the pen's palm time
        }
        Assert.Equal(9, n.Ink.Count);
        await AppHost.Type("below");
        Assert.Equal(["text", "below"], Lines(n));
        Unchanged("typing");
    }
}
