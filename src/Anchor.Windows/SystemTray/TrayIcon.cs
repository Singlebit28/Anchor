using System.Runtime.InteropServices;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.SystemTray;

/// <summary>The notification area icon. Explorer forgets icons when it restarts, so it is added again then.</summary>
public sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 1, Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private readonly nint _window, _icon;
    private readonly bool _ownsIcon;
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly string _tip;

    public event Action? Activated;
    public event Action? MenuRequested;
    public event Action? ExplorerRestarted;

    public TrayIcon(nint window, string exePath, string tip)
    {
        (_window, _tip) = (window, tip);
        _ownsIcon = PrivateExtractIconsW(exePath, 0, 32, 32, out _icon, 0, 1, 0) is > 0 and not uint.MaxValue && _icon != 0;
        Show();
    }

    /// <summary>A normal Windows notification, used only for things the user must know.</summary>
    public void Notify(string title, string text)
    {
        var d = Data();
        d.Flags |= 0x10;
        (d.InfoTitle, d.Info) = (title.Length > 63 ? title[..63] : title, text.Length > 255 ? text[..255] : text);
        Shell_NotifyIconW(Modify, ref d);
    }

    public bool HandleMessage(int message, nint lParam)
    {
        if (message == _taskbarCreated) { Show(); ExplorerRestarted?.Invoke(); return false; }
        if (message != Callback) return false;
        switch ((int)(lParam & 0xFFFF))
        {
            case 0x400 or 0x401: Activated?.Invoke(); break; // NIN_SELECT, NIN_KEYSELECT
            case 0x7B: MenuRequested?.Invoke(); break;       // WM_CONTEXTMENU
        }
        return true;
    }

    private void Show()
    {
        Send(Add);
        var d = Data();
        d.Version = 4;
        Shell_NotifyIconW(SetVersion, ref d);
    }

    private void Send(uint message) { var d = Data(); Shell_NotifyIconW(message, ref d); }

    private NOTIFYICONDATA Data() => new()
    {
        Size = Marshal.SizeOf<NOTIFYICONDATA>(), Hwnd = _window, Id = 1, Flags = 0x1 | 0x2 | 0x4 | 0x80, CallbackMessage = Callback, Icon = _icon,
        Tip = _tip.Length > 127 ? _tip[..127] : _tip, Info = "", InfoTitle = "",
    };

    public void Dispose()
    {
        Send(Delete);
        if (_ownsIcon) DestroyIcon(_icon);
    }
}
