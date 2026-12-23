using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Anchor.TestTarget;

/// <summary>Stands in for "some other application" in the Windows tests. Driven by commands on standard input.</summary>
static class Program
{
    [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint f);
    [DllImport("kernel32")] static extern bool TerminateProcess(nint process, uint code);

    [STAThread]
    static void Main(string[] args)
    {
        var w = new Window { Title = args[0], Left = 160, Top = 120, Width = 640, Height = 440, ShowActivated = false, Background = Brushes.SlateGray, Content = new TextBlock { Text = args[0], FontSize = 24, Margin = new(16) } };
        w.SourceInitialized += (_, _) => { Console.WriteLine(new WindowInteropHelper(w).Handle); Console.Out.Flush(); };
        var app = new Application();
        new Thread(() =>
        {
            while (Console.ReadLine() is { } line)
            {
                var p = line.Split(' ');
                if (p[0] == "crash") TerminateProcess(-1, 1);
                w.Dispatcher.BeginInvoke(() =>
                {
                    var h = new WindowInteropHelper(w).Handle;
                    switch (p[0])
                    {
                        case "move": SetWindowPos(h, 0, int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), 0x14); break;
                        case "min": w.WindowState = WindowState.Minimized; break;
                        case "max": w.WindowState = WindowState.Maximized; break;
                        case "restore": w.WindowState = WindowState.Normal; break;
                        case "hide": w.Hide(); break;
                        case "show": w.Show(); break;
                        case "front": SetForegroundWindow(h); break;
                        case "raise": SetWindowPos(h, 0, 0, 0, 0, 0, 0x13); break;
                        case "hang": Thread.Sleep(int.Parse(p[1])); break;
                        case "close": w.Close(); break;
                        case "dialog": var d = new Window { Owner = w, Title = "dialog", Width = 400, Height = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner }; d.Show(); d.Activate(); break;
                    }
                });
            }
            Environment.Exit(0); // the test process is gone
        }) { IsBackground = true }.Start();
        app.Run(w);
    }
}
