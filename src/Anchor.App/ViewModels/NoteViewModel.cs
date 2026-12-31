using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.App.ViewModels;

/// <summary>One visible row in checklist mode.</summary>
public sealed partial class TaskViewModel(DocumentBlock block) : ObservableObject
{
    public Guid Id => Block.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(Name))]
    public partial DocumentBlock Block { get; set; } = block;

    public bool IsDone => Block.Done;

    /// <summary>What a screen reader calls this task.</summary>
    public string Name => Block.IsBlank ? "Empty task" : Block.Text;
}

public sealed record Notice(string Text, string? ActionText = null, Action? Action = null, bool IsError = false);

/// <summary>
/// One note: its current snapshot, undo history and what the views show. It knows nothing about windows,
/// so its behaviour can be tested without a screen.
/// </summary>
public sealed partial class NoteViewModel : ObservableObject
{
    private UndoHistory _history;

    public NoteViewModel(Note note)
    {
        Note = note;
        _history = new UndoHistory(new EditState(note.Document, note.Kind, null, note.Ink));
        SyncTasks();
    }

    public Note Note { get; private set; }
    public Guid Id => Note.Id;

    /// <summary>The note changed and needs saving.</summary>
    public event Action<NoteViewModel>? Changed;

    /// <summary>The text must be redrawn because it changed from outside the editor (undo, conversion, paste).</summary>
    public event Action<CaretPosition?>? Reset;

    /// <summary>Asks the open editor to hand over typing it has not reported yet.</summary>
    public event Action? FlushRequested;

    public ObservableCollection<TaskViewModel> Tasks { get; } = [];

    // ---- Shown properties ----

    public string Title
    {
        get => Note.Title;
        set { if (value != Note.Title) Update(Note with { Title = value }, content: true); }
    }

    public string DisplayTitle => Note.DisplayTitle;
    public InputMode Input => Note.Input;
    public InkDocument Ink => Note.Ink;
    public bool IsChecklist => Note.Kind == NoteKind.Checklist;
    public NoteAppearance Appearance => Note.Appearance;
    public double FontSize => Note.Appearance.FontSize;
    public bool HideCompleted => Note.HideCompleted;
    public bool IsLocked => Note.Pin.Locked;
    public PinMode PinMode => Note.Pin.Mode;
    public bool IsDeleted => Note.Deleted is not null;
    public bool HasCompleted => IsChecklist && Note.Document.Progress.Done > 0;

    public string ProgressText
    {
        get
        {
            var (done, total) = Note.Document.Progress;
            return IsChecklist && total > 0 ? $"{done}/{total} completed" : "";
        }
    }

    [ObservableProperty] public partial Notice? Notice { get; set; }

    // ---- Content ----

    public void Flush() => FlushRequested?.Invoke();

    /// <summary>Records typing that is already on screen, so nothing is redrawn.</summary>
    public void Typed(NoteDocument document, CaretPosition? caret) => Apply(document, Note.Kind, caret, redraw: false);

    /// <summary>Applies an edit made by a command and redraws.</summary>
    public void Edit(NoteDocument document, CaretPosition? caret = null) => Apply(document, Note.Kind, caret, redraw: true);

    public void SetKind(NoteKind kind)
    {
        if (kind == Note.Kind) return;
        Flush();
        Apply(Note.WithKind(kind).Document, kind, _history.Current.Caret, redraw: true);
    }

    public void ToggleChecklist() => SetKind(IsChecklist ? NoteKind.Text : NoteKind.Checklist);

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    public void Undo() { Flush(); Show(_history.Undo()); }

    public void Redo() { Flush(); Show(_history.Redo()); }

    /// <summary>Records a finished stroke, erasure or move as one undo step, after any typing that came before it.</summary>
    public void EditInk(InkDocument ink)
    {
        Flush();
        if (_history.Commit(_history.Current with { Document = Note.Document, Ink = ink })) Update(Note with { Ink = ink }, content: true);
    }

    private void Apply(NoteDocument document, NoteKind kind, CaretPosition? caret, bool redraw)
    {
        var ink = Note.Ink.Follow(Note.Document, document);
        if (_history.Commit(new EditState(document, kind, caret, ink))) Update(Note with { Document = document, Kind = kind, Ink = ink }, content: true);
        if (redraw) Reset?.Invoke(caret);
    }

    private void Show(EditState? state)
    {
        if (state is null) return;
        var same = ReferenceEquals(state.Document, Note.Document) && state.Kind == Note.Kind; // only the handwriting changed
        Update(Note with { Document = state.Document, Kind = state.Kind, Ink = state.Ink }, content: true);
        if (!same) Reset?.Invoke(state.Caret);
    }

    // ---- Tasks ----

