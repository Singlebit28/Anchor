using System.Diagnostics;
using System.IO;
using Anchor.Core.Models;
using Anchor.Windows.Native;
using Anchor.Windows.Pinning;
using Anchor.Windows.WindowTracking;
using Xunit.Abstractions;

namespace Anchor.Windows.Tests;

/// <summary>
/// Opt-in: set ANCHOR_REAL_APPS=1. Opens real programs with throwaway profiles and touches only the
/// windows that appeared because of that. They are closed politely with WM_CLOSE, never by process name.
/// </summary>
public class RealAppTests(ITestOutputHelper output)
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

    public static TheoryData<string> Apps => ["Chrome", "Edge", "VS Code", "File Explorer"];

    private static (string Exe, string File, string Args)? Command(string app, string temp) => app switch
    {
        "Chrome" => (Path.Combine(Pf, @"Google\Chrome\Application\chrome.exe"), "chrome.exe", $"--user-data-dir=\"{temp}\" --no-first-run --no-default-browser-check --new-window about:blank"),
        "Edge" => (Path.Combine(Pf86, @"Microsoft\Edge\Application\msedge.exe"), "msedge.exe", $"--user-data-dir=\"{temp}\" --no-first-run --no-default-browser-check --new-window about:blank"),
        "VS Code" => (Path.Combine(Local, @"Programs\Microsoft VS Code\Code.exe"), "Code.exe", $"--user-data-dir \"{temp}\" --extensions-dir \"{temp}\\ext\" --new-window --skip-welcome --disable-telemetry"),
        "File Explorer" => (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "explorer.exe", $"\"{temp}\""),
        _ => null,
    };

    private static async Task<nint> Open((string Exe, string File, string Args) c)
    {
        var before = WindowFinder.List().Select(w => w.Handle).ToHashSet();
        using var p = Process.Start(new ProcessStartInfo(c.Exe, c.Args) { UseShellExecute = false });
        nint found = 0;
        Assert.True(await Ui.Until(() => (found = WindowFinder.List().FirstOrDefault(w => !before.Contains(w.Handle) && w.AppFile.Equals(c.File, StringComparison.OrdinalIgnoreCase))?.Handle ?? 0) != 0, 15000), "no new window appeared");
        await Task.Delay(700); // let it settle its own size
        return found;
    }

    private static void Move(nint h, int x, int y, int w, int hh) => Win.SetWindowPos(h, 0, x, y, w, hh, 0x4014);

    [RealApps, MemberData(nameof(Apps))]
    public Task Notes_follow_two_windows_of_a_real_app_independently(string app) => Ui.Run(async () =>
    {
        var temp = Directory.CreateTempSubdirectory("anchor-app-").FullName;
        var second = Directory.CreateDirectory(Path.Combine(temp, "second")).FullName;
        var command = Command(app, temp)!.Value;
        if (!File.Exists(command.Exe)) { output.WriteLine($"{app}: not installed, untested"); return; }
        var opened = new List<nint>();
        using var service = new PinningService();
        try
        {
            opened.Add(await Open(command));
            opened.Add(await Open(app == "File Explorer" ? command with { Args = $"\"{second}\"" } : command));
            var (a, b) = (opened[0], opened[1]);
            Move(a, 100, 80, 900, 650); Move(b, 500, 200, 900, 650); await Task.Delay(500);
            using var na = new TestNote(service); using var nb = new TestNote(service);
            Assert.Null(na.State.Change(PinMode.Window, a).Problem);
            Assert.Null(nb.State.Change(PinMode.Window, b).Problem);
            await Task.Delay(300);

            // Compare with what the app really did: some programs adjust the size or place they are given.
            (int L, int T) Gap() { Win.GetWindowRect(a, out var r); return (na.Position.L - r.L, na.Position.T - r.T); }
            var (gap, start, other) = (Gap(), na.Position, nb.Position);
            Move(a, 220, 140, 900, 650);
            Assert.True(await Ui.Until(() => na.Position != start && Gap() == gap), $"move: gap {gap} -> {Gap()}");
            Assert.Equal(other, nb.Position);
            Move(a, 220, 140, 1100, 700); await Task.Delay(400);
            Assert.Equal(gap, Gap());

            await Win.EarnFocusRights(); Win.SetForegroundWindow(a);
            Assert.True(await Ui.Until(() => Win.GetForegroundWindow() == a && Win.Z(na.Handle) < Win.Z(a) && Win.Z(a) < Win.Z(b) && Win.Z(a) < Win.Z(nb.Handle)), "A in front: only A's note above it");
            await Task.Delay(700); // the checks that follow a foreground change are over, so they cannot hide a fault
            for (var i = 0; i < 3; i++)
            {
                Win.GetWindowRect(a, out var r);
                await Win.Drag(a, (r.L + 700, r.T + 450 + i * 40), (r.L + 700, r.T + 450 + i * 40)); await Task.Delay(300);
                Assert.True(na.Visible && Win.Z(na.Handle) < Win.Z(a) && Win.Z(a) < Win.Z(nb.Handle), $"click {i} inside A: note {Win.Z(na.Handle)}, window {Win.Z(a)}");
            }
            Win.SetForegroundWindow(b); await Win.EarnFocusRights(); Win.SetForegroundWindow(b);
            Assert.True(await Ui.Until(() => Win.Z(nb.Handle) < Win.Z(b) && Win.Z(b) < Win.Z(na.Handle) && Win.Z(na.Handle) < Win.Z(a)), "B in front: covers A's note");

            Win.ShowWindow(a, 6);
            Assert.True(await Ui.Until(() => !na.Visible) && nb.Visible, "minimize");
            Win.ShowWindow(a, 9);
            Assert.True(await Ui.Until(() => na.Visible && Win.Z(na.Handle) < Win.Z(a)), "restore");
            Win.ShowWindow(a, 3);
            Assert.True(await Ui.Until(() => Win.Z(na.Handle) < Win.Z(a) && na.Visible), "maximize"); await Task.Delay(300);
            Win.ShowWindow(a, 9); await Task.Delay(300);

            Win.PostMessageW(a, 0x10, 0, 0);
            Assert.True(await Ui.Until(() => na.Lost == 1 && na.Visible, 6000), "close");
            Assert.Equal((0, PinMode.Window), (nb.Lost, nb.State.Mode));
            output.WriteLine($"{app}: passed");
        }
        finally
        {
            foreach (var h in opened.Where(Win.IsWindow)) Win.PostMessageW(h, 0x10, 0, 0);
            await Ui.Until(() => !opened.Any(Win.IsWindow), 6000);
            await Task.Delay(800);
            try { Directory.Delete(temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the app may still be closing its files
        }
        Assert.Equal(0, WinEventHook.ActiveCount);
    });

    [RealApps, MemberData(nameof(Apps))]
    public Task Writing_on_a_note_attached_to_a_real_app(string app) => AppHost.Run(async host =>
    {
        var temp = Directory.CreateTempSubdirectory("anchor-app-").FullName;
        var command = Command(app, temp)!.Value;
        if (!File.Exists(command.Exe)) { output.WriteLine($"{app}: not installed, untested"); return; }
        nint opened = 0;
        try
        {
            opened = await Open(command);
            Move(opened, 100, 80, 900, 650);
            await Task.Delay(500);
            await InkTests.DrawWhileAttached(host, opened, app);
            output.WriteLine($"{app}: passed");
        }
        finally
        {
            host.Workspace.CloseAllWindows();
            if (opened != 0) { Win.PostMessageW(opened, 0x10, 0, 0); await Ui.Until(() => !Win.IsWindow(opened), 6000); }
            await Task.Delay(800);
            try { Directory.Delete(temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the app may still be closing its files
        }
    });
}

/// <summary>Reports these tests as skipped, not passed, unless the user asked for them.</summary>
sealed class RealAppsAttribute : TheoryAttribute
{
    public RealAppsAttribute() { if (Environment.GetEnvironmentVariable("ANCHOR_REAL_APPS") != "1") Skip = "Opens Chrome, Edge, VS Code and File Explorer. Set ANCHOR_REAL_APPS=1 to run."; }
}
