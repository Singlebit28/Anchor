using Anchor.Core.Models;
using Anchor.Core.Pinning;

namespace Anchor.UnitTests;

public class PlacementTests
{
    private static readonly MonitorInfo Main = new("A", new(0, 0, 1920, 1140), 1.25, true);
    private static readonly MonitorInfo Side = new("B", new(1920, 0, 2560, 1400), 1.0, false);

    [Fact]
    public void Placement_round_trips_on_each_monitor()
    {
        foreach (var r in new[] { new PixelRect(100, 50, 425, 525), new PixelRect(2000, 300, 340, 420) })
            Assert.Equal(r, Placement.ToPixels(Placement.ToPlacement(r, [Main, Side]), [Main, Side]));
    }

    [Fact]
    public void Missing_monitor_falls_back_to_a_visible_place_and_returns_when_it_is_back()
    {
        var saved = Placement.ToPlacement(new(4000, 900, 340, 420), [Main, Side]);
        var fallback = Placement.ToPixels(saved, [Main]);
        Assert.True(Placement.IsReachable(fallback, [Main], 1.25));
        Assert.Equal(new PixelRect(4000, 900, 340, 420), Placement.ToPixels(saved, [Main, Side]));
    }

    [Fact]
    public void Scaling_change_keeps_the_logical_position()
    {
        var saved = Placement.ToPlacement(new(125, 125, 425, 525), [Main]);
        Assert.Equal(new PixelRect(200, 200, 680, 840), Placement.ToPixels(saved, [Main with { Scale = 2 }]));
    }

    [Theory]
    [InlineData(-5000, 100)]
    [InlineData(100, -200)]
    [InlineData(100, 1139)]
    [InlineData(1900, 100)]
    public void Unreachable_positions_are_recovered(int x, int y)
    {
        Assert.False(Placement.IsReachable(new(x, y, 425, 525), [Main], 1.25));
        var p = Placement.ToPixels(new WindowPlacement("A", x / 1.25, y / 1.25, 340, 420), [Main]);
        Assert.True(Placement.IsReachable(p, [Main], 1.25));
    }

    [Fact]
    public void Corrupt_numbers_do_not_break_placement()
    {
        var p = Placement.ToPixels(new("A", double.NaN, 1e300, double.PositiveInfinity, -5), [Main]);
        Assert.True(Placement.IsReachable(p, [Main], 1.25));
    }

    [Fact]
    public void Attached_note_keeps_its_corner_when_the_target_resizes()
    {
        var target = new PixelRect(100, 100, 1000, 800);
        var o = Placement.OffsetFrom(target, new(780, 150, 300, 200), 1);
        Assert.Equal(new AttachOffset(true, false, 20, 50), o);
        Assert.Equal(new PixelRect(1180, 150, 300, 200), Placement.Attached(target with { Width = 1400 }, o, 300, 200, 1, [Main]));
    }

    [Fact]
    public void Attached_note_stays_on_screen_when_the_target_hangs_off_the_edge()
    {
        var o = new AttachOffset(false, false, 10, 10);
        Assert.Equal(new PixelRect(0, 60, 300, 200), Placement.Attached(new(-900, 50, 1000, 800), o, 300, 200, 1, [Main]));
        var onSide = Placement.Attached(new(4300, 50, 1000, 800), o, 300, 200, 1, [Main, Side]);
        Assert.Equal(4480 - 300, onSide.Left);
    }
}

public class PinStateMachineTests
{
    private sealed class FakeDriver : IPinDriver
    {
        public readonly List<string> Calls = [];
        public string? Fail;
        public void ResetToFloating() => Calls.Add("reset");
        public string? TryApply(PinMode mode, nint target) { Calls.Add($"{mode}:{target}"); return Fail; }
    }

    [Fact]
    public void Every_transition_resets_before_applying()
    {
        var modes = Enum.GetValues<PinMode>();
        foreach (var from in modes)
            foreach (var to in modes.Where(m => m != from))
            {
                var d = new FakeDriver();
                var m = new PinStateMachine(d);
                m.Change(from, 7);
                d.Calls.Clear();
                Assert.True(m.Change(to, 7).Ok);
                Assert.Equal(to, m.Mode);
                Assert.Equal("reset", d.Calls[0]);
                Assert.Equal(to == PinMode.Floating ? 1 : 2, d.Calls.Count);
            }
    }

    [Fact]
    public void A_failed_change_lands_in_floating_with_a_reason()
    {
        var d = new FakeDriver();
        var m = new PinStateMachine(d);
        m.Change(PinMode.Desktop);
        d.Fail = "closed";
        var r = m.Change(PinMode.Window, 5);
        Assert.Equal((PinMode.Floating, "closed"), (r.Mode, r.Problem));
        Assert.Equal("reset", d.Calls[^1]);
        Assert.Equal((nint)0, m.Target);
    }

    [Fact]
    public void Window_mode_needs_a_target_and_can_change_it()
    {
        var m = new PinStateMachine(new FakeDriver());
        m.Change(PinMode.AlwaysOnTop);
        Assert.False(m.Change(PinMode.Window).Ok);
        Assert.Equal(PinMode.AlwaysOnTop, m.Mode);
        m.Change(PinMode.Window, 5);
        Assert.True(m.Change(PinMode.Window, 6).Ok);
        Assert.Equal((nint)6, m.Target);
    }
}

public class AttachmentStackTests
{
    [Fact]
    public void Two_notes_directly_above_the_target_are_left_alone_in_either_order()
    {
        HashSet<nint> notes = [1, 2];
        Assert.True(AttachmentStack.IsSeated([9, 1, 2, 5, 8], 5, notes));
        Assert.True(AttachmentStack.IsSeated([9, 2, 1, 5, 8], 5, notes));
        Assert.False(AttachmentStack.IsSeated([1, 9, 2, 5], 5, notes));
        Assert.False(AttachmentStack.IsSeated([5, 1, 2], 5, notes));
        Assert.True(AttachmentStack.IsSeated([1, 2], 5, notes));
        Assert.Equal([2, 1], AttachmentStack.Order([9, 2, 5, 1], notes));
    }
}
