using System.Runtime.InteropServices;
using Anchor.Core.Pinning;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Display;

public static class Monitors
{
    public static IReadOnlyList<MonitorInfo> All()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
                list.Add(new MonitorInfo(info.Device, info.Work.ToPixelRect(), scale, (info.Flags & 1) != 0));
            }
            return true;
        }, 0);
        // While displays are being reconfigured Windows can briefly report none.
        return list.Count > 0 ? list : [new MonitorInfo("", new PixelRect(0, 0, 1280, 720), 1, true)];
    }

    internal static PixelRect ToPixelRect(this RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}
