using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;

namespace Anchor.Windows.Tests;

/// <summary>
/// Goes through features the way a person does, with real mouse and key input on our own windows.
/// Unlike the other tests it notes every result and carries on. Set ANCHOR_FEATURES to a file that receives the list.
/// </summary>
public class FeatureChecks
{
    internal sealed class FeatureAttribute : FactAttribute { public FeatureAttribute() { if (Report is null) Skip = "Set ANCHOR_FEATURES to a report file to run."; } }
    private static string? Report => Environment.GetEnvironmentVariable("ANCHOR_FEATURES");
    private static readonly List<string> Failures = [];

    private static void Check(string what, bool ok, string detail = "")
    {
        File.AppendAllText(Report!, $"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}\n");
        if (!ok) Failures.Add(what);
    }

    private static async Task Try(string area, Func<Task> body)
    {
        try { await body(); } catch (Exception e) { File.AppendAllText(Report!, $"STOP  {area}: {e.GetType().Name} {e.Message.ReplaceLineEndings(" ")}\n"); }
    }

    // ---- Real input, only ever to a window of the given process ----

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type, Align; public int A, B; public uint C, D, E; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32")] private static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] private static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] private static extern nint GetAncestor(nint h, uint f);
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] private static extern bool IsZoomed(nint h);

    private static int Pid(nint h) { GetWindowThreadProcessId(h, out var p); return p; }

    /// <summary>Presses keys together and lets them all go in one step, so none can stay held.</summary>
    private static async Task Keys(params int[] vk)
    {
        Assert.True(Pid(Win.GetForegroundWindow()) == Environment.ProcessId, "a window of ours must be in front before typing");
        var down = vk.Select(k => new INPUT { Type = 1, A = k });
        var up = vk.Reverse().Select(k => new INPUT { Type = 1, A = k, B = 2 });
        var all = down.Concat(up).ToArray();
        SendInput((uint)all.Length, all, Marshal.SizeOf<INPUT>());
        await Task.Delay(60);
        await AppHost.Idle();
    }

    private static async Task Write(string text)
    {
        foreach (var c in text)
        {
            Assert.True(Pid(Win.GetForegroundWindow()) == Environment.ProcessId, "a window of ours must be in front before typing");
            SendInput(2, [new INPUT { Type = 1, A = c << 16, B = 4 }, new INPUT { Type = 1, A = c << 16, B = 6 }], Marshal.SizeOf<INPUT>());
            await Task.Delay(8);
        }
        await Task.Delay(60);
        await AppHost.Idle();
    }

    private static async Task Mouse(nint window, Point at, int clicks = 1, int wheel = 0)
    {
        var p = new POINT { X = (int)at.X, Y = (int)at.Y };
        Assert.True(GetAncestor(WindowFromPoint(p), 2) == window, "something else is in front of the point to click");
        GetCursorPos(out var old);
        SetCursorPos(p.X, p.Y);
        await Task.Delay(60);
        for (var i = 0; i < clicks; i++) SendInput(2, [new INPUT { D = 2 }, new INPUT { D = 4 }], Marshal.SizeOf<INPUT>());
        for (var i = 0; i < Math.Abs(wheel); i++) { SendInput(1, [new INPUT { C = unchecked((uint)(Math.Sign(wheel) * 120)), D = 0x800 }], Marshal.SizeOf<INPUT>()); await Task.Delay(25); }
        await Task.Delay(150);
        SetCursorPos(old.X, old.Y);
        await AppHost.Idle();
    }

    private static nint H(Window w) => new WindowInteropHelper(w).Handle;
    private static Point Center(FrameworkElement e) => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));
    private static Win.RECT Rect(nint h) { Win.GetWindowRect(h, out var r); return r; }
    private static string Text(NoteViewModel n) { n.Flush(); return string.Join("|", n.Note.Document.Blocks.Select(b => b.Text)); }
    private static bool Bold(NoteViewModel n, string word) { n.Flush(); return n.Note.Document.Blocks.Any(b => b.Text.IndexOf(word, StringComparison.Ordinal) is >= 0 and var i && b.Runs.Any(r => r.Style.HasFlag(TextStyle.Bold) && r.Start <= i && r.Start + r.Length >= i + word.Length)); }

    private static async Task<(NoteViewModel, NoteWindow, nint)> Note(AppHost app, NoteKind kind = NoteKind.Text, int x = 260, int y = 160)
    {
        var n = app.Workspace.Create(kind);
        await AppHost.Idle();
        var w = app.WindowOf(n);
        var h = H(w);
        Win.SendMessageW(h, 0x0231, 0, 0); Win.SetWindowPos(h, 0, x, y, 0, 0, 0x15); Win.SendMessageW(h, 0x0232, 0, 0);
        await AppHost.Idle();
        return (n, w, h);
    }

    private const int CtrlKey = 0x11, ShiftKey = 0x10, AltKey = 0x12;

    [Feature]
    public Task A_Editing() => AppHost.Run(async app =>
    {
        await Try("typing", async () =>
        {
            var (n, w, h) = await Note(app);
            await Write("hello world");
            Check("Typing with the real keyboard", Text(n) == "hello world", Text(n));
            await Keys(CtrlKey, ShiftKey, 0x25);
            await Mouse(h, Center((FrameworkElement)w.FormatBar.Children[0]));
            Check("Bold button formats the selected word", Bold(n, "world"));
            await Keys(CtrlKey, 'Z');
            Check("Undo takes the bold away", !Bold(n, "world") && Text(n) == "hello world", Text(n));
            await Keys(CtrlKey, 'Y');
            Check("Redo brings it back", Bold(n, "world"));
            (n, w, h) = await Note(app);
            await Write("first "); await Keys(CtrlKey, 'B');
            await Write("loud");
            await Keys(CtrlKey, 'B');
            await Write("soft");
            Check("Ctrl+B with nothing selected makes what you type next bold", Bold(n, "loud") && !Bold(n, "soft"), Text(n));
            await Keys(CtrlKey, 'S');
            Check("Ctrl+S confirms", n.Notice?.Text == "Saved.", n.Notice?.Text ?? "none");
            await Task.Delay(6000);
            Check("The 'Saved.' message goes away by itself within 6 s", n.Notice is null);
            n.Notice = null;
            var size = n.FontSize;
            await Keys(CtrlKey, 0xBB); await Keys(CtrlKey, 0xBB);
            Check("Ctrl+Plus enlarges", n.FontSize == size + 2, $"{size} to {n.FontSize}");
            await Keys(CtrlKey, 0xBD); await Keys(CtrlKey, '0');
            Check("Ctrl+0 resets", n.FontSize == size);
        });
        await Try("many lines", async () =>
        {
            var (n, w, h) = await Note(app);
            n.Edit(NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, 80).Select(i => "line " + i))));
            await AppHost.Idle();
            var e = (App.Controls.NoteEditor)w.BodyHost.Content;
            e.ScrollToHome(); await AppHost.Idle();
            await Mouse(h, Center(e), clicks: 0, wheel: -3);
            Check("Mouse wheel scrolls a text note", e.VerticalOffset > 0, $"{e.VerticalOffset}");
        });
        await Try("clipboard", async () =>
        {
            var keep = new DataObject();
            var had = false;
            try
            {
                if (Clipboard.GetDataObject() is { } old) foreach (var f in old.GetFormats(false)) try { if (old.GetData(f, false) is { } d) { keep.SetData(f, d); had = true; } } catch (Exception) { }
                var (n, _, _) = await Note(app);
                await Write("copy me");
                await Keys(CtrlKey, 'A'); await Keys(CtrlKey, 'C'); await Keys(0x23); await Keys(0x0D); await Keys(CtrlKey, 'V');
                Check("Copy and paste", Text(n) == "copy me|copy me", Text(n));
                await Keys(CtrlKey, 'A'); await Keys(CtrlKey, 'X');
                Check("Select all and cut", Text(n) == "", Text(n));
                await Keys(CtrlKey, 'V');
                Check("Paste after cutting", Text(n) == "copy me|copy me", Text(n));
                await Keys(CtrlKey, 'Z');
                Check("Undo a paste", Text(n) == "", Text(n));
                var (c, _, _) = await Note(app, NoteKind.Checklist);
                await Keys(CtrlKey, 'V');
                c.Flush();
                Check("Pasting two lines into a checklist makes two tasks", c.Tasks.Count == 2, Text(c));
            }
            finally { if (had) Clipboard.SetDataObject(keep, true); else Clipboard.Clear(); }
        });
        await Try("emoji", async () =>
        {
            var (n, _, _) = await Note(app);
            await Write("नमस्ते 👋🏽 é");
            await Keys(0x08); await Keys(0x08); await Keys(0x08);
            Check("One Backspace removes one whole emoji", Text(n) == "नमस्ते ", Text(n));
        });
    });

    [Feature]
    public Task B_Window_and_title() => AppHost.Run(async app =>
    {
        await Try("title", async () =>
        {
            var (n, w, h) = await Note(app);
            await Mouse(h, Center(w.TitleBox));
            await Write("My title");
            await Keys(0x0D);
            await Write("body");
            Check("Click the title, type, press Enter, carry on in the text", n.Title == "My title" && Text(n) == "body", $"{n.Title} / {Text(n)}");
            var free = w.Header.ActualWidth - w.TitleBox.TranslatePoint(new Point(w.TitleBox.ActualWidth, 0), w.Header).X - 110;
            n.Title = "A fairly long title that a person could easily type for a note";
            await AppHost.Idle();
            var r = Rect(h);
            var grab = w.TitleBox.PointToScreen(new Point(60, 12));
            await Win.Drag(h, (grab.X, grab.Y), (grab.X + 90, grab.Y + 60));
            var moved = Rect(h);
            Check("A note with a long title can be dragged by its title", moved.L == r.L + 90 && moved.T == r.T + 60, $"moved {moved.L - r.L},{moved.T - r.T}; the title covers {w.TitleBox.ActualWidth:0} of {w.Header.ActualWidth:0} units");
        });
        foreach (var locked in new[] { false, true })
            await Try("double-click, locked " + locked, async () =>
            {
                var (n, w, h) = await Note(app);
                if (locked) n.Update(n.Note with { Pin = n.Note.Pin with { Locked = true } });
                await AppHost.Idle();
                var r = Rect(h);
                await Mouse(h, w.Header.PointToScreen(new Point(w.Header.ActualWidth / 2, 14)), clicks: 2);
                await Task.Delay(400);
                var big = IsZoomed(h);
                Check(locked ? "Double-clicking the header of a locked note leaves it in place" : "Double-clicking the header does not blow the note up to full screen", !big, big ? $"it became {Rect(h).R - Rect(h).L} x {Rect(h).B - Rect(h).T}" : "");
                if (!big) return;
                await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Pin to desktop");
                await Task.Delay(200);
                var after = Rect(h);
                Check($"Pinning such a note to the desktop gives it back its size (locked {locked})", after.R - after.L <= r.R - r.L + 2, $"{after.R - after.L} x {after.B - after.T}");
            });
        await Try("Alt+F4", async () =>
        {
            var (n, _, _) = await Note(app);
            await Write("keep"); await Keys(AltKey, 0x73);
            Check("Alt+F4 closes one note and keeps it", !app.Workspace.IsOpen(n) && app.Workspace.Notes.Contains(n));
        });
        await Try("minimize", async () =>
        {
            var (n, w, h) = await Note(app);
            await Write("x");
            w.WindowState = WindowState.Minimized; await Task.Delay(300);
            app.Workspace.Locate(n); await Task.Delay(300);
            Check("A minimized note comes back from the list", w.WindowState == WindowState.Normal && Win.IsWindowVisible(h));
        });
        await Try("duplicate and trash", async () =>
        {
            var (n, _, _) = await Note(app);
            await Write("twin"); n.SetAppearance(n.Appearance with { Color = NoteColor.Rose, FontSize = 18 });
            var before = app.Workspace.Notes.Count;
            await Keys(CtrlKey, 'D');
            var copy = app.Workspace.Notes.Last();
            Check("Ctrl+D copies text and look", app.Workspace.Notes.Count == before + 1 && Text(copy) == "twin" && copy.Appearance == n.Appearance);
            Check("Closing with Ctrl+W", await Closed(copy));
            async Task<bool> Closed(NoteViewModel c) { await Keys(CtrlKey, 'W'); return !app.Workspace.IsOpen(c); }
        });
    });

    [Feature]
    public Task C_Checklist() => AppHost.Run(async app =>
    {
        await Try("list", async () =>
        {
            var (n, w, h) = await Note(app, NoteKind.Checklist);
            await Write("one"); await Keys(0x0D); await Write("two"); await Keys(0x0D); await Write("three");
            Check("Type tasks with Enter between them", Text(n) == "one|two|three", Text(n));
            var list = ((ChecklistView)w.BodyHost.Content).List;
            T Part<T>(int row) where T : FrameworkElement => Descendants(list.ItemContainerGenerator.ContainerFromIndex(row)!).OfType<T>().First();
            await Mouse(h, Center(Part<App.Controls.ToggleBox>(1)));
            Check("Click a box to finish a task", n.Tasks[1].IsDone && n.ProgressText == "1/3 completed", n.ProgressText);
            await Mouse(h, Center(Part<App.Controls.ToggleBox>(1)));
            Check("Click it again to restore the task", !n.Tasks[1].IsDone);
            await Mouse(h, Center(Descendants(list.ItemContainerGenerator.ContainerFromIndex(0)!).OfType<Button>().Last(b => b.Name == "Remove")));
            Check("The x on a row removes that task", Text(n) == "two|three", Text(n));
            await Keys(CtrlKey, 'Z');
            Check("Undo brings the task back", Text(n) == "one|two|three", Text(n));
            await Mouse(h, Center(((ChecklistView)w.BodyHost.Content).AddButton));
            await Write("four");
            Check("Add task, then type at once", Text(n) == "one|two|three|four", Text(n));
        });
        await Try("long list", async () =>
        {
            var (n, w, h) = await Note(app, NoteKind.Checklist);
            n.Edit(NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, 60).Select(i => "task " + i))).ForChecklist());
            await AppHost.Idle();
            var view = (ChecklistView)w.BodyHost.Content;
            var scroll = Descendants(view.List).OfType<ScrollViewer>().First();
            scroll.ScrollToTop(); await AppHost.Idle();
            await Mouse(h, Center(view.List), clicks: 0, wheel: -3);
            Check("Mouse wheel scrolls a long checklist while over the text", scroll.VerticalOffset > 0, $"{scroll.VerticalOffset:0}");
            scroll.ScrollToTop(); await AppHost.Idle();
            var from = view.List.PointToScreen(new Point(7, 14)); var to = view.List.PointToScreen(new Point(7, view.List.ActualHeight - 3));
            await Win.Drag(h, (from.X, from.Y), (to.X, to.Y));
            Check("Drag a task down a long list", n.Tasks[0].Block.Text == "task 2" && n.Tasks.Take(20).Any(t => t.Block.Text == "task 1"), n.Tasks[0].Block.Text);
            scroll.ScrollToTop(); await AppHost.Idle();
            var top = scroll.VerticalOffset;
            await HoldAtEdge(h, (from.X, from.Y), (to.X, to.Y), 1500);
            Check("Holding a dragged task at the edge scrolls the list", scroll.VerticalOffset > top, $"{scroll.VerticalOffset:0}");
        });
        await Try("hide completed", async () =>
        {
            var (n, w, h) = await Note(app, NoteKind.Checklist);
            n.Edit(NoteDocument.FromText("a\nb\nc").ForChecklist()); await AppHost.Idle();
            n.SetDone(n.Tasks[1].Id, true); n.ToggleHideCompleted(); await AppHost.Idle();
            Check("Hide completed hides them and keeps them", n.Tasks.Count == 2 && Text(n) == "a|b|c", $"{n.Tasks.Count} shown");
            n.ToggleHideCompleted(); n.ClearCompleted(); await AppHost.Idle();
            Check("Clear completed offers undo", Text(n) == "a|c" && n.Notice?.ActionText == "Undo");
            await Mouse(h, Center(w.NoticeAction));
            Check("Undo on that message works", Text(n) == "a|b|c", Text(n));
        });
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    private static async Task HoldAtEdge(nint window, (double X, double Y) from, (double X, double Y) to, int ms)
    {
        var p = new POINT { X = (int)from.X, Y = (int)from.Y };
        Assert.True(GetAncestor(WindowFromPoint(p), 2) == window, "something else is in front of the start point");
        GetCursorPos(out var old);
        SetCursorPos(p.X, p.Y); await Task.Delay(60);
        SendInput(1, [new INPUT { D = 2 }], Marshal.SizeOf<INPUT>());
        await Task.Run(async () =>
        {
            for (var i = 1; i <= 10; i++) { await Task.Delay(20); SetCursorPos((int)(from.X + (to.X - from.X) * i / 10), (int)(from.Y + (to.Y - from.Y) * i / 10)); SendInput(1, [new INPUT { D = 1 }], Marshal.SizeOf<INPUT>()); }
            for (var i = 0; i < ms / 50; i++) { await Task.Delay(50); SetCursorPos((int)to.X, (int)to.Y - i % 2); SendInput(1, [new INPUT { D = 1 }], Marshal.SizeOf<INPUT>()); }
            SendInput(1, [new INPUT { D = 4 }], Marshal.SizeOf<INPUT>());
            await Task.Delay(80); SetCursorPos(old.X, old.Y);
        });
        await Task.Delay(100);
    }

    [Feature]
    public Task D_Pinning() => AppHost.Run(async app =>
    {
        using var a = new Peer("Target"); using var cover = new Peer("Cover"); await a.Ready; await cover.Ready;
        a.Do("move 200 120 900 650"); cover.Do("move 150 90 1000 720");

        await Try("always on top off", async () =>
        {
            var (n, _, _) = await Note(app);
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Keep always on top");
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Keep always on top");
            await AppHost.Idle();
            Check("Choosing the ticked 'Keep always on top' again turns it off", n.PinMode == PinMode.Floating, n.PinMode.ToString());
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Keep always on top");
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Unpin");
            Check("Unpin", n.PinMode == PinMode.Floating);
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Pin to desktop");
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Pin to desktop");
            await AppHost.Idle();
            Check("Choosing the ticked 'Pin to desktop' again turns it off", n.PinMode == PinMode.Floating, n.PinMode.ToString());
            app.Workspace.CloseNote(n);
        });

        async Task Attach(NoteWindow w, nint target)
        {
            w.PinButton.Focus();
            AppHost.Click(w.PinButton);
            await AppHost.Idle();
            await AppHost.During<WindowPickerWindow>(() => AppHost.Choose(w.Note.PinMode == PinMode.Window ? "Pinned to" : "Pin to a window"), async picker =>
            {
                picker.Windows.SelectedItem = picker.Windows.Items.Cast<WindowPickerWindow.Entry>().First(x => x.Target.Handle == target);
                await AppHost.Idle();
                AppHost.Click(picker.PinButton);
            });
            await Task.Delay(700);
        }

        await Try("picking a covered window", async () =>
        {
            var (n, w, h) = await Note(app, x: 420, y: 260);
            await Write("pin me");
            await a.Front(); await cover.Front(); await Win.EarnFocusRights();
            w.Activate(); await Task.Delay(200);
            await Attach(w, a.Handle);
            Check("After pinning to a window that was behind another, note and window are both in front", Win.Z(h) < Win.Z(a.Handle) && Win.Z(a.Handle) < Win.Z(cover.Handle), $"note {Win.Z(h)}, target {Win.Z(a.Handle)}, cover {Win.Z(cover.Handle)}");
            var (nr, tr) = (Rect(h), Rect(a.Handle));
            Check("The note stays where it was when it already lay over the window", Math.Abs(nr.L - 420) < 3 && Math.Abs(nr.T - 260) < 3, $"{nr.L},{nr.T}");

            a.Do("min"); await Task.Delay(500);
            Check("Minimizing the window hides the note", !Win.IsWindowVisible(h));
            app.Workspace.Locate(n); await Task.Delay(500);
            Check("'Bring to front' shows a note whose window is minimized", Win.IsWindowVisible(h) || !Win.IsWindowVisible(h) && n.Notice is not null, Win.IsWindowVisible(h) ? "" : "nothing appears and nothing is said");
            a.Do("restore"); await Task.Delay(600);
            Check("Restoring the window brings the note back", Win.IsWindowVisible(h));
            app.Workspace.CloseNote(n);
        });

        await Try("minimized target", async () =>
        {
            var (n, w, h) = await Note(app, x: 420, y: 260);
            await Write("pin me too");
            a.Do("min"); await Task.Delay(400); await Win.EarnFocusRights(); w.Activate(); await Task.Delay(150);
            await Attach(w, a.Handle);
            Check("Pinning to a minimized window does not make the note vanish without a word", Win.IsWindowVisible(h), Win.IsWindowVisible(h) ? "" : "the note disappears at once");
            a.Do("restore"); await Task.Delay(500);
            app.Workspace.CloseNote(n);
        });

        await Try("desktop note", async () =>
        {
            var (n, w, h) = await Note(app, x: 420, y: 260);
            await Write("low");
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Pin to desktop"); await Task.Delay(300);
            await cover.Front(); await Task.Delay(700);
            Check("Other windows cover a desktop note", Win.Z(cover.Handle) < Win.Z(h));
            app.Workspace.Locate(n); await Task.Delay(700);
            Check("'Bring to front' makes a covered desktop note visible", Win.Z(h) < Win.Z(cover.Handle), "it stays behind the other windows");
            app.Workspace.CloseNote(n);
        });

        await Try("default pin", async () =>
        {
            app.Workspace.Settings.Update(s => s with { DefaultPinMode = PinMode.Desktop });
            await cover.Front(); await Win.EarnFocusRights(); await cover.Front();
            cover.Do("move 0 0 1900 1150"); await Task.Delay(200);
            var n = app.Workspace.Create(); await Task.Delay(700);
            var h = H(app.WindowOf(n));
            Check("With 'new notes: pinned to the desktop', a new note can be seen when other windows are open", Win.Z(h) < Win.Z(cover.Handle), "it is created behind them");
            app.Workspace.Settings.Update(s => s with { DefaultPinMode = PinMode.Floating });
            cover.Do("move 150 90 1000 720");
            app.Workspace.CloseNote(n);
        });

        await Try("show and hide", async () =>
        {
            var (n, w, h) = await Note(app, x: 420, y: 260);
            await Write("find me");
            await cover.Front(); await Task.Delay(300);
            app.Workspace.ShowAll(); await Task.Delay(400);
            Check("'Show open notes' brings covered notes to the front", Win.Z(h) < Win.Z(cover.Handle), "they stay behind the other windows");
            app.Workspace.HideAll(); await Task.Delay(200);
            Check("'Hide open notes' hides them", !Win.IsWindowVisible(h));
            app.Workspace.ShowAll(); await Task.Delay(200);
            Check("'Show open notes' shows hidden notes", Win.IsWindowVisible(h));
            app.Workspace.CloseNote(n);
        });

        await Try("off screen", async () =>
        {
            var (n, w, h) = await Note(app);
            await Write("lost");
            Win.SetWindowPos(h, 0, -3000, -3000, 0, 0, 0x15);
            Check("Recover off-screen notes", app.Workspace.RecoverOffScreen() == 1 && Rect(h).L >= 0);
            app.Workspace.CloseNote(n);
        });
    });

    [Feature]
    public Task E_Settings() => AppHost.Run(async app =>
    {
        SettingsWindow Open() { var s = new SettingsWindow(app.Workspace, app.Paths, app.Backups, _ => true, true); s.Show(); return s; }
        await Try("defaults", async () =>
        {
            var s = Open();
            var tabs = (TabControl)s.Content;
            foreach (var i in Enumerable.Range(0, tabs.Items.Count)) { tabs.SelectedIndex = i; await AppHost.Idle(); }
            s.DefaultKind.SelectedIndex = 1; s.DefaultColor.SelectedIndex = 4; s.Size.Value = 20; s.OpacitySlider.Value = 80; s.DefaultPin.SelectedIndex = 2;
            await Task.Delay(700); await AppHost.Idle();
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.CheckBoxAutomationPeer(s.DefaultLocked)).Toggle();
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.CheckBoxAutomationPeer(s.Compact)).Toggle();
            await AppHost.Idle();
            var n = app.Workspace.Create(); await AppHost.Idle();
            Check("Default note type, colour, size, transparency, compact, pin and lock reach a new note",
                n.IsChecklist && n.Appearance.Color == NoteColor.Sky && n.FontSize == 20 && Math.Abs(n.Appearance.Opacity - 0.8) < 0.001 && n.Appearance.Compact && n.IsLocked && n.PinMode == PinMode.AlwaysOnTop,
                $"{n.Note.Kind}, {n.Appearance}, locked {n.IsLocked}, {n.PinMode}");
            s.ThemeBox.SelectedIndex = 2; await AppHost.Idle();
            Check("Dark theme applies at once", app.Workspace.Theme.IsDark);
            s.ThemeBox.SelectedIndex = 1; await AppHost.Idle();
            Check("Light theme applies at once", !app.Workspace.Theme.IsDark);
            await s.Dispatcher.InvokeAsync(() => s.Activate()); await Win.EarnFocusRights(); s.Activate(); await Task.Delay(150);
            await Keys(0x1B);
            Check("Esc closes Settings", !s.IsVisible);
            if (s.IsVisible) s.Close();
            app.Workspace.CloseNote(n);
            app.Workspace.Settings.Update(_ => new AppSettings());
        });
        await Try("target closed", async () =>
        {
            foreach (var choice in Enum.GetValues<TargetClosed>())
            {
                app.Workspace.Settings.Update(x => x with { TargetClosed = choice });
                using var t = new Peer("T"); await t.Ready;
                var (n, w, h) = await Note(app); await Write("t");
                await AppHost.Press(Key.P, ModifierKeys.Control);
                await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async p => { p.Windows.SelectedItem = p.Windows.Items.Cast<WindowPickerWindow.Entry>().First(x => x.Target.Handle == t.Handle); await AppHost.Idle(); AppHost.Click(p.PinButton); });
                t.Do("close"); await Task.Delay(700);
                var ok = choice switch { TargetClosed.CloseNote => !app.Workspace.IsOpen(n) && app.Workspace.Notes.Contains(n), TargetClosed.PinToDesktop => n.PinMode == PinMode.Desktop, _ => n.PinMode == PinMode.Floating && Win.IsWindowVisible(h) };
                Check($"When the pinned window closes: {choice}", ok, n.PinMode.ToString());
                app.Workspace.CloseNote(n);
            }
        });
        await Try("manager", async () =>
        {
            var (n, _, _) = await Note(app); await Write("needle in text"); await AppHost.Press(Key.W, ModifierKeys.Control);
            app.Workspace.ShowManager(); await Task.Delay(300);
            var m = Application.Current.Windows.OfType<NotesManagerWindow>().Single();
            await Win.EarnFocusRights(); m.Activate(); m.SearchBox.Focus(); await Task.Delay(150);
            await Write("needle"); await Task.Delay(350);
            Check("Search finds text inside a note", m.List.Items.Count == 1, $"{m.List.Items.Count}");
            await Keys(0x0D); await Task.Delay(200);
            Check("Enter opens the first result", app.Workspace.IsOpen(n));
            m.Activate(); m.SearchBox.Focus(); await Task.Delay(150); await Keys(0x1B); await Keys(0x1B);
            Check("Esc closes the notes list", !m.IsVisible);
        });
    });

    [Feature]
    public Task F_Leaks() => AppHost.Run(async app =>
    {
        async Task<(double Private, uint User, uint Gdi)> Now()
        {
            await AppHost.Idle();
            await Task.Delay(2500); // WPF itself keeps a closed window for about two seconds
            for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await AppHost.Idle(); }
            using var p = Process.GetCurrentProcess();
            return (p.PrivateMemorySize64 / 1048576.0, Win.GetGuiResources(p.Handle, 1), Win.GetGuiResources(p.Handle, 0));
        }
        var windows = new List<WeakReference>();
        async Task Cycle(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var n = app.Workspace.Create(i % 2 == 0 ? NoteKind.Text : NoteKind.Checklist); await AppHost.Idle();
                n.Title = "n" + i;
                windows.Add(new WeakReference(app.WindowOf(n)));
                await Task.Delay(50); // see AppTests.Closed_notes_are_released
                app.Workspace.CloseNote(n); await AppHost.Idle();
            }
        }
        await Cycle(15); var before = await Now(); await Cycle(60); var after = await Now();
        var alive = windows.Count(w => w.IsAlive);
        Check("Opening and closing 60 notes leaves nothing behind", alive <= 3 && after.User <= before.User + 5 && after.Gdi <= before.Gdi + 10, $"{alive} of {windows.Count} closed windows still in memory; private {before.Private:0} to {after.Private:0} MB; USER {before.User} to {after.User}; GDI {before.Gdi} to {after.Gdi}");
    });

    // ---- Second look at the failures ----

    [Feature]
    public Task G_Again() => AppHost.Run(async app =>
    {
        await Try("bold", async () =>
        {
            var (n, _, _) = await Note(app);
            async Task Letters(string t) { foreach (var c in t) await Keys(c); }
            await Letters("AB"); await Keys(CtrlKey, 'B'); await Letters("CD"); await Keys(CtrlKey, 'B'); await Letters("EF");
            Check("Again, with ordinary letter keys: Ctrl+B, then type", n.Note.Document.Blocks.Any(b => b.Runs.Any(r => r.Style.HasFlag(TextStyle.Bold))) || Bold(n, "cd") || Bold(n, "CD"), Text(n));
            var size = n.FontSize;
            await Keys(CtrlKey, 0xBB); await Keys(CtrlKey, 0xBB);
            Check("Ctrl+Plus enlarges", n.FontSize == size + 2, $"{size} to {n.FontSize}");
            await Keys(CtrlKey, 0xBD); await Keys(CtrlKey, '0');
            Check("Ctrl+0 resets", n.FontSize == size);
            await Keys(CtrlKey, 'I'); await Letters("G"); Check("Ctrl+I, then type", n.Note.Document.Blocks.Any(b => b.Runs.Any(r => r.Style.HasFlag(TextStyle.Italic))) || Flushed(n).Any(r => r.Style.HasFlag(TextStyle.Italic)), Text(n));
            IEnumerable<FormatRun> Flushed(NoteViewModel v) { v.Flush(); return v.Note.Document.Blocks.SelectMany(b => b.Runs); }
        });
        await Try("covered target", async () =>
        {
            using var a = new Peer("Target"); using var cover = new Peer("Cover"); await a.Ready; await cover.Ready;
            a.Do("move 200 120 900 650"); cover.Do("move 150 90 1000 720");
            var (n, w, h) = await Note(app, x: 420, y: 260); await Write("pin me");
            await a.Front(); await cover.Front(); await Win.EarnFocusRights();
            w.Activate(); await Task.Delay(300);
            string Who() { var f = Win.GetForegroundWindow(); return f == h ? "note" : f == a.Handle ? "target" : f == cover.Handle ? "cover" : Pid(f) == Environment.ProcessId ? "other window of ours" : "something else"; }
            var before = Who();
            await Mouse(h, Center(w.PinButton));
            string Item() => (System.Windows.Input.Keyboard.FocusedElement as MenuItem)?.Header.ToString() ?? "none";
            await Keys(0x1B); GetCursorPos(out var parked); SetCursorPos(2, 2); await Task.Delay(100); // a pointer resting on the menu would choose an item itself
            await Keys(CtrlKey, 'P'); await Task.Delay(200);
            var steps = ""; for (var i = 0; i < 3; i++) { await Keys(0x28); steps += Item() + " > "; }
            SetCursorPos(parked.X, parked.Y);
            Check("The arrow keys walk the pin menu from the top", steps == "Pin to _desktop > Pin to a _window… > Keep always on _top > ", steps);
            await AppHost.During<WindowPickerWindow>(() => { _ = Keys('W'); return Task.CompletedTask; }, async picker =>
            {
                await Task.Delay(300);
                picker.Windows.SelectedItem = picker.Windows.Items.Cast<WindowPickerWindow.Entry>().First(x => x.Target.Handle == a.Handle);
                await AppHost.Idle();
                before += ", picker open: " + Who();
                await Mouse(H(picker), Center(picker.PinButton));
            });
            await Task.Delay(900);
            Check("Again, by real mouse: pinning to a covered window leaves the note in view", Win.Z(h) < Win.Z(cover.Handle) && Win.Z(a.Handle) < Win.Z(cover.Handle), $"front before: {before}; after: {Who()}; mode {n.PinMode}; depth note {Win.Z(h)}, target {Win.Z(a.Handle)}, cover {Win.Z(cover.Handle)}");
        });
    });

    [Feature]
    public Task H_Memory_growth() => AppHost.Run(async app =>
    {
        var windows = new List<WeakReference>(); var line = "";
        for (var round = 0; round < 4; round++)
        {
            for (var i = 0; i < 60; i++)
            {
                var n = app.Workspace.Create(i % 2 == 0 ? NoteKind.Text : NoteKind.Checklist); await AppHost.Idle();
                n.Title = "n"; windows.Add(new WeakReference(app.WindowOf(n)));
                await Task.Delay(50); // see AppTests.Closed_notes_are_released
                app.Workspace.CloseNote(n); await AppHost.Idle();
            }
            await Task.Delay(1500);
            for (var i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await AppHost.Idle(); }
            using var p = Process.GetCurrentProcess();
            line += $"after {windows.Count}: {windows.Count(x => x.IsAlive)} still in memory, {p.PrivateMemorySize64 / 1048576} MB; ";
        }
        Check("Closed notes are released over 240 openings", windows.Count(x => x.IsAlive) < 20, line);
    });

    [Feature]
    public Task I_Which_notes_stay() => AppHost.Run(async app =>
    {
        async Task Round(string what, NoteKind kind, Func<NoteViewModel, NoteWindow, Task> use)
        {
            var refs = new List<WeakReference>();
            for (var i = 0; i < 20; i++)
            {
                var n = app.Workspace.Create(kind); await AppHost.Idle(); n.Title = "n";
                refs.Add(new WeakReference(app.WindowOf(n)));
                await use(n, app.WindowOf(n));
                await Task.Delay(50); // see AppTests.Closed_notes_are_released
                app.Workspace.CloseNote(n); await AppHost.Idle();
            }
            await Task.Delay(2500); // see F_Leaks
            for (var i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await AppHost.Idle(); }
            var alive = refs.Count(x => x.IsAlive);
            Check($"20 closed notes released: {what}", alive <= 2, $"{alive} still in memory");
        }
        await Round("text notes", NoteKind.Text, (_, _) => Task.CompletedTask);
        await Round("checklists", NoteKind.Checklist, (_, _) => Task.CompletedTask);
        await Round("text notes, typed in", NoteKind.Text, (_, _) => AppHost.Type("x"));
        await Round("text switched to checklist and back", NoteKind.Text, async (n, _) => { n.ToggleChecklist(); await AppHost.Idle(); n.ToggleChecklist(); await AppHost.Idle(); });
    });

    [Feature]
    public Task J_Bold_cases() => AppHost.Run(async app =>
    {
        async Task Letters(string t) { foreach (var c in t) await Keys(c); }
        async Task Case(string what, Func<Task> before, Func<Task> type)
        {
            for (var round = 1; round <= 2; round++)
            {
                var (n, _, _) = await Note(app);
                await before(); await Keys(CtrlKey, 'B'); await type(); await Task.Delay(400);
                n.Flush();
                var bold = n.Note.Document.Blocks.SelectMany(b => b.Runs).Any(r => r.Style.HasFlag(TextStyle.Bold));
                Check($"Ctrl+B then type, {what}, round {round}", bold, Text(n));
                app.Workspace.CloseNote(n);
            }
        }
        await Case("in a new empty note", () => Task.CompletedTask, () => Letters("CD"));
        await Case("after text on the same line", () => Letters("AB"), () => Letters("CD"));
        await Case("on a new empty line", async () => { await Letters("AB"); await Keys(0x0D); }, () => Letters("CD"));
        await Case("on a new empty line after a pause", async () => { await Letters("AB"); await Keys(0x0D); await Task.Delay(500); }, () => Letters("CD"));
        await Case("then a pause before typing", () => Letters("AB"), async () => { await Task.Delay(600); await Letters("CD"); });
        await Case("same line, characters sent as text", () => Letters("AB"), () => Write("cd"));
        await Try("title and find", async () =>
        {
            var (n, w, h) = await Note(app);
            await Mouse(h, Center(w.TitleBox)); await Write("abc"); await Keys(CtrlKey, 'Z');
            Check("Ctrl+Z in the title undoes title typing", n.Title.Length < 3, n.Title);
            var (c, cw, _) = await Note(app, NoteKind.Checklist);
            c.Edit(NoteDocument.FromText("milk\nbread\nmilk tea").ForChecklist()); await AppHost.Idle();
            await Keys(CtrlKey, 'F'); await Write("milk"); await Task.Delay(200);
            Check("Find in a checklist counts matches", cw.FindCount.Text.Contains('2'), cw.FindCount.Text);
            await Keys(0x1B); Check("Esc closes Find", !cw.FindBar.IsVisible);
        });
    });

    [DllImport("user32")] private static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? cls, string title);

    [Feature]
    public Task K_Gaps() => AppHost.Run(async app =>
    {
        await Try("look menu", async () =>
        {
            var (n, w, h) = await Note(app); await Write("look");
            async Task More(params string[] path) { AppHost.Click(w.MoreButton); await AppHost.Idle(); await AppHost.Choose(path); await Task.Delay(200); }
            await More("Colour", "Sage"); Check("More options: colour", n.Appearance.Color == NoteColor.Sage);
            await More("Transparency", "60%");
            GetLayeredWindowAttributes(h, out _, out var alpha, out _);
            Check("More options: transparency really makes the window see-through", Math.Abs(alpha - 153) <= 2, $"alpha {alpha}");
            await More("Transparency", "Solid");
            var body = w.BodyHost.ActualHeight;
            await More("Compact"); Check("More options: compact gives more writing space", n.Appearance.Compact && w.BodyHost.ActualHeight > body, $"{body:0} to {w.BodyHost.ActualHeight:0}");
            await More("Compact"); Check("Compact off again", Math.Abs(w.BodyHost.ActualHeight - body) < 1);
            await More("Frosted"); Check("More options: frosted glass, still usable", n.Appearance.Frosted && Win.IsWindowVisible(h));
            await Write("ok"); Check("Typing in a frosted note", Text(n) == "lookok", Text(n));
            app.Workspace.CloseNote(n);
        });
        await Try("desktop note use", async () =>
        {
            var (n, w, h) = await Note(app); await Write("a");
            await AppHost.Press(Key.P, ModifierKeys.Control); await AppHost.Choose("Pin to desktop"); await Task.Delay(300);
            // Other programs may cover the desktop, so this asks Windows' own question, "what is at this point?", instead of clicking.
            var at = w.Header.PointToScreen(new Point(w.Header.ActualWidth / 2, 14));
            var hit = Win.SendMessageW(h, 0x84, 0, ((int)at.Y << 16) | ((int)at.X & 0xFFFF));
            Check("A desktop note's header is a drag handle", hit == 2, $"{hit}");
            await Win.EarnFocusRights(); w.Activate(); ((App.Controls.INoteBody)w.BodyHost.Content).FocusAt(null); await Task.Delay(200); await Write("b");
            Check("A desktop note can be edited", Text(n) == "ab", Text(n));
            Check("A desktop note has no taskbar or Alt+Tab entry", (Win.GetWindowLongPtrW(h, -20) & 0x80) != 0 && (Win.GetWindowLongPtrW(h, -20) & 0x40000) == 0);
            app.Workspace.CloseNote(n);
        });
        await Try("notes list", async () =>
        {
            var (a, _, _) = await Note(app); await Write("alpha"); var (b, _, _) = await Note(app); await Write("beta"); a.Flush(); b.Flush();
            app.Workspace.ShowManager(); await Task.Delay(300);
            var m = Application.Current.Windows.OfType<NotesManagerWindow>().Single();
            await Win.EarnFocusRights(); m.Activate(); await Task.Delay(150);
            NotesManagerWindow.Row Row(NoteViewModel v) => m.List.Items.Cast<NotesManagerWindow.Row>().Single(x => x.Note == v);
            async Task Pick(NoteViewModel v) { m.List.SelectedItem = Row(v); m.List.UpdateLayout(); ((ListBoxItem)m.List.ItemContainerGenerator.ContainerFromItem(m.List.SelectedItem)).Focus(); await AppHost.Idle(); }
            Check("Newest note is first", ((NotesManagerWindow.Row)m.List.Items[0]).Note == b);
            Check("The list shows which notes are open", Row(a).State.Contains("Open"), Row(a).State);
            await Pick(a);
            await AppHost.During<DialogWindow>(() => { _ = Keys(0x71); return Task.CompletedTask; }, async d => { await Task.Delay(150); d.Input.Text = "Renamed"; await Keys(0x0D); });
            Check("F2 renames", a.Title == "Renamed", a.Title);
            await Task.Delay(300); await Pick(a); await Keys(0x2E); await Task.Delay(300);
            Check("Delete moves to the Trash and closes the window", a.IsDeleted && !app.Workspace.IsOpen(a));
            m.TrashTab.IsChecked = true; await Task.Delay(300);
            Check("The Trash lists it", m.List.Items.Count == 1);
            await AppHost.During<DialogWindow>(() => { m.Dispatcher.BeginInvoke(() => AppHost.Click(m.EmptyTrash)); return Task.CompletedTask; }, async d => { await Task.Delay(150); await Keys(0x0D); });
            Check("Empty Trash: Enter means Cancel", app.Workspace.Notes.Contains(a));
            await AppHost.During<DialogWindow>(() => { m.Dispatcher.BeginInvoke(() => AppHost.Click(m.EmptyTrash)); return Task.CompletedTask; }, async d => { await Task.Delay(150); AppHost.Click((Button)d.Buttons.Children[0]); });
            await Task.Delay(500);
            Check("Empty Trash deletes after confirming", !app.Workspace.Notes.Contains(a) && app.Store.LoadNotes().All(x => x.Id != a.Id));
            m.NotesTab.IsChecked = true;
            var h = H(app.WindowOf(b)); Win.SetWindowPos(h, 0, 900, 500, 600, 600, 0x14);
            app.Workspace.ResetPosition(b); await Task.Delay(200);
            Check("Reset position gives the starting size", Rect(h).R - Rect(h).L < 600, $"{Rect(h).R - Rect(h).L}");
            m.Close(); app.Workspace.CloseNote(b);
        });
        await Try("shortcut conflict", async () =>
        {
            var s = new SettingsWindow(app.Workspace, app.Paths, app.Backups, k => k != "Ctrl+Shift+F9", true); s.Show();
            await Win.EarnFocusRights(); s.Activate(); s.Hotkey.Focus(); await Task.Delay(150);
            var old = app.Workspace.Settings.Current.NewNoteHotkey;
            await Keys(CtrlKey, ShiftKey, 0x78);
            Check("A shortcut that is taken is refused and the old one kept", app.Workspace.Settings.Current.NewNoteHotkey == old && s.HotkeyStatus.Text.Contains("already used"), s.HotkeyStatus.Text);
            await Keys(CtrlKey, ShiftKey, 0x79);
            Check("A free shortcut is accepted", app.Workspace.Settings.Current.NewNoteHotkey == "Ctrl+Shift+F10", app.Workspace.Settings.Current.NewNoteHotkey);
            s.Close();
        });
        await Try("dialog of the pinned program", async () =>
        {
            using var t = new Peer("T"); await t.Ready; t.Do("move 200 120 900 650");
            var (n, w, h) = await Note(app, x: 480, y: 300); await Write("over");
            await AppHost.Press(Key.P, ModifierKeys.Control);
            await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async p => { p.Windows.SelectedItem = p.Windows.Items.Cast<WindowPickerWindow.Entry>().First(x => x.Target.Handle == t.Handle); await AppHost.Idle(); AppHost.Click(p.PinButton); });
            await t.Front(); await Task.Delay(500);
            t.Do("dialog"); nint d = 0;
            Assert.True(await Ui.Until(() => (d = FindWindowW(null, "dialog")) != 0 && Pid(d) == Pid(t.Handle)), "no dialog");
            await Task.Delay(800);
            Check("A dialog of the pinned program is not covered by the note", Win.Z(d) < Win.Z(h), $"dialog {Win.Z(d)}, note {Win.Z(h)}, window {Win.Z(t.Handle)}");
            app.Workspace.CloseNote(n);
        });
    });
}
