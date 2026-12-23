using System.Collections.Immutable;

namespace Anchor.Core.Models;

/// <summary>Where the caret should go after an edit.</summary>
public readonly record struct CaretPosition(Guid BlockId, int Offset);

/// <summary>
/// The content of a note: an ordered, immutable list of blocks shared by both modes.
/// Every edit returns a new document, which makes undo and background saving safe.
/// </summary>
public sealed class NoteDocument : IEquatable<NoteDocument>
{
    public static NoteDocument Empty() => new([DocumentBlock.New()]);

    public ImmutableArray<DocumentBlock> Blocks { get; }

    public NoteDocument(IEnumerable<DocumentBlock> blocks)
    {
        var unique = WithUniqueIds(blocks.ToList());
        Blocks = unique.Count == 0 ? [DocumentBlock.New()] : [.. unique];
    }

    public static NoteDocument FromText(string text) => new(SplitLines(text).Select(DocumentBlock.New));

    public static string[] SplitLines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    public string ToPlainText() => string.Join("\n", Blocks.Select(b => b.Text));

    public IEnumerable<DocumentBlock> Tasks => Blocks.Where(b => !b.Spacer);

    public (int Done, int Total) Progress
    {
        get
        {
            var tasks = Tasks.Where(t => !t.IsBlank).ToList();
            return (tasks.Count(t => t.Done), tasks.Count);
        }
    }

    public bool IsBlank => Blocks.All(b => b.IsBlank);

    public int IndexOf(Guid id)
    {
        for (var i = 0; i < Blocks.Length; i++) if (Blocks[i].Id == id) return i;
        return -1;
    }

    // ---- Mode conversion: only the spacer marks change, so nothing can be lost ----

    /// <summary>Blank lines become hidden spacers. A completely blank note offers one empty task.</summary>
    public NoteDocument ForChecklist()
    {
        var blocks = Blocks.Select(b => b with { Spacer = b.IsBlank }).ToList();
        if (blocks.All(b => b.Spacer)) blocks[0] = blocks[0] with { Spacer = false };
        return new NoteDocument(blocks);
    }

    /// <summary>All blocks become lines again. Completion is kept on each block for the next conversion.</summary>
    public NoteDocument ForNote() => new(Blocks.Select(b => b with { Spacer = false }));

    // ---- Checklist edits ----

    public NoteDocument Replace(DocumentBlock block)
    {
        var i = IndexOf(block.Id);
        return i < 0 || Blocks[i].Equals(block) ? this : new NoteDocument(Blocks.SetItem(i, block));
    }

    public NoteDocument SetDone(Guid id, bool done)
    {
        var i = IndexOf(id);
        return i < 0 ? this : Replace(Blocks[i] with { Done = done });
    }

    /// <summary>
    /// Enter inside a task. The first part keeps the ID and completion. At the very start of a
    /// non-empty task, an empty task is inserted above instead, so the text keeps its identity.
    /// </summary>
    public (NoteDocument Document, CaretPosition Caret) Split(Guid id, int offset)
    {
        var i = IndexOf(id);
        if (i < 0) return (this, new CaretPosition(id, 0));
        var block = Blocks[i];
        offset = Math.Clamp(offset, 0, block.Text.Length);
        if (offset == 0 && block.Text.Length > 0)
            return (new NoteDocument(Blocks.Insert(i, DocumentBlock.New())), new CaretPosition(id, 0));

        var rest = block.Slice(offset, block.Text.Length) with { Id = Guid.NewGuid(), Done = false };
        return (new NoteDocument(Blocks.SetItem(i, block.Slice(0, offset)).Insert(i + 1, rest)), new CaretPosition(rest.Id, 0));
    }

    /// <summary>Backspace at the start of a task: its text joins the end of <paramref name="previousId"/>.</summary>
    public (NoteDocument Document, CaretPosition Caret) Join(Guid previousId, Guid id)
    {
        int p = IndexOf(previousId), i = IndexOf(id);
        if (p < 0 || i < 0 || p == i) return (this, new CaretPosition(id, 0));
        var caret = new CaretPosition(previousId, Blocks[p].Text.Length);
        return (new NoteDocument(Blocks.SetItem(p, Blocks[p].Append(Blocks[i])).RemoveAt(i)), caret);
    }

