using Anchor.Core.Models;

namespace Anchor.Core.Services;

public sealed record EditState(NoteDocument Document, NoteKind Kind, CaretPosition? Caret, InkDocument Ink);

/// <summary>
/// Undo and redo for one note, as snapshots. Snapshots share unchanged blocks and strokes, so they are cheap,
/// and because they include the mode and the handwriting, one history covers typing, conversion and ink in the order they happened.
/// </summary>
public sealed class UndoHistory(EditState initial)
{
    private const int Limit = 200;
    private readonly LinkedList<EditState> _undo = [];
    private readonly Stack<EditState> _redo = [];

    public EditState Current { get; private set; } = initial;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Records a new state. Returns false if nothing but the caret changed.</summary>
    public bool Commit(EditState next)
    {
        if (next.Kind == Current.Kind && ReferenceEquals(next.Ink, Current.Ink) && next.Document.Equals(Current.Document))
        {
            Current = Current with { Caret = next.Caret };
            return false;
        }
        _undo.AddLast(Current);
        if (_undo.Count > Limit) _undo.RemoveFirst();
        _redo.Clear();
        Current = next;
        return true;
    }

    public EditState? Undo()
    {
        if (_undo.Last is not { } last) return null;
        _undo.RemoveLast();
        _redo.Push(Current);
        return Current = last.Value;
    }

    public EditState? Redo()
    {
        if (!_redo.TryPop(out var next)) return null;
        _undo.AddLast(Current);
        return Current = next;
    }
}