    public void SetDone(Guid id, bool done) { Flush(); Edit(Note.Document.SetDone(id, done)); }

    public void SplitTask(Guid id, int offset) { Flush(); var (d, c) = Note.Document.Split(id, offset); Edit(d, c); }

    /// <summary>Joins a task with the visible one above it. Returns false if there is none.</summary>
    public bool JoinWithPrevious(Guid id)
    {
        Flush();
        var i = Tasks.ToList().FindIndex(t => t.Id == id);
        if (i <= 0) return false;
        var (d, c) = Note.Document.Join(Tasks[i - 1].Id, id);
        Edit(d, c);
        return true;
    }

    public void AddTask()
    {
        Flush();
        // Reuse a trailing empty task instead of stacking up blank ones.
        if (Tasks.LastOrDefault() is { Block.IsBlank: true } last) { Reset?.Invoke(new CaretPosition(last.Id, 0)); return; }
        var task = DocumentBlock.New();
        Edit(Note.Document.InsertTaskAfter(Note.Document.Tasks.LastOrDefault()?.Id, task), new CaretPosition(task.Id, 0));
    }

    public void RemoveTask(Guid id)
    {
        Flush();
        var i = Tasks.ToList().FindIndex(t => t.Id == id);
        var next = Tasks.ElementAtOrDefault(i + 1) ?? Tasks.ElementAtOrDefault(i - 1);
        Edit(Note.Document.Remove(id), next is null ? null : new CaretPosition(next.Id, 0));
    }

    /// <summary>Moves a task to where another visible task is now.</summary>
    public void MoveTask(Guid id, int visibleIndex)
    {
        Flush();
        if (Tasks.Count == 0) return;
        var all = Note.Document.Tasks.Select(t => t.Id).ToList();
        Edit(Note.Document.MoveTask(id, all.IndexOf(Tasks[Math.Clamp(visibleIndex, 0, Tasks.Count - 1)].Id)), new CaretPosition(id, 0));
    }

    public void ClearCompleted()
    {
        Flush();
        var count = Note.Document.Progress.Done;
        Edit(Note.Document.ClearDone());
        if (count > 0) Notice = new Notice($"Cleared {count} completed.", "Undo", Undo);
    }

    public void ToggleHideCompleted() { Flush(); Update(Note with { HideCompleted = !HideCompleted }); }

    // ---- Handwriting ----

    /// <summary>Changes only what a pen, a finger and the keyboard do from now on. Nothing in the note is converted.</summary>
    public void SetInput(InputMode mode) { Flush(); Update(Note with { Input = mode }); }

    public void SetPaper(Paper paper) => Update(Note with { Paper = paper });

    /// <summary>Puts in the handwriting read from the file, or takes stored handwriting out of memory. The note itself does not change, so nothing is saved.</summary>
    public void SwapInk(InkDocument ink) { Note = Note with { Ink = ink }; ForgetHistory(); }

    // ---- Everything else ----

    public void SetAppearance(NoteAppearance value) { if (value != Note.Appearance) Update(Note with { Appearance = value }); }

    public void ChangeFontSize(double? delta) =>
        SetAppearance(Appearance with { FontSize = delta is { } d ? FontSize + d : NoteAppearance.DefaultFontSize });

    /// <summary>Changes that are not about content: position, pinning, open state, trash.</summary>
    public void Update(Note note, bool content = false)
    {
        if (note == Note) return;
        Note = content ? note with { Modified = DateTimeOffset.UtcNow } : note;
        SyncTasks();
        OnPropertyChanged(string.Empty); // every property is derived from the snapshot
        Changed?.Invoke(this);
    }

    /// <summary>Drops undo history when a note is closed, so memory does not grow with every note ever opened.</summary>
    public void ForgetHistory() => _history = new UndoHistory(new EditState(Note.Document, Note.Kind, null, Note.Ink));

    /// <summary>Updates the visible rows in place, so rows that did not change keep their caret and focus.</summary>
    private void SyncTasks()
    {
        var wanted = IsChecklist ? Note.Document.Tasks.Where(t => !HideCompleted || !t.Done).ToList() : [];
        var ids = wanted.Select(t => t.Id).ToHashSet();
        for (var i = Tasks.Count - 1; i >= 0; i--) if (!ids.Contains(Tasks[i].Id)) Tasks.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Tasks.Count && Tasks[i].Id == wanted[i].Id) { Tasks[i].Block = wanted[i]; continue; }
            var from = -1;
            for (var j = i + 1; j < Tasks.Count; j++) if (Tasks[j].Id == wanted[i].Id) { from = j; break; }
            if (from >= 0) { Tasks.Move(from, i); Tasks[i].Block = wanted[i]; } else Tasks.Insert(i, new TaskViewModel(wanted[i]));
        }
    }
}
