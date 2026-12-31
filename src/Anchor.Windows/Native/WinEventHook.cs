using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Native;

/// <summary>
/// One WinEvent subscription. Windows calls back on the thread that created it, through that thread's
/// message loop, so UI code needs no extra marshalling. Dispose on the same thread.
/// </summary>
public sealed class WinEventHook : IDisposable
{
    public const uint Foreground = 0x0003, MoveSizeEnd = 0x000B, MinimizeStart = 0x0016, MinimizeEnd = 0x0017, Destroy = 0x8001, Show = 0x8002, Hide = 0x8003, Reorder = 0x8004, LocationChange = 0x800B, Cloaked = 0x8017, Uncloaked = 0x8018;

    private static int _active;
    private readonly WinEventProc _callback; // keeps the delegate alive while native code holds a pointer to it
    private nint _handle;

    /// <summary>Hooks not yet released. Tests use it to prove nothing leaks.</summary>
    public static int ActiveCount => _active;

    /// <param name="process">0 for every process.</param>
    /// <param name="handler">Receives the event and window. Only events about whole windows are passed on, and Reorder, which names the container whose windows changed order.</param>
    public WinEventHook(uint first, uint last, uint process, uint thread, Action<uint, nint> handler)
    {
        _callback = (_, ev, hwnd, objectId, childId, _, _) =>
        {
            if (_handle != 0 && hwnd != 0 && (objectId == 0 || ev == Reorder) && childId == 0) handler(ev, hwnd);
        };
        _handle = SetWinEventHook(first, last, 0, _callback, process, thread, 0 /* WINEVENT_OUTOFCONTEXT: nothing is injected */);
        if (_handle == 0) throw new InvalidOperationException("Windows refused the event subscription.");
        _active++;
    }

    public void Dispose()
    {
        if (_handle == 0) return;
        UnhookWinEvent(_handle);
        _handle = 0;
        _active--;
    }
}
