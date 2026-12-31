using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Anchor.App.Controls;
using Anchor.Core.Models;
using Anchor.Infrastructure.Database;
using Xunit.Abstractions;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.Windows.Tests;

/// <summary>Measures a published build. Set ANCHOR_PERF=1 and ANCHOR_EXE. It reports numbers; the targets are judged in docs/testing.md.</summary>
public class PerformanceTests(ITestOutputHelper output)
{
    private sealed class PerfAttribute : TheoryAttribute { public PerfAttribute() { if (Environment.GetEnvironmentVariable("ANCHOR_PERF") != "1") Skip = "Set ANCHOR_PERF=1 to measure."; } }

    private static Note Sample(int i, bool open, int lines = 12, int strokes = 0, InputMode mode = InputMode.Note) => new Note
    {
        Id = Guid.NewGuid(), Title = $"Note {i}", Created = DateTimeOffset.UtcNow, Modified = DateTimeOffset.UtcNow, IsOpen = open,
        Document = NoteDocument.FromText(string.Join("\n", Enumerable.Range(1, lines).Select(l => $"Line {l} of a perfectly ordinary note"))),
        Input = mode, Ink = strokes == 0 ? InkDocument.Empty : InkDocument.Empty.With([.. Enumerable.Range(0, strokes).Select(Scribble)]),
    }.WithKind(i % 3 == 0 ? NoteKind.Checklist : NoteKind.Text);

    /// <summary>A written letter or so: 40 points in a cell of its own, ten to a line, down the page.</summary>
    private static InkStroke Scribble(int i) => new(Guid.NewGuid(), InkKind.Pen, 0xFF0F6CBD, 2, [.. Letter(i).Select(p => InkPoint.At(p.X, p.Y, 0.5))]) { Anchor = new(Guid.Empty, InkAnchor.Under, null, 0) };
    private static IEnumerable<Point> Letter(int i) => Enumerable.Range(0, 40).Select(k => new Point(14 + i % 10 * 30 + k * 0.6, 300 + i / 10 * 30 + 9 * Math.Sin(k * 0.5 + i)));

    [Perf, InlineData(1, 1, 12), InlineData(10, 10, 12), InlineData(25, 25, 12), InlineData(1, 100, 12), InlineData(1, 1, 5000)]
    public Task Resources(int open, int stored, int lines) => Measure(open, stored, lines, 0, InputMode.Note);

    [Perf, InlineData(1, 1, 0, 0, InputMode.Notepad), InlineData(1, 1, 12, 50, InputMode.Both), InlineData(10, 10, 12, 50, InputMode.Both), InlineData(1, 1, 12, 1000, InputMode.Both), InlineData(1, 1, 12, 5000, InputMode.Both), InlineData(1, 1, 12, 10000, InputMode.Both), InlineData(1, 100, 12, 1000, InputMode.Both)]
    public Task Ink_resources(int open, int stored, int lines, int strokes, InputMode mode) => Measure(open, stored, lines, strokes, mode);

