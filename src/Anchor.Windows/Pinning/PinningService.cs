using Anchor.Windows.Native;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Pinning;

/// <summary>
/// Coordinates all pinned notes: one tracker per target window and one place that watches which window
/// is in front. Create and use on the UI thread. With nothing pinned it holds no hooks.
/// </summary>
public sealed class PinningService : IDisposable
{
    // Windows announces a new foreground window before it finishes reordering the stack, and Show Desktop
    // does the same. Nothing is announced afterwards, so look again a few times and then stop.
    private static readonly int[] RecheckDelays = [60, 200, 500];

    private readonly Dictionary<nint, TargetTracker> _trackers = [];
    private readonly HashSet<NotePin> _desktop = [];
    private readonly Dictionary<nint, NotePin> _pins = [];
    private readonly Func<nint, bool> _isDesktopHost;
    private WinEventHook? _foreground, _minimize;
    private int _recheck;
    private bool _lifted;

    /// <param name="isDesktopHost">Replaces the real shell desktop in tests.</param>
    public PinningService(Func<nint, bool>? isDesktopHost = null) =>
        _isDesktopHost = isDesktopHost ?? (h => IsWindowVisible(h) && ClassName(h) is "Progman" or "WorkerW");

    public NotePin Register(nint noteWindow) => _pins[noteWindow] = new NotePin(this, noteWindow);

    internal void Unregister(NotePin pin) { _pins.Remove(pin.Handle); }

    // ---- Application windows ----

    internal TargetTracker Attach(NotePin pin, nint target)
    {
        if (!_trackers.TryGetValue(target, out var tracker) || !tracker.IsAlive)
        {
            if (tracker is not null) OnTargetLost(tracker);
            tracker = new TargetTracker(target);
            tracker.Lost += OnTargetLost;
            _trackers[target] = tracker;
        }
        tracker.Notes.Add(pin);
        UpdateHooks();
        return tracker;
    }

    internal void Detach(NotePin pin, TargetTracker tracker)
    {
        tracker.Notes.Remove(pin);
        if (tracker.Notes.Count == 0) Drop(tracker);
        UpdateHooks();
    }

    private void OnTargetLost(TargetTracker tracker)
    {
        Drop(tracker); // first, so nothing below can report the same loss again
        foreach (var pin in tracker.Notes.ToList()) pin.OnTargetLost();
        UpdateHooks();
    }

    private void Drop(TargetTracker tracker)
    {
        if (_trackers.GetValueOrDefault(tracker.Target) == tracker) _trackers.Remove(tracker.Target);
        tracker.Dispose();
    }

    // ---- Desktop layer ----

    internal void AddDesktop(NotePin pin) { _desktop.Add(pin); UpdateHooks(); PlaceDesktopNotes(); }

    internal void RemoveDesktop(NotePin pin) { if (_desktop.Remove(pin)) UpdateHooks(); }

    /// <summary>The user asked for a desktop note. It stays in front until another program is used.</summary>
    internal void OnDesktopNoteLifted() => _lifted = true;

    /// <summary>
    /// Normally desktop notes sit just above the desktop. While Show Desktop has raised the desktop over
    /// everything, they are lifted to just above it. The order is checked rather than assumed, because a
    /// plain click on the desktop also makes it the foreground window without covering anything.
    /// </summary>
    private void PlaceDesktopNotes()
    {
        if (_desktop.Count == 0) { _lifted = false; return; }
        var order = TopLevelWindows();
        var host = order.FindIndex(h => _isDesktopHost(h));
        var foreground = GetForegroundWindow();
        var covered = host >= 0 && _desktop.Any(p => order.IndexOf(p.Handle) > host);

        if (covered)
        {
            foreach (var p in _desktop) p.PlaceAbove(order[host]);
            _lifted = true;
        }
        else if (_lifted && foreground != 0 && !_isDesktopHost(foreground) && !IsOurs(foreground))
        {
            foreach (var p in _desktop) p.PlaceAtBottom();
            _lifted = false;
        }
    }

    private static bool IsOurs(nint window) { GetWindowThreadProcessId(window, out var pid); return pid == Environment.ProcessId; }

    /// <summary>Brings every note that can be seen to the front, in their present order. Returns the front one, or 0 if none can be seen.</summary>
    public nint BringAllToFront()
    {
        var order = TopLevelWindows();
        nint front = 0;
        foreach (var p in _pins.Values.OrderByDescending(p => order.IndexOf(p.Handle)).ToList())
            if (p.BringToFront(restoreTarget: false)) front = p.Handle;
        return front;
    }

    /// <summary>Call when Explorer restarts, displays change or the PC wakes up.</summary>
    public void Refresh()
    {
        _lifted = false;
        foreach (var p in _desktop) p.PlaceAtBottom();
        foreach (var t in _trackers.Values.ToList()) t.Sync();
        ScheduleRechecks();
    }

    // ---- Foreground changes ----

    private void UpdateHooks()
    {
        var needed = _desktop.Count > 0 || _trackers.Count > 0;
        if (needed && _foreground is null) _foreground = new WinEventHook(WinEventHook.Foreground, WinEventHook.Foreground, 0, 0, OnForeground);
        if (!needed) { _foreground?.Dispose(); _foreground = null; }

        // Show Desktop while the desktop is already in front raises only minimize events.
        if (_desktop.Count > 0 && _minimize is null) _minimize = new WinEventHook(WinEventHook.MinimizeStart, WinEventHook.MinimizeEnd, 0, 0, (_, _) => ScheduleRechecks());
        if (_desktop.Count == 0) { _minimize?.Dispose(); _minimize = null; }
    }

    /// <summary>
    /// Puts every note where it belongs for the window that is in front right now. Asking Windows, rather
    /// than trusting the event, avoids acting on an event that is already out of date.
    /// </summary>
    private void Arrange()
    {
        var active = _pins.GetValueOrDefault(GetForegroundWindow());
        foreach (var t in _trackers.Values.ToList())
            if (active?.Tracker == t) t.RaiseBehind(active); else t.Sync();
        PlaceDesktopNotes();
    }

    private void OnForeground(uint _, nint hwnd)
    {
        Arrange();
        ScheduleRechecks();
    }

    private async void ScheduleRechecks()
    {
        var mine = ++_recheck;
        foreach (var delay in RecheckDelays)
        {
            await Task.Delay(delay); // resumes on the UI thread
            if (mine != _recheck || (_desktop.Count == 0 && _trackers.Count == 0)) return;
            Arrange();
        }
    }

    public void Dispose()
    {
        _recheck++;
        foreach (var p in _pins.Values.ToList()) p.Dispose();
        foreach (var t in _trackers.Values.ToList()) Drop(t);
        _desktop.Clear();
        UpdateHooks();
    }
}
