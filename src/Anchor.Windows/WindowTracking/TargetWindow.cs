using System.Diagnostics;
using System.Text;
using Anchor.Core.Pinning;
using Anchor.Windows.Display;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.WindowTracking;

/// <param name="Title">For display in the picker only. Never stored or logged.</param>
/// <param name="AppPath">Full path of the program, used for its icon and name.</param>
public sealed record TargetWindow(nint Handle, string Title, string AppPath, uint ProcessId)
{
    public string AppFile => Path.GetFileName(AppPath);

    public string AppName
    {
        get
        {
            try { if (FileVersionInfo.GetVersionInfo(AppPath).FileDescription is { Length: > 0 } d) return d.Trim(); }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
            return Path.GetFileNameWithoutExtension(AppPath);
        }
    }
}

/// <summary>Finds windows a note can be attached to.</summary>
public static class WindowFinder
{
    private static readonly HashSet<string> SystemClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    /// <summary>Compatible windows, most recently used first. Works on a snapshot, so windows may close at any time.</summary>
    public static IReadOnlyList<TargetWindow> List() => [.. TopLevelWindows().Select(Inspect).OfType<TargetWindow>()];

    /// <summary>Describes a window, or returns null if a note cannot be attached to it.</summary>
    public static TargetWindow? Inspect(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsCloaked(hwnd)) return null;
        if (GetWindow(hwnd, GW_OWNER) != 0 && !HasExStyle(hwnd, WS_EX_APPWINDOW)) return null;
        if (HasExStyle(hwnd, WS_EX_TOOLWINDOW) || (HasExStyle(hwnd, WS_EX_NOACTIVATE) && !HasExStyle(hwnd, WS_EX_APPWINDOW))) return null;
        if (SystemClasses.Contains(ClassName(hwnd))) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        var title = WindowText(hwnd);
        if (string.IsNullOrWhiteSpace(title)) return null;
        return AccessiblePath(pid) is { } path ? new TargetWindow(hwnd, title, path, pid) : null;
    }

    /// <summary>
    /// The program's path, or null if it runs with more rights than we do. Windows would not deliver
    /// that window's events to us, so offering it would only lead to a note that stops following.
    /// </summary>
    private static string? AccessiblePath(uint pid)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return null;
            var known = GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _);
            CloseHandle(token);
            if (!known || (elevated != 0 && !Environment.IsPrivilegedProcess)) return null;
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>
    /// The window's icon, or 0. <paramref name="owned"/> is true if the caller must destroy it.
    /// The timeout stops a hung program from freezing the picker.
    /// </summary>
    public static nint Icon(TargetWindow w, out bool owned)
    {
        owned = false;
        foreach (var kind in new nint[] { 1, 2, 0 })
            if (SendMessageTimeoutW(w.Handle, 0x7F /* WM_GETICON */, kind, 0, 0x2 /* SMTO_ABORTIFHUNG */, 50, out var icon) != 0 && icon != 0) return icon;
        if (GetClassLongPtrW(w.Handle, -14 /* GCLP_HICON */) is var shared and not 0) return shared;
        owned = PrivateExtractIconsW(w.AppPath, 0, 32, 32, out var file, 0, 1, 0) is > 0 and not uint.MaxValue && file != 0;
        return owned ? file : 0;
    }

    public static void ReleaseIcon(nint icon) => DestroyIcon(icon);

    /// <summary>The visible frame. A maximized window's raw rectangle hangs over the screen edges.</summary>
    internal static PixelRect VisibleFrame(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT r, 16) != 0) GetWindowRect(hwnd, out r);
        return r.ToPixelRect();
    }
}