    private async Task Measure(int open, int stored, int lines, int strokes, InputMode mode)
    {
        var folder = Directory.CreateTempSubdirectory("anchor-perf-").FullName;
        try
        {
            var db = new NotesDatabase(Path.Combine(folder, "anchor.db"));
            db.Initialize(() => { });
            // i + 1, so that the single-note cases measure a plain note
            new SqliteNoteStore(db).Save([.. Enumerable.Range(0, stored).Select(i => Sample(i + 1, i < open, lines, strokes, mode))]);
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
                    output.WriteLine($"open {open}, stored {stored}, lines {lines}, strokes {strokes}, {mode}: start {string.Join(" / ", starts.Select(s => $"{s:0}"))} ms, working set {p.WorkingSet64 / 1048576.0:0} MB, private {p.PrivateMemorySize64 / 1048576.0:0} MB, idle CPU {idle:0.00} %, handles {p.HandleCount}, USER {Win.GetGuiResources(p.Handle, 1)}, GDI {Win.GetGuiResources(p.Handle, 0)}");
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

    private static double Ms(Action a) { var t = Stopwatch.StartNew(); a(); return t.Elapsed.TotalMilliseconds; }
    private static string Spread(IEnumerable<double> times) { var o = times.Order().ToList(); return $"median {o[o.Count / 2]:0.0} ms, 95% {o[o.Count * 95 / 100]:0.0} ms, worst {o[^1]:0.0} ms"; }

    /// <summary>Drives the page as its own input does, without a device, so that only Anchor's work is measured.</summary>
    private sealed class Writer(InkSurface page)
    {
        private static MethodInfo M(string name) => typeof(InkSurface).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
        private static readonly MethodInfo Begin = M("Begin"), Continue = M("Continue"), End = M("End");
        public List<double> Moves { get; } = [];
        public List<double> Strokes { get; } = [];

        /// <param name="pause">Milliseconds between points. 0 writes as fast as it can.</param>
        public async Task Write(IReadOnlyList<Point> points, int pause = 0)
        {
            Point View(Point p) => new(p.X, p.Y - page.VerticalOffset);
            Begin.Invoke(page, [this, points[0], View(points[0]), 0.5, false, false]);
            foreach (var p in points.Skip(1))
            {
                Moves.Add(Ms(() => { Continue.Invoke(page, [new List<(Point, float)> { (p, 0.5f) }, View(p)]); page.UpdateLayout(); }));
                if (pause > 0) await Task.Delay(pause);
            }
            var t = Stopwatch.StartNew();
            End.Invoke(page, [true]);
            await AppHost.Idle(); // laid out and drawn
            Strokes.Add(t.Elapsed.TotalMilliseconds);
        }
    }

    [Perf, InlineData(0), InlineData(1000), InlineData(5000), InlineData(10000)]
    public Task Ink_latency(int strokes) => AppHost.Run(async app =>
    {
        var seed = Sample(1, false, 12, strokes, InputMode.Both);
        var size = new FileInfo(app.Paths.Database).Length;
        output.WriteLine($"{strokes} strokes: first save {Ms(() => app.Store.Save([seed])):0} ms");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={app.Paths.Database}")) { c.Open(); using var q = c.CreateCommand(); q.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)"; q.ExecuteNonQuery(); }
        output.WriteLine($"{strokes} strokes: file grew by {(new FileInfo(app.Paths.Database).Length - size) / 1024.0:0} KB; loading {Ms(() => app.Store.LoadInk(seed.Id)):0} ms");
        var n = app.Workspace.Create(NoteKind.Text);
        n.SetInput(InputMode.Both);
        await AppHost.Idle();
        var open = Stopwatch.StartNew();
        n.EditInk(seed.Ink);
        await AppHost.Idle();
        output.WriteLine($"{strokes} strokes: shown after {open.ElapsedMilliseconds} ms");
        await app.Saved();
        var page = (InkSurface)app.WindowOf(n).BodyHost.Content;
        var writer = new Writer(page);
        for (var i = 0; i < 20; i++) await writer.Write([.. Letter(i).Select(p => new Point(p.X, p.Y - 200))]);
        output.WriteLine($"{strokes} strokes: one movement {Spread(writer.Moves)}; finishing a stroke {Spread(writer.Strokes.Skip(1))}");
        output.WriteLine($"{strokes} strokes: saving one more stroke {await Time(app.Saved):0} ms");
        var scroll = new List<double>();
        for (var i = 0; i < 40 && page.VerticalOffset < page.ScrollableHeight; i++) { var t = Stopwatch.StartNew(); page.ScrollTo(0, page.VerticalOffset + 60); await AppHost.Idle(); scroll.Add(t.Elapsed.TotalMilliseconds); }
        if (scroll.Count > 0) output.WriteLine($"{strokes} strokes: scrolling by one step {Spread(scroll)}");
        var typed = new List<double>();
        for (var i = 0; i < 20; i++) typed.Add(await Time(() => AppHost.Type("x")));
        output.WriteLine($"{strokes} strokes: one typed character {Spread(typed)}");
        output.WriteLine($"{strokes} strokes: undo {await Time(async () => { n.Undo(); n.Undo(); await AppHost.Idle(); }):0} ms, erase {await Time(async () => { app.Workspace.Settings.UpdateTools(t => t with { Tool = InkTool.Eraser }); await new Writer(page).Write([new(20, page.VerticalOffset + 30), new(120, page.VerticalOffset + 90), new(220, page.VerticalOffset + 30)]); }):0} ms, heap {GC.GetTotalMemory(true) / 1048576.0:0} MB");
    });

    private static async Task<double> Time(Func<Task> a) { var t = Stopwatch.StartNew(); await a(); return t.Elapsed.TotalMilliseconds; }

    /// <summary>Real time: a letter of 40 points at 100 points a second, a short pause, all the way down the page, with autosave running.</summary>
    [Perf, InlineData(10)]
    public Task Writing_for_minutes(int minutes) => AppHost.Run(async app =>
    {
        var n = app.Workspace.Create(NoteKind.Text);
        n.SetInput(InputMode.Notepad);
        await AppHost.Idle();
        var page = (InkSurface)app.WindowOf(n).BodyHost.Content;
        using var me = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        for (var (minute, i) = (1, 0); minute <= minutes; minute++)
        {
            var writer = new Writer(page);
            me.Refresh();
            var (cpu, gc) = (me.TotalProcessorTime, (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)));
            var from = clock.Elapsed;
            for (; clock.Elapsed.TotalMinutes < minute; i++)
            {
                await writer.Write([.. Letter(i).Select(p => new Point(p.X, p.Y - 280))], 10);
                if (i % 10 == 9) { page.ScrollTo(0, i / 10 * 30 - 150); await Task.Delay(100); }
            }
            me.Refresh();
            output.WriteLine($"minute {minute}: {n.Ink.Count} strokes, movement {Spread(writer.Moves)}, finishing {Spread(writer.Strokes)}, CPU {(me.TotalProcessorTime - cpu) / (clock.Elapsed - from) * 100:0.0} % of one core, collections {GC.CollectionCount(0) - gc.Item1}/{GC.CollectionCount(1) - gc.Item2}/{GC.CollectionCount(2) - gc.Item3}, heap {GC.GetTotalMemory(false) / 1048576.0:0} MB, private {me.PrivateMemorySize64 / 1048576.0:0} MB");
        }
        Assert.True(await app.Saved());
        Assert.Equal(n.Ink.Count, app.Store.LoadInk(n.Id).Count);
        output.WriteLine($"file {new FileInfo(app.Paths.Database).Length / 1024.0:0} KB with {n.Ink.Count} strokes, heap after collection {GC.GetTotalMemory(true) / 1048576.0:0} MB");
    });

