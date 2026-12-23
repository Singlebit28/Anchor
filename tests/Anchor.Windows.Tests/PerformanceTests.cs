using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Anchor.Core.Models;
using Anchor.Infrastructure.Database;
using Xunit.Abstractions;

namespace Anchor.Windows.Tests;

/// <summary>Measures a published build. Set ANCHOR_PERF=1 and ANCHOR_EXE. It reports numbers; the targets are judged in docs/testing.md.</summary>
public class PerformanceTests(ITestOutputHelper output)
{
    private sealed class PerfAttribute : TheoryAttribute { public PerfAttribute() { if (Environment.GetEnvironmentVariable("ANCHOR_PERF") != "1") Skip = "Set ANCHOR_PERF=1 to measure."; } }

    private static Note Sample(int i, bool open, int lines = 12) => new Note
    {
        Id = Guid.NewGuid(), Title = $"Note {i}", Created = DateTimeOffset.UtcNow, Modified = DateTimeOffset.UtcNow, IsOpen = open,
        Document = NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, lines).Select(l => $"Line {l} of a perfectly ordinary note"))),
    }.WithKind(i % 3 == 0 ? NoteKind.Checklist : NoteKind.Text);

    [Perf, InlineData(1, 1, 12), InlineData(10, 10, 12), InlineData(25, 25, 12), InlineData(1, 100, 12), InlineData(1, 1, 5000)]
    public async Task Resources(int open, int stored, int lines)
    {
        var folder = Directory.CreateTempSubdirectory("anchor-perf-").FullName;
        try
        {
            var db = new NotesDatabase(Path.Combine(folder, "anchor.db"));
            db.Initialize(() => { });
            // i + 1, so that the single-note cases measure a plain note
            new SqliteNoteStore(db).Save([.. Enumerable.Range(0, stored).Select(i => Sample(i + 1, i < open, lines))]);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var starts = new List<double>();
            for (var run = 0; run < 3; run++)
            {
                var clock = Stopwatch.StartNew();
                using var p = Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("ANCHOR_EXE")!, ["--data-dir", folder]) { UseShellExecute = false })!;
                Assert.True(await Ui.Until(() => Visible(p.Id) >= open, 30000), "windows did not appear");
                p.WaitForInputIdle();
                starts.Add(clock.Elapsed.TotalMilliseconds);
                if (run == 2)
                {
                    await Task.Delay(5000); // let start-up work and the daily backup finish
                    p.Refresh();
                    var cpu = p.TotalProcessorTime;
                    await Task.Delay(6000);
                    p.Refresh();
                    var idle = (p.TotalProcessorTime - cpu).TotalMilliseconds / 6000 / Environment.ProcessorCount * 100;
                    output.WriteLine($"open {open}, stored {stored}, lines {lines}: start {string.Join(" / ", starts.Select(s => $"{s:0}"))} ms, working set {p.WorkingSet64 / 1048576.0:0} MB, private {p.PrivateMemorySize64 / 1048576.0:0} MB, idle CPU {idle:0.00} %, handles {p.HandleCount}, USER {Win.GetGuiResources(p.Handle, 1)}, GDI {Win.GetGuiResources(p.Handle, 0)}");
                }
                p.Kill();
                await p.WaitForExitAsync();
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); await Ui.Until(() => { try { Directory.Delete(folder, true); return true; } catch (IOException) { return false; } }); }
    }

    [Perf, InlineData(12), InlineData(5000)]
    public Task Latency(int lines) => AppHost.Run(async app =>
    {
        var times = new List<double>();
        for (var i = 0; i < 12; i++)
        {
            var clock = Stopwatch.StartNew();
            app.Workspace.Create(NoteKind.Text);
            await AppHost.Idle(); // drawn and ready for typing
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        output.WriteLine($"new note: first {times[0]:0} ms, median {times.Order().ElementAt(6):0} ms, worst after first {times.Skip(1).Max():0} ms");

        var note = app.Workspace.Notes[^1];
        note.Edit(NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, lines).Select(l => $"Line {l} of a longer note"))));
        await AppHost.Idle();
        await app.Saved();
        var saves = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            var clock = Stopwatch.StartNew();
            await AppHost.Type(((char)('a' + i)).ToString());
            var typed = clock.Elapsed.TotalMilliseconds;
            var modified = note.Note.Modified;
            await Ui.Until(() => note.Note.Modified > modified, 5000);
            var stamp = note.Note.Modified;
            Assert.True(await Ui.Until(() => app.Store.LoadNotes().First(n => n.Id == note.Id).Modified >= stamp, 5000));
            saves.Add(clock.Elapsed.TotalMilliseconds);
            output.WriteLine($"{lines} lines: keystroke handled in {typed:0} ms, stored after {saves[^1]:0} ms");
        }
        var switching = Stopwatch.StartNew();
        note.ToggleChecklist();
        await AppHost.Idle();
        output.WriteLine($"{lines} lines: switch to checklist {switching.ElapsedMilliseconds} ms");
    });

    private static int Visible(int pid) { var n = 0; EnumWindows((h, _) => { GetWindowThreadProcessId(h, out var o); if (o == pid && Win.IsWindowVisible(h)) { Win.GetWindowRect(h, out var r); if (r.R - r.L > 100) n++; } return true; }, 0); return n; }
    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);
}
