using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.UnitTests;

public class UndoTests
{
    [Fact]
    public void Undo_and_redo_cross_a_mode_conversion()
    {
        var text = NoteDocument.FromText("a\n\nb");
        var h = new UndoHistory(new(text, NoteKind.Text, null, InkDocument.Empty));
        var list = text.ForChecklist();
        Assert.True(h.Commit(new(list, NoteKind.Checklist, null, InkDocument.Empty)));
        Assert.True(h.Commit(new(list.SetDone(list.Blocks[0].Id, true), NoteKind.Checklist, null, InkDocument.Empty)));
        Assert.False(h.Undo()!.Document.Blocks[0].Done);
        var first = h.Undo()!;
        Assert.Equal((NoteKind.Text, "a\n\nb"), (first.Kind, first.Document.ToPlainText()));
        Assert.Null(h.Undo());
        Assert.Equal(NoteKind.Checklist, h.Redo()!.Kind);
        Assert.True(h.Redo()!.Document.Blocks[0].Done);
        Assert.Null(h.Redo());
    }

    [Fact]
    public void Unchanged_content_adds_no_step_and_a_new_edit_clears_redo()
    {
        var a = NoteDocument.FromText("a");
        var h = new UndoHistory(new(a, NoteKind.Text, null, InkDocument.Empty));
        Assert.False(h.Commit(new(new NoteDocument(a.Blocks), NoteKind.Text, new(a.Blocks[0].Id, 1), InkDocument.Empty)));
        Assert.False(h.CanUndo);
        h.Commit(new(NoteDocument.FromText("b"), NoteKind.Text, null, InkDocument.Empty));
        h.Undo();
        h.Commit(new(NoteDocument.FromText("c"), NoteKind.Text, null, InkDocument.Empty));
        Assert.False(h.CanRedo);
    }
}

public class ExportTests
{
    private static Note Make(string text, string title = "") => new() { Id = Guid.NewGuid(), Title = title, Document = NoteDocument.FromText(text) };

    [Fact]
    public void Checklists_use_markdown_task_syntax()
    {
        var n = Make("one\n\ntwo", "Shopping").WithKind(NoteKind.Checklist);
        n = n with { Document = n.Document.SetDone(n.Document.Blocks[2].Id, true) };
        Assert.Equal("# Shopping\r\n\r\n- [ ] one\r\n\r\n- [x] two\r\n", NoteExporter.ToMarkdown(n));
        Assert.Equal("Shopping\r\n\r\n[ ] one\r\n\r\n[x] two\r\n", NoteExporter.ToText(n));
    }

    [Fact]
    public void Markdown_keeps_bold_and_escapes_literal_symbols()
    {
        var b = DocumentBlock.New().WithText("a bold *x*", [new(1, 6, TextStyle.Bold | TextStyle.Underline)]);
        Assert.Equal("a **bold** \\*x\\*  \r\n", NoteExporter.ToMarkdown(new Note { Id = Guid.NewGuid(), Document = new([b]) }));
        Assert.StartsWith("\\# not a heading", NoteExporter.ToMarkdown(Make("# not a heading")));
        Assert.StartsWith("1\\. item", NoteExporter.ToMarkdown(Make("1. item")));
    }

    [Theory]
    [InlineData("a/b:c?", "a-b-c-.txt")]
    [InlineData("CON", "Note CON.txt")]
    [InlineData("con.foo", "Note con.foo.txt")]
    [InlineData("...", "Note.txt")]
    public void File_names_are_safe(string title, string expected) =>
        Assert.Equal(expected, NoteExporter.FileName(Make("x", title), ".txt", new HashSet<string>()));

    [Fact]
    public void Repeated_file_names_are_numbered()
    {
        var taken = new HashSet<string>();
        Assert.Equal("a.md", NoteExporter.FileName(Make("", "a"), ".md", taken));
        Assert.Equal("A (2).md", NoteExporter.FileName(Make("", "A"), ".md", taken));
    }
}

