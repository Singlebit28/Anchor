using System.Runtime.InteropServices;
using Anchor.Core.Models;
using Anchor.Core.Pinning;
using Anchor.Windows.Display;
using Anchor.Windows.WindowTracking;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Pinning;

/// <summary>Applies pin modes to one note's real window.</summary>
public sealed class NotePin : IPinDriver, IDisposable
{
    private readonly PinningService _service;
    private bool _onDesktop, _placing, _dragging, _targetShown = true, _hidden;

    internal NotePin(PinningService service, nint handle) => (_service, Handle) = (service, handle);

    public nint Handle { get; }
    internal TargetTracker? Tracker { get; private set; }

    /// <summary>Where the note sits on its target. Set it before attaching to restore an earlier position.</summary>
    public AttachOffset? Offset { get; set; }

    /// <summary>The attached window closed. The note is already floating again when this is raised.</summary>
    public event Action? TargetLost;

    /// <summary>The user chose to hide the note. It stays hidden even if its target comes back.</summary>
    public bool Hidden
    {
        get => _hidden;
        set { _hidden = value; ApplyVisibility(); }
    }

    // ---- IPinDriver ----

    public void ResetToFloating()
    {
        if (Tracker is { } t) { Tracker = null; _service.Detach(this, t); }
        if (_onDesktop) { _onDesktop = false; _service.RemoveDesktop(this); }
        _targetShown = true;
        if (!IsWindow(Handle)) return;
        SetTaskbarPresence(true);
        ChangeStyle(Handle, GWL_STYLE, WS_MINIMIZEBOX, WS_MAXIMIZEBOX);
        if (HasExStyle(Handle, WS_EX_TOPMOST)) SetZ(HWND_NOTOPMOST);
        ApplyVisibility();
    }

