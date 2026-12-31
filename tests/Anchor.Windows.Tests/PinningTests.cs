using System.Diagnostics;
using Anchor.Core.Models;
using Anchor.Windows.Native;
using Anchor.Windows.Pinning;
using Anchor.Windows.WindowTracking;

namespace Anchor.Windows.Tests;

public class PinningTests
{
    private static (int, int) Corner(nint h) { Win.GetWindowRect(h, out var r); return (r.L, r.T); }

    [Fact]
    public Task Two_notes_follow_one_target_and_never_swap_places() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var one = new TestNote(service, 220, 200); using var two = new TestNote(service, 300, 260);
        Assert.True(one.State.Change(PinMode.Window, a.Handle).Ok);
        Assert.True(two.State.Change(PinMode.Window, a.Handle).Ok);
        await Win.EarnFocusRights(); await a.Front();
        Assert.True(await Ui.Until(() => Win.Z(one.Handle) < Win.Z(a.Handle) && Win.Z(two.Handle) < Win.Z(a.Handle)));
        var oneInFront = Win.Z(one.Handle) < Win.Z(two.Handle);
        var (o, t, s) = (one.Position, two.Position, Corner(a.Handle));
        for (var i = 1; i <= 30; i++)
        {
            a.Do($"move {200 + i * 8} {150 + i * 4} 800 550");
            await Task.Delay(8);
            Assert.Equal(oneInFront, Win.Z(one.Handle) < Win.Z(two.Handle));
        }
        var (dx, dy) = (440 - s.Item1, 270 - s.Item2);
        Assert.True(await Ui.Until(() => one.Position == (o.L + dx, o.T + dy) && two.Position == (t.L + dx, t.T + dy)), $"{one.Position} {two.Position}");
    });

    /// <summary>When a drag ends, Windows raises the dragged window once more, after its last move.</summary>
    [Fact]
    public Task Notes_stay_in_front_when_a_drag_of_their_target_ends() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var one = new TestNote(service, 220, 200); using var two = new TestNote(service, 300, 260);
        Assert.True(one.State.Change(PinMode.Window, a.Handle).Ok);
        Assert.True(two.State.Change(PinMode.Window, a.Handle).Ok);
        await Win.EarnFocusRights(); await a.Front();
        Assert.True(await Ui.Until(() => Win.Z(one.Handle) < Win.Z(a.Handle) && Win.Z(two.Handle) < Win.Z(a.Handle)));
        await Task.Delay(700); // the checks that follow a foreground change are over, so they cannot hide the fault
        foreach (var by in new[] { 40, -40, 40 })
        {
            var (x, y) = Corner(a.Handle);
            await Win.Drag(a.Handle, (x + 200, y + 15), (x + 200 + by, y + 15 + by));
            Assert.True(await Ui.Until(() => Corner(a.Handle) != (x, y)), "the window did not move");
            await Task.Delay(300);
            Assert.True(Win.Z(one.Handle) < Win.Z(a.Handle) && Win.Z(two.Handle) < Win.Z(a.Handle), $"drag by {by}: notes {Win.Z(one.Handle)} {Win.Z(two.Handle)}, window {Win.Z(a.Handle)}");
            Assert.Equal(a.Handle, Win.GetForegroundWindow());
        }
    });

    /// <summary>Chrome and Edge raise their window on every click, also when it is already the one in front.</summary>
    [Fact]
    public Task Notes_stay_in_front_when_their_target_raises_itself() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var one = new TestNote(service, 220, 200); using var two = new TestNote(service, 300, 260);
        Assert.True(one.State.Change(PinMode.Window, a.Handle).Ok);
        Assert.True(two.State.Change(PinMode.Window, a.Handle).Ok);
        await Win.EarnFocusRights(); await a.Front();
        await Task.Delay(700); // the checks that follow a foreground change are over, so they cannot hide the fault
        for (var i = 0; i < 3; i++)
        {
            a.Do("raise"); await Task.Delay(300);
            Assert.True(Win.Z(one.Handle) < Win.Z(a.Handle) && Win.Z(two.Handle) < Win.Z(a.Handle), $"notes {Win.Z(one.Handle)} {Win.Z(two.Handle)}, window {Win.Z(a.Handle)}");
            Assert.Equal(a.Handle, Win.GetForegroundWindow());
        }
    });

    [Fact]
    public Task Notes_yield_to_other_apps_and_clicking_one_brings_its_target_along() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); using var b = new Peer("B"); await a.Ready; await b.Ready;
        using var note = new TestNote(service);
        Assert.True(note.State.Change(PinMode.Window, a.Handle).Ok);
        await Win.EarnFocusRights();
        await a.Front(); await b.Front();
        Assert.True(await Ui.Until(() => Win.Z(b.Handle) < Win.Z(note.Handle) && Win.Z(note.Handle) < Win.Z(a.Handle)), $"B should cover the note: B={Win.Z(b.Handle)} note={Win.Z(note.Handle)} A={Win.Z(a.Handle)} noteVisible={note.Visible} fgIsB={Win.GetForegroundWindow() == b.Handle} noteEx={note.Styles.Item2:X}");
        Win.AllowSetForegroundWindow(Environment.ProcessId);
        await Win.EarnFocusRights();
        note.Window.Activate();
        Assert.True(await Ui.Until(() => Win.GetForegroundWindow() == note.Handle && Win.Z(note.Handle) < Win.Z(a.Handle) && Win.Z(a.Handle) < Win.Z(b.Handle)), "the target should come up behind its note");
        await Task.Delay(300);
        Assert.True(note.Visible && Win.GetForegroundWindow() == note.Handle, "editing must not hide the note or lose focus");
    });

    [Fact]
    public Task Minimize_hide_maximize_and_restore_are_followed() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var note = new TestNote(service);
        note.State.Change(PinMode.Window, a.Handle);
        foreach (var (off, on) in new[] { ("min", "restore"), ("hide", "show") })
        {
            a.Do(off); Assert.True(await Ui.Until(() => !note.Visible), off);
            a.Do(on); Assert.True(await Ui.Until(() => note.Visible && Win.Z(note.Handle) < Win.Z(a.Handle)), on);
        }
        var before = note.Position;
        a.Do("max"); Assert.True(await Ui.Until(() => note.Position != before && Win.Z(note.Handle) < Win.Z(a.Handle)), "max");
        a.Do("restore"); Assert.True(await Ui.Until(() => note.Position == before), "restore position");
        note.Pin.Hidden = true; a.Do("min"); a.Do("restore"); await Task.Delay(400);
        Assert.False(note.Visible, "a note the user hid stays hidden");
        note.Pin.Hidden = false; Assert.True(note.Visible);
    });

    [Theory]
    [InlineData("close")]
    [InlineData("crash")]
    public Task Losing_the_target_frees_every_note_once(string how) => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var one = new TestNote(service); using var two = new TestNote(service, 300, 300);
        one.State.Change(PinMode.Window, a.Handle); two.State.Change(PinMode.Window, a.Handle);
        a.Do("min"); Assert.True(await Ui.Until(() => !one.Visible));
        a.Do(how);
        Assert.True(await Ui.Until(() => one.Lost == 1 && two.Lost == 1), $"{one.Lost} {two.Lost}");
        await Task.Delay(300);
        Assert.Equal((1, 1), (one.Lost, two.Lost));
        Assert.Equal(PinMode.Floating, one.State.Mode);
        Assert.True(one.Visible && two.Visible, "a freed note must reappear");
        Assert.Equal(0, WinEventHook.ActiveCount);
        Assert.False(one.State.Change(PinMode.Window, a.Handle).Ok);
    });

    [Fact]
    public Task A_hung_target_does_not_freeze_its_note() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var note = new TestNote(service);
        note.State.Change(PinMode.Window, a.Handle);
        await Win.EarnFocusRights();
        a.Do("hang 3000"); await Task.Delay(100);
        var t = Stopwatch.StartNew();
        note.Window.Activate(); note.Window.Width += 20; note.Pin.Refresh(); WindowFinder.List();
        note.State.Change(PinMode.Floating);
        await Task.Delay(1);
        Assert.True(t.ElapsedMilliseconds < 800, $"{t.ElapsedMilliseconds} ms");
    });

    [Fact]
    public Task Desktop_notes_stay_low_when_edited_and_survive_a_raised_desktop() => Ui.Run(async () =>
    {
        nint host = 0;
        using var service = new PinningService(h => h == host); // a stand-in window plays the shell desktop
        using var fakeDesktop = new Peer("Fake desktop"); using var app = new Peer("App"); await fakeDesktop.Ready; await app.Ready;
        host = fakeDesktop.Handle;
        using var note = new TestNote(service);
        Win.SetWindowPos(host, 1, 0, 0, 0, 0, 0x13);
        Assert.True(note.State.Change(PinMode.Desktop).Ok);
        await Win.EarnFocusRights();
        await app.Front();
        Assert.True(Win.Z(app.Handle) < Win.Z(note.Handle));
        await Win.EarnFocusRights();
        note.Window.Activate();
        Assert.True(await Ui.Until(() => Win.GetForegroundWindow() == note.Handle));
        Assert.True(Win.Z(app.Handle) < Win.Z(note.Handle), "editing must not raise a desktop note");

        await fakeDesktop.Front(); // like Show Desktop: the desktop jumps above everything
        Assert.True(await Ui.Until(() => Win.Z(note.Handle) < Win.Z(host)), "note must stay reachable");
        Assert.True(Win.IsWindowVisible(note.Handle));
        await app.Front();
        Assert.True(await Ui.Until(() => Win.Z(app.Handle) < Win.Z(note.Handle)), "note must drop behind apps again");
        Assert.Equal(0, note.Styles.Item2 & 8);
    });

    [Fact]
    public Task Cycling_modes_leaves_no_trace() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var note = new TestNote(service);
        async Task Cycle()
        {
            foreach (var mode in new[] { PinMode.Desktop, PinMode.Window, PinMode.AlwaysOnTop, PinMode.Window, PinMode.Desktop, PinMode.AlwaysOnTop, PinMode.Floating })
            {
                Assert.Null(note.State.Change(mode, a.Handle).Problem);
                var ex = note.Styles.Item2;
                Assert.Equal(mode == PinMode.AlwaysOnTop, (ex & 8) != 0);
                Assert.Equal(mode is PinMode.Desktop or PinMode.Window, (ex & 0x80) != 0);
                Assert.True(note.Visible);
            }
            await Task.Delay(5);
        }
        for (var i = 0; i < 5; i++) await Cycle();
        using var me = Process.GetCurrentProcess();
        GC.Collect(); GC.WaitForPendingFinalizers();
        var (styles, handles, user) = (note.Styles, me.HandleCount, Win.GetGuiResources(me.Handle, 1));
        for (var i = 0; i < 50; i++) await Cycle();
        GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(700); me.Refresh();
        Assert.Equal(styles, note.Styles);
        Assert.Equal(0, WinEventHook.ActiveCount);
        Assert.True(me.HandleCount - handles < 30, $"handles {handles} -> {me.HandleCount}");
        Assert.True(Win.GetGuiResources(me.Handle, 1) - (int)user < 10, "USER objects leaked");
    });

    /// <summary>Acceptance workflow E.</summary>
    [Fact]
    public Task Notes_in_every_mode_at_once_do_not_disturb_each_other() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); using var b = new Peer("B"); await a.Ready; await b.Ready;
        using var desk = new TestNote(service, 100, 100); using var onA = new TestNote(service, 220, 200); using var onB = new TestNote(service, 260, 240);
        using var top = new TestNote(service, 500, 120); using var free = new TestNote(service, 560, 420);
        Assert.True(desk.State.Change(PinMode.Desktop).Ok);
        Assert.True(onA.State.Change(PinMode.Window, a.Handle).Ok);
        Assert.True(onB.State.Change(PinMode.Window, b.Handle).Ok);
        Assert.True(top.State.Change(PinMode.AlwaysOnTop).Ok);
        PinMode[] Modes() => [desk.State.Mode, onA.State.Mode, onB.State.Mode, top.State.Mode, free.State.Mode];
        int Z(TestNote n) => Win.Z(n.Handle);

        await Win.EarnFocusRights();
        await a.Front();
        Assert.True(await Ui.Until(() => Z(top) < Z(onA) && Z(onA) < Win.Z(a.Handle) && Win.Z(a.Handle) < Z(onB) && Z(onB) < Win.Z(b.Handle) && Win.Z(b.Handle) < Z(desk)), "order with A in front");
        await b.Front();
        Assert.True(await Ui.Until(() => Z(top) < Z(onB) && Z(onB) < Win.Z(b.Handle) && Win.Z(b.Handle) < Z(onA) && Z(onA) < Win.Z(a.Handle) && Win.Z(a.Handle) < Z(desk)), "order with B in front");

        var (d, f, t, ob, oa, corner) = (desk.Position, free.Position, top.Position, onB.Position, onA.Position, Corner(a.Handle));
        a.Do($"move {corner.Item1 + 60} {corner.Item2 + 40} 800 550");
        Assert.True(await Ui.Until(() => onA.Position == (oa.L + 60, oa.T + 40)), "the note on A should follow");
        a.Do("min");
        Assert.True(await Ui.Until(() => !onA.Visible), "the note on A should hide");
        Assert.True(desk.Visible && onB.Visible && top.Visible && free.Visible);
        Assert.Equal((d, f, t, ob), (desk.Position, free.Position, top.Position, onB.Position));
        Assert.Equal([PinMode.Desktop, PinMode.Window, PinMode.Window, PinMode.AlwaysOnTop, PinMode.Floating], Modes());
    });

    [Fact]
    public Task Picker_lists_each_window_of_an_app_but_not_our_own() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("Same app 1"); using var b = new Peer("Same app 2"); await a.Ready; await b.Ready;
        using var note = new TestNote(service);
        var list = WindowFinder.List();
        Assert.Contains(list, w => w.Handle == a.Handle && w.Title == "Same app 1");
        Assert.Contains(list, w => w.Handle == b.Handle && w.AppFile == "Anchor.TestTarget.exe");
        Assert.DoesNotContain(list, w => w.Handle == note.Handle || w.ProcessId == Environment.ProcessId);
        Assert.Null(WindowFinder.Inspect(0x7FFFFFF0));
        Assert.False(note.State.Change(PinMode.Window, 0x7FFFFFF0).Ok);
        Assert.Equal(0, WinEventHook.ActiveCount);
    });

    [Fact]
    public Task Moving_an_attached_note_updates_where_it_follows() => Ui.Run(async () =>
    {
        using var service = new PinningService();
        using var a = new Peer("A"); await a.Ready;
        using var note = new TestNote(service);
        note.State.Change(PinMode.Window, a.Handle);
        var p = Corner(a.Handle);
        Win.PostMessageW(note.Handle, 0x231, 0, 0); await Task.Delay(30);
        Win.SetWindowPos(note.Handle, 0, p.Item1 + 90, p.Item2 + 130, 0, 0, 0x15);
        Win.PostMessageW(note.Handle, 0x232, 0, 0); await Task.Delay(30);
        a.Do("move 400 300 800 550");
        Assert.True(await Ui.Until(() => note.Position == (490, 430)), $"{note.Position}");
    });
}