    [Perf, InlineData("open and close", 200), InlineData("switch modes", 300)]
    public Task Repeated(string what, int times) => AppHost.Run(async app =>
    {
        var notes = Enumerable.Range(0, 10).Select(i => app.Workspace.Create(NoteKind.Text)).ToList();
        foreach (var n in notes) { n.Edit(NoteDocument.FromText("some text\nand more")); n.SetInput(InputMode.Both); n.EditInk(InkDocument.Empty.With([.. Enumerable.Range(0, 200).Select(Scribble)])); }
        await app.Saved();
        if (what == "open and close") foreach (var n in notes) app.Workspace.CloseNote(n);
        using var me = Process.GetCurrentProcess();
        for (var i = 0; i <= times; i++)
        {
            var n = notes[i % 10];
            if (what == "open and close") { app.Workspace.Open(n); await AppHost.Idle(); app.Workspace.CloseNote(n); await AppHost.Idle(); }
            else { n.SetInput((InputMode)(i / 10 % 3)); await AppHost.Idle(); }
            if (i % (times / 5) != 0) continue;
            await Task.Delay(2500); // WPF holds a closed document for about two seconds
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            me.Refresh();
            output.WriteLine($"{what} {i}: heap {GC.GetTotalMemory(true) / 1048576.0:0.0} MB, private {me.PrivateMemorySize64 / 1048576.0:0} MB, handles {me.HandleCount}, GDI {Win.GetGuiResources(me.Handle, 0)}, USER {Win.GetGuiResources(me.Handle, 1)}");
        }
        Assert.All(notes, n => Assert.Equal(200, app.Store.LoadInk(n.Id).Count));
    });

    private static int Visible(int pid) { var n = 0; EnumWindows((h, _) => { GetWindowThreadProcessId(h, out var o); if (o == pid && Win.IsWindowVisible(h)) { Win.GetWindowRect(h, out var r); if (r.R - r.L > 100) n++; } return true; }, 0); return n; }
    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);
}
