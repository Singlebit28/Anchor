using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Anchor.App.Controls;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;

namespace Anchor.Windows.Tests;

/// <summary>The app as the user meets it: real windows, simulated keys, a real database in a temporary folder.</summary>
public class AppTests
{
    private const ModifierKeys Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift, Alt = ModifierKeys.Alt;

    private static async Task<NoteViewModel> NoteWith(AppHost app, params string[] lines)
    {
        var n = app.Workspace.Create(NoteKind.Text);
        await AppHost.Idle();
        for (var i = 0; i < lines.Length; i++) { if (i > 0) await AppHost.Press(Key.Enter); await AppHost.Type(lines[i]); }
        n.Flush();
        return n;
    }

    private static string[] Lines(NoteViewModel n) { n.Flush(); return [.. n.Note.Document.Blocks.Select(b => b.Text)]; }
    private static string[] Tasks(NoteViewModel n) { n.Flush(); return [.. n.Tasks.Select(t => (t.IsDone ? "x " : "  ") + t.Block.Text)]; }

    [Fact]
    public Task A_new_note_takes_typing_at_once_and_saves_by_itself() => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create();
        await AppHost.Idle();
        await AppHost.Type("Hello नमस्ते 👋");
        // No Ctrl+S and no flush: autosave alone must reach the file within the promised second or so.
        Assert.True(await Ui.Until(() => app.Store.LoadNotes().Any(x => x.Id == n.Id && x.Document.Blocks[0].Text == "Hello नमस्ते 👋"), 2500), "autosave did not reach the file");
    });

    [Theory, InlineData(NoteKind.Text), InlineData(NoteKind.Checklist)]
    public Task Closed_notes_are_released(NoteKind kind) => AppHost.Run(async app =>
    {
        var windows = new List<WeakReference>();
        for (var i = 0; i < 6; i++)
        {
            var n = app.Workspace.Create(kind);
            await AppHost.Idle();
            await AppHost.Type("x");
            await Task.Delay(50); // closed in the same instant, a checklist can be held by an automation tool that is still reading it
            windows.Add(new WeakReference(app.WindowOf(n)));
            app.Workspace.CloseNote(n);
            await AppHost.Idle();
        }
        // WPF itself keeps a closed document for about two seconds. The last window may stay as the one that had the focus.
        Assert.True(await Ui.Until(() => { GC.Collect(); GC.WaitForPendingFinalizers(); return windows.Count(w => w.IsAlive) <= 1; }, 8000), $"{windows.Count(w => w.IsAlive)} of {windows.Count} closed windows are still in memory");
    });

    [Fact]
    public Task Typing_keeps_each_line_and_its_formatting() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "one", "two");
        var ids = n.Note.Document.Blocks.Select(b => b.Id).ToArray();
        Assert.Equal(2, ids.Distinct().Count());
        await AppHost.Press(Key.Home, Shift);
        await AppHost.Press(Key.B, Ctrl);
        await AppHost.Press(Key.U, Ctrl);
        n.Flush();
        Assert.Equal(TextStyle.Bold | TextStyle.Underline, Assert.Single(n.Note.Document.Blocks[1].Runs).Style);
        await AppHost.Press(Key.Home);
        await AppHost.Press(Key.Back); // join the two lines
        Assert.Equal(["onetwo"], Lines(n));
        Assert.Equal(ids[0], n.Note.Document.Blocks[0].Id);
        Assert.Equal(new FormatRun(3, 3, TextStyle.Bold | TextStyle.Underline), Assert.Single(n.Note.Document.Blocks[0].Runs));
        await AppHost.Press(Key.Enter, Shift);
        Assert.Equal(["one", "two"], Lines(n));
    });

    [Fact]
    public Task Undo_and_redo_cross_a_mode_change() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "milk", "", "eggs");
        await AppHost.Press(Key.L, Ctrl | Shift);
        Assert.Equal(["  milk", "  eggs"], Tasks(n));
        n.SetDone(n.Tasks[0].Id, true);
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(["  milk", "  eggs"], Tasks(n));
        await AppHost.Press(Key.Z, Ctrl);
        Assert.False(n.IsChecklist);
        Assert.IsType<NoteEditor>(app.WindowOf(n).BodyHost.Content);
        Assert.Equal(["milk", "", "eggs"], Lines(n));
        await AppHost.Press(Key.Y, Ctrl);
        await AppHost.Press(Key.Y, Ctrl);
        Assert.Equal(["x milk", "  eggs"], Tasks(n));
        await AppHost.Press(Key.L, Ctrl | Shift);
        Assert.Equal(["milk", "", "eggs"], Lines(n));
        Assert.True(n.Note.Document.Blocks[0].Done); // remembered while shown as text
        await AppHost.Type("!");
        await AppHost.Press(Key.L, Ctrl | Shift);
        Assert.True(n.Tasks[0].IsDone);
    });

    [Fact]
    public Task Checklist_keys_do_what_a_list_should() => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create(NoteKind.Checklist);
        await AppHost.Idle();
        await AppHost.Type("same");
        await AppHost.Press(Key.Enter);
        await AppHost.Type("same");
        await AppHost.Press(Key.Enter);
        await AppHost.Type("last");
        Assert.Equal(["  same", "  same", "  last"], Tasks(n));
        await AppHost.Press(Key.Enter, Ctrl); // done
        Assert.Equal(["  same", "  same", "x last"], Tasks(n));
        await AppHost.Press(Key.Up, Alt);
        await AppHost.Press(Key.Up, Alt);
        Assert.Equal(["x last", "  same", "  same"], Tasks(n));
        await AppHost.Press(Key.End);
        await AppHost.Press(Key.Down);
        await AppHost.Type("!");
        Assert.Equal(["x last", "  same!", "  same"], Tasks(n));
        await AppHost.Press(Key.Home);
        await AppHost.Press(Key.Back); // joins with the task above, caret at the join
        await AppHost.Type("+");
        Assert.Equal(["x last+same!", "  same"], Tasks(n));
        await AppHost.Press(Key.End);
        await AppHost.Press(Key.Delete); // pulls the next task up
        Assert.Equal(["x last+same!same"], Tasks(n));
        for (var i = 0; i < 3; i++) await AppHost.Press(Key.Z, Ctrl); // the join, the "+", the first join
        Assert.Equal(["x last", "  same!", "  same"], Tasks(n));
        Assert.Equal("1/3 completed", n.ProgressText);
        n.ToggleHideCompleted();
        Assert.Equal(["  same!", "  same"], Tasks(n));
        n.ToggleHideCompleted();
        n.ClearCompleted();
        Assert.Equal(["  same!", "  same"], Tasks(n));
        n.Notice!.Action!();
        Assert.Equal(["x last", "  same!", "  same"], Tasks(n));
    });

    [Theory]
    [InlineData(@"{\rtf1{\pict 89")]
    [InlineData(@"{\rtf1{\pict\pngblip\picw10\pich10 8950")]
    public Task Broken_rich_text_is_pasted_as_plain_text(string rtf) => Ui.Run(() =>
    {
        var data = new DataObject();
        data.SetData(DataFormats.Rtf, rtf);
        data.SetData(DataFormats.UnicodeText, "plain");
        Assert.Equal("plain", Assert.Single(BlockText.FromClipboard(data)!).Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Pasting_keeps_bold_but_not_fonts() => AppHost.Run(async app =>
    {
        // Built by hand so the test never touches the user's clipboard.
        var source = new FlowDocument(new Paragraph(new Run("plain ")) { FontFamily = new("Courier New") });
        ((Paragraph)source.Blocks.FirstBlock).Inlines.Add(new Bold(new Run("bold")) { FontSize = 40 });
        source.Blocks.Add(new Paragraph(new Run("second")));
        using var rtf = new MemoryStream();
        new TextRange(source.ContentStart, source.ContentEnd).Save(rtf, DataFormats.Rtf);
        var data = new DataObject();
        data.SetData(DataFormats.Rtf, System.Text.Encoding.ASCII.GetString(rtf.ToArray()));
        data.SetData(DataFormats.UnicodeText, "plain bold\r\nsecond");
        var blocks = BlockText.FromClipboard(data)!;
        Assert.Equal(["plain bold", "second"], blocks.Select(b => b.Text));
        Assert.Equal(new FormatRun(6, 4, TextStyle.Bold), Assert.Single(blocks[0].Runs));

        var n = await NoteWith(app, "startend");
        for (var i = 0; i < 3; i++) await AppHost.Press(Key.Left);
        var editor = (NoteEditor)app.WindowOf(n).BodyHost.Content;
        Raise(editor, blocks);
        Assert.Equal(["startplain bold", "secondend"], Lines(n));
        await AppHost.Press(Key.Z, Ctrl);
        Assert.Equal(["startend"], Lines(n));

        static void Raise(NoteTextBox box, IReadOnlyList<DocumentBlock> b) =>
            ((Action<IReadOnlyList<DocumentBlock>>)typeof(NoteTextBox).GetField("PasteRequested", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(box)!)(b);
    });

    [Fact]
    public Task Find_steps_through_matches() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "tea and TEA", "coffee", "tea");
        var w = app.WindowOf(n);
        await AppHost.Press(Key.F, Ctrl);
        await AppHost.Type("tea");
        Assert.Equal("1 of 3", w.FindCount.Text);
        await AppHost.Press(Key.Enter);
        Assert.Equal("2 of 3", w.FindCount.Text);
        Assert.Equal("TEA", ((NoteEditor)w.BodyHost.Content).Selection.Text);
        await AppHost.Press(Key.Enter, Shift);
        await AppHost.Press(Key.Enter, Shift);
        Assert.Equal("3 of 3", w.FindCount.Text);
        await AppHost.Press(Key.Escape);
        Assert.Equal(Visibility.Collapsed, w.FindBar.Visibility);
        await AppHost.Type("green "); // the caret waits at the match
        Assert.Equal("green tea", Lines(n)[2]);
    });

    [Fact]
    public Task Closing_keeps_a_note_and_only_blank_untouched_ones_vanish() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "keep me");
        n.SetAppearance(n.Appearance with { Color = NoteColor.Rose, FontSize = 18 });
        await AppHost.Press(Key.W, Ctrl);
        Assert.Empty(app.Windows);
        app.Workspace.CloseNote(app.Workspace.Create());
        Assert.True(await Ui.Until(() => app.Workspace.Notes.Count == 1));
        var emptied = await NoteWith(app, "x");
        await AppHost.Press(Key.Back);
        app.Workspace.CloseNote(emptied); // was written in, so it is the user's to delete
        Assert.True(await app.Saved());
        var stored = app.Store.LoadNotes();
        Assert.Equal(2, stored.Count);
        var kept = stored.Single(x => x.Id == n.Id);
        Assert.Equal(("keep me", false, NoteColor.Rose, 18.0), (kept.Document.Blocks[0].Text, kept.IsOpen, kept.Appearance.Color, kept.Appearance.FontSize));
        app.Workspace.Open(n);
        await AppHost.Idle();
        await AppHost.Press(Key.End, Ctrl);
        await AppHost.Type("!");
        Assert.Equal(["keep me!"], Lines(n));
    });

    [Fact]
    public Task Trash_recover_duplicate_and_delete() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "original");
        await AppHost.Press(Key.D, Ctrl);
        var copy = app.Workspace.Notes.Single(x => x != n);
        copy.Edit(NoteDocument.FromText("changed"));
        Assert.Equal(["original"], Lines(n));
        app.Workspace.Trash(n);
        Assert.Single(app.Windows);
        Assert.True(n.IsDeleted);
        app.Workspace.Recover(n);
        app.Workspace.Open(n);
        Assert.Equal(2, app.Windows.Count());
        app.Workspace.Trash(n);
        Assert.True(await app.Workspace.Forget([n]));
        Assert.True(await app.Saved());
        Assert.Equal(copy.Id, Assert.Single(app.Store.LoadNotes()).Id);
    });

    [Fact]
    public async Task Notes_come_back_as_they_were_after_a_restart()
    {
        var folder = Path.Combine(Path.GetTempPath(), "anchor-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Win.RECT before = default, topBefore = default;
            await AppHost.Run(async app =>
            {
                app.Workspace.Settings.Update(s => s with { Theme = ThemeChoice.Dark });
                var n = await NoteWith(app, "buy paint", "call Asha");
                n.Title = "House";
                await AppHost.Press(Key.L, Ctrl | Shift);
                n.SetDone(n.Tasks[0].Id, true);
                var h = new System.Windows.Interop.WindowInteropHelper(app.WindowOf(n)).Handle;
                Win.SendMessageW(h, 0x0231, 0, 0); // as if dragged: WM_ENTERSIZEMOVE, move, WM_EXITSIZEMOVE
                Win.SetWindowPos(h, 0, 300, 220, 500, 430, 0x14);
                Win.SendMessageW(h, 0x0232, 0, 0);
                Win.GetWindowRect(h, out before);
                var top = await NoteWith(app, "on top");
                await AppHost.Press(Key.P, Ctrl);
                await AppHost.Choose("Keep always on top");
                Win.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(app.WindowOf(top)).Handle, out topBefore);
            }, folder);
            await AppHost.Run(async app =>
            {
                app.Workspace.OpenPrevious();
                await AppHost.Idle();
                Assert.Equal(2, app.Windows.Count());
                var n = app.Workspace.Notes.Single(x => x.Title == "House");
                Assert.Equal(["x buy paint", "  call Asha"], Tasks(n));
                Win.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(app.WindowOf(n)).Handle, out var after);
                Assert.Equal(before, after);
                var top = app.Workspace.Notes.Single(x => x.Title == "");
                Assert.Equal(PinMode.AlwaysOnTop, top.PinMode);
                var h = new System.Windows.Interop.WindowInteropHelper(app.WindowOf(top)).Handle;
                Assert.Equal(8, Win.GetWindowLongPtrW(h, -20) & 8);
                Win.GetWindowRect(h, out var topAfter);
                Assert.Equal(topBefore, topAfter);
                Assert.Equal(ThemeChoice.Dark, app.Workspace.Settings.Current.Theme);
            }, folder);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public Task Pin_menu_drives_every_mode_and_the_note_survives_its_window() => AppHost.Run(async app =>
    {
        using var peer = new Peer("menu target");
        Assert.True(await peer.Ready);
        var n = await NoteWith(app, "stay with it");
        var w = app.WindowOf(n);
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        async Task Pin(string item) { AppHost.Click(w.PinButton); await AppHost.Choose(item); }

        await Pin("Keep always on top");
        Assert.Equal(PinMode.AlwaysOnTop, n.PinMode);
        await Pin("Pin to desktop");
        Assert.Equal(PinMode.Desktop, n.PinMode);
        Assert.Equal(0x80, Win.GetWindowLongPtrW(h, -20) & 0x80); // no taskbar button
        AppHost.Click(w.PinButton);
        await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async picker =>
        {
            picker.Windows.SelectedItem = picker.Windows.Items.Cast<WindowPickerWindow.Entry>().Single(e => e.Target.Handle == peer.Handle);
            AppHost.Click(picker.PinButton);
            await AppHost.Idle();
        });
        Assert.Equal(PinMode.Window, n.PinMode);
        Win.GetWindowRect(h, out var a);
        Win.GetWindowRect(peer.Handle, out var t);
        peer.Do($"move {t.L + 60} {t.T + 40} {t.R - t.L} {t.B - t.T}");
        Assert.True(await Ui.Until(() => { Win.GetWindowRect(h, out var b); return b.L == a.L + 60 && b.T == a.T + 40; }), "the note did not follow");
        peer.Do("close");
        Assert.True(await Ui.Until(() => n.PinMode == PinMode.Floating), "the note was not released");
        Assert.Contains("closed", n.Notice!.Text);
        Assert.True(Win.IsWindowVisible(h));
        Assert.Equal(["stay with it"], Lines(n));
        await Pin("Lock position");
        Assert.True(n.IsLocked);
        w.Activate();
        w.TitleBox.Focus();
        await AppHost.Type("Locked, still editable");
        Assert.Equal("Locked, still editable", n.Title);
    });

    [Fact]
    public Task Appearance_shortcuts_and_transparency() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "look");
        var h = new System.Windows.Interop.WindowInteropHelper(app.WindowOf(n)).Handle;
        await AppHost.Press(Key.OemPlus, Ctrl);
        await AppHost.Press(Key.OemPlus, Ctrl);
        Assert.Equal(16, n.FontSize);
        await AppHost.Press(Key.OemMinus, Ctrl);
        Assert.Equal(15, n.FontSize);
        await AppHost.Press(Key.D0, Ctrl);
        Assert.Equal(14, n.FontSize);
        n.SetAppearance(n.Appearance with { Opacity = 0.7 });
        Assert.Equal(0x80000, Win.GetWindowLongPtrW(h, -20) & 0x80000);
        n.SetAppearance(n.Appearance with { Frosted = true });
        n.SetAppearance(n.Appearance with { Frosted = false, Opacity = 1 });
        Assert.Equal(0, Win.GetWindowLongPtrW(h, -20) & 0x80000);
        Assert.Equal(0x80000, Win.GetWindowLongPtrW(h, -16) & 0x80000); // system menu is back
        await AppHost.Type(" ok");
        Assert.Equal(["look ok"], Lines(n));
    });

    [Fact]
    public Task Manager_finds_and_opens_notes() => AppHost.Run(async app =>
    {
        var a = await NoteWith(app, "Groceries", "mango");
        var b = await NoteWith(app, "Homework");
        app.Workspace.CloseNote(a);
        app.Workspace.CloseNote(b);
        app.Workspace.ShowManager();
        await AppHost.Idle();
        var m = Application.Current.Windows.OfType<NotesManagerWindow>().Single();
        Assert.Equal(["Homework", "Groceries"], m.List.Items.Cast<NotesManagerWindow.Row>().Select(r => r.Title));
        await AppHost.Type("MANGO");
        Assert.True(await Ui.Until(() => m.List.Items.Count == 1));
        await AppHost.Press(Key.Enter);
        Assert.Equal(a, Assert.Single(app.Windows).Note);
    });

    [Fact]
    public Task The_mouse_moves_resizes_and_reorders_and_a_lock_stops_the_first_two() => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create(NoteKind.Checklist);
        n.Edit(NoteDocument.FromText("a\nb\nc").ForChecklist());
        await AppHost.Idle();
        var w = app.WindowOf(n);
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        (double, double) At(FrameworkElement e, double x, double y) { var p = e.PointToScreen(new Point(x, y)); return (p.X, p.Y); }
        Win.RECT Now() { Win.GetWindowRect(h, out var r); return r; }

        var r0 = Now();
        var grab = At(w.Header, w.Header.ActualWidth / 2, 12);
        await Win.Drag(h, grab, (grab.Item1 - 80, grab.Item2 + 50));
        var r1 = Now();
        Assert.Equal((r0.L - 80, r0.T + 50, r0.R - r0.L), (r1.L, r1.T, r1.R - r1.L));
        await Win.Drag(h, (r1.R - 3, r1.B - 3), (r1.R - 43, r1.B - 63));
        var r2 = Now();
        Assert.Equal((r1.L, r1.T, r1.R - 40, r1.B - 60), (r2.L, r2.T, r2.R, r2.B));
        Assert.Equal((r2.R - r2.L) / System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX, n.Note.Placements[PinMode.Floating].Width, 1); // remembered

        n.Update(n.Note with { Pin = n.Note.Pin with { Locked = true } });
        await AppHost.Idle();
        grab = At(w.Header, w.Header.ActualWidth / 2, 12);
        await Win.Drag(h, grab, (grab.Item1 + 60, grab.Item2 + 60));
        await Win.Drag(h, (r2.R - 3, r2.B - 3), (r2.R + 40, r2.B + 40));
        Assert.Equal(r2, Now());

        var list = ((ChecklistView)w.BodyHost.Content).List;
        FrameworkElement Row(int i) => (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(i);
        await Win.Drag(h, At(Row(0), 7, Row(0).ActualHeight / 2), At(Row(2), 7, Row(2).ActualHeight - 3));
        Assert.Equal(["  b", "  c", "  a"], Tasks(n));
        await Win.Drag(h, At(Row(2), 7, Row(2).ActualHeight / 2), At(Row(0), 7, 3));
        Assert.Equal(["  a", "  b", "  c"], Tasks(n));
    });

    [Fact]
    public Task Notes_the_user_asks_for_come_into_view() => AppHost.Run(async app =>
    {
        using var target = new Peer("Covered"); using var cover = new Peer("Cover");
        Assert.True(await target.Ready && await cover.Ready);
        target.Do("move 200 120 900 650"); cover.Do("move 0 0 1900 1150");
        var n = await NoteWith(app, "find me");
        var w = app.WindowOf(n);
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        Task<bool> InFront(params nint[] stack) => Ui.Until(() => stack.Append(cover.Handle).Select(Win.Z).ToArray() is var z && z.SequenceEqual(z.Order()) && Win.IsWindowVisible(h));
        async Task Cover() { await Win.EarnFocusRights(); await cover.Front(); Assert.True(await Ui.Until(() => Win.Z(cover.Handle) < Win.Z(h) || !Win.IsWindowVisible(h))); }
        async Task PinTo(nint window)
        {
            AppHost.Click(w.PinButton);
            await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async picker =>
            {
                picker.Windows.SelectedItem = picker.Windows.Items.Cast<WindowPickerWindow.Entry>().Single(e => e.Target.Handle == window);
                AppHost.Click(picker.PinButton);
                await AppHost.Idle();
            });
        }

        await Cover();
        Assert.True(app.Workspace.ShowAll());
        Assert.True(await InFront(h), "Show open notes");
        Assert.Equal(0, Win.GetWindowLongPtrW(h, -20) & 8); // in front once, not always on top

        AppHost.Click(w.PinButton); await AppHost.Choose("Pin to desktop");
        await Cover();
        app.Workspace.Locate(n);
        Assert.True(await InFront(h), "a covered desktop note");
        await Task.Delay(700); // the pinning service looks again for half a second
        Assert.True(await InFront(h), "a desktop note must stay until another program is used");
        await Cover(); // and then it is behind the others again

        AppHost.Click(w.PinButton); await AppHost.Choose("Unpin");
        await Cover();
        app.Workspace.Locate(n);
        await PinTo(target.Handle);
        Assert.True(await InFront(h, target.Handle), "pinned to a covered window");

        target.Do("min");
        Assert.True(await Ui.Until(() => !Win.IsWindowVisible(h)), "a minimized window hides its note");
        Assert.False(app.Workspace.ShowAll()); // so the app shows the list of notes instead
        Assert.False(Win.IsWindowVisible(h));
        await Win.EarnFocusRights();
        app.Workspace.Locate(n);
        Assert.True(await InFront(h, target.Handle), "Bring to front opens the minimized window");

        app.Workspace.Settings.Update(s => s with { DefaultPinMode = PinMode.Desktop });
        await Cover();
        var made = new System.Windows.Interop.WindowInteropHelper(app.WindowOf(app.Workspace.Create())).Handle;
        await Task.Delay(700);
        Assert.True(Win.Z(made) < Win.Z(cover.Handle), "a new desktop note");
    });

    [Fact]
    public Task Small_things_behave_as_expected() => AppHost.Run(async app =>
    {
        var n = await NoteWith(app, "x");
        var w = app.WindowOf(n);
        foreach (var mode in new[] { "Keep always on top", "Pin to desktop" })
        {
            AppHost.Click(w.PinButton); await AppHost.Choose(mode);
            Assert.NotEqual(PinMode.Floating, n.PinMode);
            AppHost.Click(w.PinButton); await AppHost.Choose(mode);
            Assert.Equal(PinMode.Floating, n.PinMode);
        }

        w.Activate();
        await AppHost.Press(Key.S, Ctrl);
        Assert.True(await Ui.Until(() => n.Notice?.Text == "Saved."));
        Assert.True(await Ui.Until(() => n.Notice is null, 6000), "“Saved.” must go away");

        app.Workspace.ShowManager();
        var list = Application.Current.Windows.OfType<NotesManagerWindow>().Single();
        list.Activate(); list.SearchBox.Focus();
        list.SearchBox.Text = "x";
        await AppHost.Press(Key.Escape);
        Assert.True(list.IsVisible && list.SearchBox.Text.Length == 0, "the first Esc clears the search");
        await AppHost.Press(Key.Escape);
        Assert.False(list.IsVisible);
    });

    [Fact]
    public Task A_long_title_moves_the_note_and_a_held_task_scrolls_the_list() => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create(NoteKind.Checklist);
        n.Edit(NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, 60))).ForChecklist());
        n.Title = "A fairly long title that a person could easily type for a note";
        await AppHost.Idle();
        var w = app.WindowOf(n);
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        (int, int) Corner() { Win.GetWindowRect(h, out var r); return (r.L, r.T); }
        (double, double) On(FrameworkElement e, double x, double y) { var p = e.PointToScreen(new Point(x, y)); return (p.X, p.Y); }

        var (x, y) = Corner();
        var grab = On(w.TitleBox, 60, 12);
        await Win.Drag(h, grab, (grab.Item1 - 90, grab.Item2 + 60));
        Assert.Equal((x - 90, y + 60), Corner());
        Assert.False(w.TitleBox.IsKeyboardFocused);
        grab = On(w.TitleBox, 60, 12);
        await Win.Drag(h, grab, grab); // a click
        Assert.True(w.TitleBox.IsKeyboardFocused);
        Assert.InRange(w.TitleBox.CaretIndex, 1, 30);
        Assert.Equal((x - 90, y + 60), Corner());

        n.Update(n.Note with { Pin = n.Note.Pin with { Locked = true } });
        await AppHost.Idle();
        ((ChecklistView)w.BodyHost.Content).List.Focus();
        await Win.Drag(h, grab, (grab.Item1 + 60, grab.Item2 + 60));
        Assert.Equal((x - 90, y + 60), Corner());

        var list = ((ChecklistView)w.BodyHost.Content).List;
        var first = n.Tasks[0].Id;
        var rows = list.ActualHeight / ((FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(0)).ActualHeight; // visible without scrolling
        await Win.Drag(h, On(list, 7, 14), On(list, 7, list.ActualHeight - 3), holdMs: 1200);
        var at = n.Tasks.ToList().FindIndex(t => t.Id == first);
        Assert.True(at > rows + 4, $"the list hardly scrolled: the task is at {at}, and {rows:0} fit");
    });

    [Theory, InlineData(1), InlineData(1.25), InlineData(1.5)]
    public Task Checkboxes_fit_the_text_at_every_size_and_scaling(double scaling) => AppHost.Run(async app =>
    {
        const string wraps = "a long task that has to wrap because it is much wider than the note is";
        var n = await NoteWith(app, "converted", wraps);
        await AppHost.Press(Key.L, Ctrl | Shift);
        var w = app.WindowOf(n);
        AppHost.Click(((ChecklistView)w.BodyHost.Content).AddButton);
        await AppHost.Idle();
        await AppHost.Type("added");
        n.SetDone(n.Tasks[0].Id, true);
        foreach (var size in new[] { 10.0, 14, 16, 24, 32 })
        {
            n.SetAppearance(n.Appearance with { FontSize = size });
            await Check(w, size);
        }
        await AppHost.Press(Key.L, Ctrl | Shift);
        Assert.Equal(["converted", wraps, "added"], Lines(n));
        await AppHost.Press(Key.L, Ctrl | Shift);
        await Check(w, 32);
        app.Workspace.CloseNote(n);
        app.Workspace.Open(n);
        await Check(app.WindowOf(n), 32);

        async Task Check(NoteWindow window, double size)
        {
            System.Windows.Media.VisualTreeHelper.SetRootDpi(window, new DpiScale(scaling, scaling));
            window.Width = window.Width == 340 ? 341 : 340; // a resize, which also lays everything out for the new scaling
            await AppHost.Idle();
            await AppHost.Shot($"checklist-{scaling * 100}-{size}");
            var list = ((ChecklistView)window.BodyHost.Content).List;
            var rows = n.Tasks.Select(t =>
            {
                list.ScrollIntoView(t);
                list.UpdateLayout();
                var row = (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(t);
                var grid = (Grid)System.Windows.Media.VisualTreeHelper.GetChild(System.Windows.Media.VisualTreeHelper.GetChild(row, 0), 0);
                var (box, text) = (grid.Children.OfType<ToggleBox>().Single(), grid.Children.OfType<TaskTextBox>().Single());
                var line = text.Line.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
                line.Offset((Vector)text.TranslatePoint(default, row));
                return (Box: new Rect(box.TranslatePoint(default, row), box.RenderSize), Line: line, row.ActualHeight, Lines: Math.Round((row.ActualHeight - 10) / line.Height));
            }).ToList();
            var where = $"text size {size}, scaling {scaling}";
            foreach (var (box, line, height, _) in rows)
            {
                Assert.True(Math.Abs(box.Width - size * 1.1) <= 0.6 && Math.Abs(box.Width - box.Height) < 0.01, $"the checkbox is {box.Size} at {where}");
                Assert.True(Math.Abs((box.Top + box.Bottom) / 2 - (line.Top + line.Bottom) / 2) <= 1, $"checkbox {box} is not level with the first line {line} at {where}");
                Assert.InRange(line.Left - box.Right, 8, 10);
                Assert.True(height - line.Height * Math.Round((height - 10) / line.Height) <= 14.5, $"a row is {height} high at {where}");
            }
            Assert.True(rows[1].Lines > 1, "the long task did not wrap");
            Assert.All(rows, r => Assert.True(Math.Abs(r.Box.Top - rows[0].Box.Top) < 0.01 && r.Box.Size == rows[0].Box.Size && Math.Abs(r.Line.Left - rows[0].Line.Left) < 0.01, $"rows differ at {where}"));
        }
    });

    [Fact]
    public Task Themes_define_the_same_names_and_stay_readable() => AppHost.Run(_ =>
    {
        ResourceDictionary Load(string name) => new() { Source = new Uri($"pack://application:,,,/Anchor;component/Themes/{name}.xaml") };
        var (light, dark, contrast) = (Load("Light"), Load("Dark"), Load("HighContrast"));
        var names = light.Keys.Cast<string>().Order().ToList();
        Assert.Equal(names, dark.Keys.Cast<string>().Order());
        Assert.Equal(names, contrast.Keys.Cast<string>().Order());
        // In use, high contrast must take the colours Windows has now. A reference that fails to resolve would leave them transparent.
        var merged = Application.Current.Resources.MergedDictionaries;
        merged.Add(contrast);
        try
        {
            System.Windows.Media.Color Now(string key) => ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource(key)).Color;
            Assert.Equal((SystemColors.WindowTextColor, SystemColors.WindowColor, SystemColors.HotTrackColor), (Now("TextPrimary"), Now("Surface"), Now("Accent")));
            Assert.All(names, k => Assert.Equal(255, Now(k).A));
        }
        finally { merged.Remove(contrast); }
        foreach (var theme in new[] { light, dark })
        {
            double L(string key)
            {
                var c = ((System.Windows.Media.SolidColorBrush)theme[key]).Color;
                double F(byte b) { var v = b / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
                return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
            }
            double Ratio(string a, string b) => (Math.Max(L(a), L(b)) + 0.05) / (Math.Min(L(a), L(b)) + 0.05);
            foreach (var surface in names.Where(k => k.StartsWith("Note.")).Append("Background").Append("Surface"))
                foreach (var text in new[] { "TextPrimary", "TextSecondary", "Accent", "Danger" })
                    Assert.True(Ratio(text, surface) >= 4.5, $"{text} on {surface} is {Ratio(text, surface):0.00}");
            foreach (var button in new[] { "Accent", "AccentHover", "AccentPressed" }) Assert.True(Ratio("OnAccent", button) >= 4.5, $"OnAccent on {button} is {Ratio("OnAccent", button):0.00}");
        }
        return Task.CompletedTask;
    });
}