public class SaveQueueTests
{
    private sealed class FakeStore : INoteStore
    {
        public readonly List<string> Log = [];
        public readonly Dictionary<Guid, Note> Rows = [];
        public int Failures;
        public int Concurrent, MaxConcurrent;
        public IReadOnlyList<Note> LoadNotes() => [.. Rows.Values];
        public InkDocument LoadInk(Guid note) => Rows[note].Ink;
        public void Save(IReadOnlyCollection<Note> notes)
        {
            MaxConcurrent = Math.Max(MaxConcurrent, Interlocked.Increment(ref Concurrent));
            try
            {
                Thread.Sleep(5);
                if (Failures-- > 0) throw new IOException("disk full");
                foreach (var n in notes) { Rows[n.Id] = n; Log.Add(n.Title); }
            }
            finally { Interlocked.Decrement(ref Concurrent); }
        }
        public void DeletePermanently(IReadOnlyCollection<Guid> ids) { if (Failures-- > 0) throw new IOException("disk full"); foreach (var id in ids) Rows.Remove(id); }
    }

    private static Note N(Guid id, string title) => new() { Id = id, Title = title };

    [Fact]
    public async Task Rapid_edits_end_with_the_newest_and_never_overlap()
    {
        var store = new FakeStore();
        await using var q = new SaveQueue(store);
        var id = Guid.NewGuid();
        var flushes = new List<Task>();
        for (var i = 0; i <= 200; i++) { q.Enqueue(N(id, i.ToString())); if (i % 20 == 0) flushes.Add(q.FlushAsync()); }
        await Task.WhenAll(flushes);
        Assert.True(await q.FlushAsync());
        Assert.Equal("200", store.Rows[id].Title);
        Assert.Equal(store.Log.Select(int.Parse).Order(), store.Log.Select(int.Parse));
        Assert.Equal(1, store.MaxConcurrent);
    }

    [Fact]
    public async Task Saves_by_itself_within_a_second_of_the_last_edit()
    {
        var store = new FakeStore();
        await using var q = new SaveQueue(store);
        var saved = new TaskCompletionSource();
        q.StateChanged += (s, _) => { if (s == SaveState.Saved) saved.TrySetResult(); };
        q.Enqueue(N(Guid.NewGuid(), "x"));
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Continuous_typing_is_still_saved_periodically()
    {
        var store = new FakeStore();
        await using var q = new SaveQueue(store);
        var id = Guid.NewGuid();
        for (var i = 0; i < 26; i++) { q.Enqueue(N(id, i.ToString())); await Task.Delay(100, TestContextToken); }
        Assert.NotEmpty(store.Log);
    }

    [Fact]
    public async Task A_failed_save_is_reported_and_kept_for_retry()
    {
        var store = new FakeStore { Failures = 1 };
        await using var q = new SaveQueue(store);
        var states = new List<SaveState>();
        q.StateChanged += (s, _) => states.Add(s);
        var id = Guid.NewGuid();
        q.Enqueue(N(id, "precious"));
        Assert.False(await q.FlushAsync());
        Assert.Equal([SaveState.Pending, SaveState.Failed], states);
        Assert.True(await q.FlushAsync());
        Assert.Equal("precious", store.Rows[id].Title);
    }

    [Fact]
    public async Task A_pending_save_cannot_resurrect_a_deleted_note()
    {
        var store = new FakeStore();
        await using var q = new SaveQueue(store);
        var id = Guid.NewGuid();
        q.Enqueue(N(id, "gone"));
        await q.DeletePermanentlyAsync([id]);
        await q.FlushAsync();
        Assert.Empty(store.Rows);
    }

    [Fact]
    public async Task A_failed_deletion_keeps_the_unsaved_edit()
    {
        var store = new FakeStore { Failures = 1 };
        await using var q = new SaveQueue(store);
        var id = Guid.NewGuid();
        q.Enqueue(N(id, "still wanted"));
        Assert.False(await q.DeletePermanentlyAsync([id]));
        Assert.True(await q.FlushAsync());
        Assert.Equal("still wanted", store.Rows[id].Title);
    }

    private static CancellationToken TestContextToken => CancellationToken.None;
}
