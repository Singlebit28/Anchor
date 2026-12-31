using System.Diagnostics;
using Anchor.Core.Pinning;
using Anchor.Windows.Display;
using Anchor.Windows.Native;
using Anchor.Windows.WindowTracking;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Pinning;

/// <summary>
/// Follows one target window on behalf of every note attached to it. All members run on the UI thread.
/// Hooks are limited to the target's own process and thread, so other programs cost nothing.
/// </summary>
internal sealed class TargetTracker : IDisposable
{
    private readonly List<WinEventHook> _hooks = [];
    private readonly Process? _process; // holding the process handle also stops Windows reusing its ID
    private readonly uint _pid, _tid;
    private bool _disposed;

    public nint Target { get; }
    public List<NotePin> Notes { get; } = [];
    public event Action<TargetTracker>? Lost;

    public TargetTracker(nint target)
    {
        Target = target;
        _tid = GetWindowThreadProcessId(target, out _pid);
        if (_tid == 0) throw new InvalidOperationException("That window has closed.");
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("A UI thread is required.");
        try
        {
            _process = Process.GetProcessById((int)_pid);
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => ui.Post(_ => ReportLost(), null); // raised on a pool thread
            _hooks.Add(new WinEventHook(WinEventHook.MinimizeStart, WinEventHook.MinimizeEnd, _pid, _tid, OnEvent));
            _hooks.Add(new WinEventHook(WinEventHook.MoveSizeEnd, WinEventHook.MoveSizeEnd, _pid, _tid, OnEvent)); // a drag ends by raising the window, after its last move
            _hooks.Add(new WinEventHook(WinEventHook.Destroy, WinEventHook.Reorder, _pid, _tid, OnEvent));
            _hooks.Add(new WinEventHook(WinEventHook.LocationChange, WinEventHook.LocationChange, _pid, _tid, OnEvent));
            _hooks.Add(new WinEventHook(WinEventHook.Cloaked, WinEventHook.Uncloaked, _pid, _tid, OnEvent));
        }
        catch { Dispose(); throw; }
    }

    /// <summary>False if the handle now belongs to nothing, or was reused by a different program.</summary>
    public bool IsAlive => !_disposed && IsWindow(Target) && GetWindowThreadProcessId(Target, out var pid) == _tid && pid == _pid;

    public bool IsShown => IsWindowVisible(Target) && !IsIconic(Target) && !IsCloaked(Target);

    private void OnEvent(uint ev, nint hwnd)
    {
        if (_disposed) return;
        if (ev == WinEventHook.Reorder)
        {
            // Chrome and others raise their window on every click, also when it is already in front. Only the order changed.
            if (hwnd == GetDesktopWindow() && IsAlive) Seat();
            return;
        }
        if (hwnd != Target) return;
        if (ev == WinEventHook.Destroy) { ReportLost(); return; }
        // The minimize event arrives before the window reports itself as minimized.
        Sync(ev == WinEventHook.MinimizeStart ? false : null);
    }

    /// <summary>Brings every attached note in line with the target's visibility, position and depth.</summary>
    public void Sync(bool? shown = null)
    {
        if (!IsAlive) { ReportLost(); return; }
        var visible = shown ?? IsShown;
        if (visible)
        {
            var frame = WindowFinder.VisibleFrame(Target);
            var monitors = Monitors.All();
            foreach (var n in Notes) n.Follow(frame, monitors);
        }
        foreach (var n in Notes) n.SetTargetShown(visible);
        if (visible) Seat();
    }

    /// <summary>Puts the notes directly above the target, below whatever the user is working in.</summary>
    public void Seat()
    {
        var shown = Notes.Where(n => IsWindowVisible(n.Handle)).ToDictionary(n => n.Handle);
        if (shown.Count == 0) return;
        var handles = shown.Keys.ToHashSet();
        var nearby = new List<nint> { Target };
        for (var h = GetWindow(Target, GW_HWNDPREV); h != 0 && nearby.Count <= shown.Count + 1; h = GetWindow(h, GW_HWNDPREV)) nearby.Insert(0, h);
        var topmost = HasExStyle(Target, WS_EX_TOPMOST);
        if (AttachmentStack.IsSeated(nearby, Target, handles) && shown.Keys.All(h => HasExStyle(h, WS_EX_TOPMOST) == topmost)) return;

        var order = AttachmentStack.Order(TopLevelWindows(), handles);
        foreach (var h in order.Where(h => HasExStyle(h, WS_EX_TOPMOST) != topmost)) SetWindowPos(h, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, ZOrderOnly);
        var after = GetWindow(Target, GW_HWNDPREV);
        while (after != 0 && handles.Contains(after)) after = GetWindow(after, GW_HWNDPREV);
        foreach (var h in order) { SetWindowPos(h, after, 0, 0, 0, 0, ZOrderOnly); after = h; }
    }

    /// <summary>
    /// The user clicked a note while another window partly covered the target: raise the target to just
    /// behind its notes, without activating it. Asynchronous, so a hung target cannot block us.
    /// </summary>
    public void RaiseBehind(NotePin active)
    {
        var after = active.Handle;
        foreach (var n in Notes.Where(n => n != active && IsWindowVisible(n.Handle))) { SetWindowPos(n.Handle, after, 0, 0, 0, 0, ZOrderOnly); after = n.Handle; }
        if (GetWindow(after, GW_HWNDNEXT) != Target) SetWindowPos(Target, after, 0, 0, 0, 0, ZOrderOnly | SWP_ASYNCWINDOWPOS);
    }

    private void ReportLost()
    {
        if (!_disposed) Lost?.Invoke(this);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hooks.ForEach(h => h.Dispose());
        _process?.Dispose();
    }
}