    public NoteDocument InsertTaskAfter(Guid? id, DocumentBlock task)
    {
        var i = id is { } known ? IndexOf(known) : Blocks.Length - 1;
        return new NoteDocument(Blocks.Insert(i + 1, task with { Spacer = false }));
    }

    public NoteDocument Remove(Guid id)
    {
        var i = IndexOf(id);
        return i < 0 ? this : EnsureTask(Blocks.RemoveAt(i));
    }

    public NoteDocument ClearDone() =>
        Tasks.Any(t => t.Done) ? EnsureTask(Blocks.Where(b => b.Spacer || !b.Done)) : this;

    /// <summary>
    /// Moves a task to a new position among the tasks. Blank lines keep their own positions,
    /// so the note's spacing does not shift when tasks are reordered.
    /// </summary>
    public NoteDocument MoveTask(Guid id, int newTaskIndex)
    {
        var tasks = Tasks.ToList();
        var from = tasks.FindIndex(t => t.Id == id);
        if (from < 0) return this;
        newTaskIndex = Math.Clamp(newTaskIndex, 0, tasks.Count - 1);
        if (newTaskIndex == from) return this;
        var moved = tasks[from];
        tasks.RemoveAt(from);
        tasks.Insert(newTaskIndex, moved);
        var next = 0;
        return new NoteDocument(Blocks.Select(b => b.Spacer ? b : tasks[next++]));
    }

    /// <summary>Inserts pasted blocks at a caret position, joining the first and last with the surrounding text.</summary>
    public (NoteDocument Document, CaretPosition Caret) InsertBlocks(CaretPosition at, IReadOnlyList<DocumentBlock> pasted)
    {
        var i = IndexOf(at.BlockId);
        if (i < 0 || pasted.Count == 0) return (this, at);
        var host = Blocks[i];
        var offset = Math.Clamp(at.Offset, 0, host.Text.Length);
        var tail = host.Slice(offset, host.Text.Length);
        // Pasted text gets fresh IDs, so pasting a copy of a line never steals the original's identity.
        var lines = pasted.Select(b => b with { Id = Guid.NewGuid(), Done = false, Spacer = false }).ToList();
        lines[0] = host.Slice(0, offset).Append(lines[0]);
        var caret = new CaretPosition(lines[^1].Id, lines[^1].Text.Length);
        lines[^1] = lines[^1].Append(tail);
        return (new NoteDocument(Blocks.RemoveAt(i).InsertRange(i, lines)), caret);
    }

    /// <summary>A copy with fresh IDs, for duplicating a note.</summary>
    public NoteDocument Duplicate() => new(Blocks.Select(b => b with { Id = Guid.NewGuid() }));

    private static NoteDocument EnsureTask(IEnumerable<DocumentBlock> blocks)
    {
        var list = blocks.ToList();
        if (list.All(b => b.Spacer)) list.Add(DocumentBlock.New());
        return new NoteDocument(list);
    }

    /// <summary>
    /// The rich text editor copies a paragraph's ID when Enter splits it. The first non-empty
    /// piece keeps the ID and completion; the others become new blocks.
    /// </summary>
    private static List<DocumentBlock> WithUniqueIds(List<DocumentBlock> blocks)
    {
        var seen = new HashSet<Guid>();
        if (blocks.All(b => b.Id != Guid.Empty && seen.Add(b.Id))) return blocks;

        var owner = new Dictionary<Guid, int>();
        for (var i = 0; i < blocks.Count; i++)
            if (!owner.TryGetValue(blocks[i].Id, out var o) || (blocks[o].Text.Length == 0 && blocks[i].Text.Length > 0))
                owner[blocks[i].Id] = i;
        for (var i = 0; i < blocks.Count; i++)
            if (blocks[i].Id == Guid.Empty || owner[blocks[i].Id] != i)
                blocks[i] = blocks[i] with { Id = Guid.NewGuid(), Done = false };
        return blocks;
    }

    public bool Equals(NoteDocument? other) =>
        other is not null && (ReferenceEquals(this, other) || Blocks.AsSpan().SequenceEqual(other.Blocks.AsSpan()));

    public override bool Equals(object? obj) => Equals(obj as NoteDocument);

    public override int GetHashCode() => HashCode.Combine(Blocks.Length, Blocks[0]);
}