    public string? TryApply(PinMode mode, nint target)
    {
        switch (mode)
        {
            case PinMode.AlwaysOnTop:
                return SetZ(HWND_TOPMOST) ? null : "Windows did not allow this note to stay on top.";

            case PinMode.Desktop:
                SetTaskbarPresence(false);
                ChangeStyle(Handle, GWL_STYLE, 0, WS_MINIMIZEBOX | WS_MAXIMIZEBOX); // Show Desktop minimizes windows that have a minimize box
                if (IsIconic(Handle)) ShowWindow(Handle, SW_SHOWNOACTIVATE);
                _onDesktop = true;
                if (!PlaceAtBottom()) return "Windows did not allow this note to be placed on the desktop.";
                _service.AddDesktop(this);
                return null;

            case PinMode.Window:
                if (WindowFinder.Inspect(target) is null && !IsIconic(target)) return "That window has closed or cannot be used.";
                var frame = WindowFinder.VisibleFrame(target);
                var note = Bounds;
                if (Offset is null)
                    Offset = !IsIconic(target) && frame.OverlapArea(note) >= (long)note.Width * note.Height / 2
                        ? Placement.OffsetFrom(frame, note, Scale)
                        : new AttachOffset(FromRight: true, FromBottom: false, 24, 72);
                SetTaskbarPresence(false);
                ChangeStyle(Handle, GWL_STYLE, 0, WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
                Tracker = _service.Attach(this, target);
                Tracker.Sync();
                return Tracker is null ? "That window has closed." : null;

            default: return null;
        }
    }

    /// <summary>Pass the note's window messages through here. Returns true if the message must go no further.</summary>
    public bool HandleMessage(int message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x0046 when _onDesktop && !_placing: // WM_WINDOWPOSCHANGING: clicking a desktop note must not raise it
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                pos.Flags |= SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, false);
                break;
            case 0x0112 when (wParam & 0xFFF0) == 0xF020 && (_onDesktop || Tracker is not null): // SC_MINIMIZE
                return true;
            case 0x0231: _dragging = true; break; // WM_ENTERSIZEMOVE
            case 0x0232: // WM_EXITSIZEMOVE
                _dragging = false;
                RememberOffset();
                break;
        }
        return false;
    }

    /// <summary>Call after moving an attached note from code, for example with the keyboard.</summary>
    public void RememberOffset()
    {
        if (Tracker is { IsAlive: true, IsShown: true } t) Offset = Placement.OffsetFrom(WindowFinder.VisibleFrame(t.Target), Bounds, Scale);
    }

    /// <summary>Re-checks position and depth, for example after the note's scaling changed.</summary>
    public void Refresh() => Tracker?.Sync();

    /// <summary>
    /// The user asked for this note: puts it in front of everything, together with the window it is pinned to.
    /// A desktop note goes back down once another program comes to the front. Returns false if the note cannot
    /// be seen now, because its window is hidden or still being restored; it then appears with that window.
    /// </summary>
    public bool BringToFront(bool restoreTarget = true)
    {
        if (Tracker is { IsShown: false } t)
        {
            if (restoreTarget && IsIconic(t.Target)) ShowWindowAsync(t.Target, SW_RESTORE); // asynchronous: a hung target cannot block us
            return false;
        }
        var topmost = HasExStyle(Handle, WS_EX_TOPMOST);
        SetZ(HWND_TOPMOST); // Windows ignores a plain "to the top" while another program is in front
        if (!topmost) SetZ(HWND_NOTOPMOST);
        Tracker?.RaiseBehind(this);
        if (_onDesktop) _service.OnDesktopNoteLifted();
        return true;
    }

    // ---- Called by the service and tracker ----

    internal void Follow(PixelRect target, IReadOnlyList<MonitorInfo> monitors)
    {
        if (_dragging || Offset is null) return;
        var now = Bounds;
        var wanted = Placement.Attached(target, Offset, now.Width, now.Height, Scale, monitors);
        if (wanted.Left != now.Left || wanted.Top != now.Top)
            SetWindowPos(Handle, 0, wanted.Left, wanted.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    internal void SetTargetShown(bool shown) { _targetShown = shown; ApplyVisibility(); }

    internal void OnTargetLost()
    {
        Tracker = null;
        ResetToFloating();
        TargetLost?.Invoke();
    }

    internal bool PlaceAtBottom()
    {
        if (HasExStyle(Handle, WS_EX_TOPMOST)) SetZ(HWND_NOTOPMOST);
        return SetZ(HWND_BOTTOM);
    }

    internal void PlaceAbove(nint window)
    {
        SetZ(GetWindow(window, GW_HWNDPREV));
        if (IsBelow(window)) SetZ(HWND_TOPMOST); // the shell kept its place; undone by PlaceAtBottom
    }

    private bool IsBelow(nint window)
    {
        for (var h = GetWindow(Handle, GW_HWNDPREV); h != 0; h = GetWindow(h, GW_HWNDPREV)) if (h == window) return true;
        return false;
    }

    // ---- Helpers ----

    public PixelRect Bounds { get { GetWindowRect(Handle, out var r); return r.ToPixelRect(); } }

    public double Scale => Math.Max(GetDpiForWindow(Handle), 96) / 96.0;

    private bool SetZ(nint after)
    {
        _placing = true;
        try { return SetWindowPos(Handle, after, 0, 0, 0, 0, ZOrderOnly); }
        finally { _placing = false; }
    }

    private void ApplyVisibility()
    {
        var show = !_hidden && _targetShown;
        if (IsWindow(Handle) && IsWindowVisible(Handle) != show) ShowWindow(Handle, show ? SW_SHOWNA : SW_HIDE);
    }

    /// <summary>The taskbar only notices this change when the window is shown again, hence the brief hide.</summary>
    private void SetTaskbarPresence(bool present)
    {
        if (HasExStyle(Handle, WS_EX_TOOLWINDOW) != present) return;
        var visible = IsWindowVisible(Handle);
        var active = GetForegroundWindow() == Handle;
        if (visible) ShowWindow(Handle, SW_HIDE);
        ChangeStyle(Handle, GWL_EXSTYLE, present ? WS_EX_APPWINDOW : WS_EX_TOOLWINDOW, present ? WS_EX_TOOLWINDOW : WS_EX_APPWINDOW);
        if (!visible) return;
        ShowWindow(Handle, SW_SHOWNA);
        if (active) SetForegroundWindow(Handle); // we had the focus a moment ago, so this takes it from nobody
    }

    public void Dispose()
    {
        if (Tracker is { } t) { Tracker = null; _service.Detach(this, t); }
        if (_onDesktop) { _onDesktop = false; _service.RemoveDesktop(this); }
        _service.Unregister(this);
    }
}
