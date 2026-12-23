using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.App.Controls;

/// <summary>What the note window needs from either mode's view.</summary>
public interface INoteBody
{
    void Attach(NoteViewModel note);
    void Detach();
    /// <summary>Hands typing that is only on screen to the note.</summary>
    void Flush();
    void FocusAt(CaretPosition? caret);
    void Show(TextMatch match);
    NoteTextBox? Editor { get; }
}

/// <summary>Collects keystrokes and reports them after a short pause, or at least once a second while typing.</summary>
internal sealed class TypingTimer
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private long _since;
    public bool IsDirty { get; private set; }

    public TypingTimer(Action flush) => _timer.Tick += (_, _) => flush();

    public void Touch()
    {
        if (!IsDirty) { IsDirty = true; _since = Environment.TickCount64; }
        if (Environment.TickCount64 - _since < 1000) _timer.Stop(); // restart the pause, unless typing has gone on for a second
        _timer.Start();
    }

    public void Clear() { IsDirty = false; _timer.Stop(); }
}

/// <summary>Notepad mode.</summary>
public sealed class NoteEditor : NoteTextBox, INoteBody
{
    private readonly TypingTimer _typing;
    private NoteViewModel? _note;
    private bool _loading;

    public NoteEditor()
    {
        _typing = new TypingTimer(Flush);
        AcceptsTab = false;
        PasteRequested += Paste;
    }

    public NoteTextBox Editor => this;
    NoteTextBox? INoteBody.Editor => this;

    public void Attach(NoteViewModel note)
    {
        _note = note;
        note.Reset += OnReset;
        note.FlushRequested += Flush;
        Render(null);
    }

    public void Detach()
    {
        if (_note is null) return;
        Flush();
        _note.Reset -= OnReset;
        _note.FlushRequested -= Flush;
        _note = null;
        _typing.Clear();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);
        if (!_loading && _note is not null) _typing.Touch();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // One line is one task, so Shift+Enter makes a real line instead of a break inside one.
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Shift) { EditingCommands.EnterParagraphBreak.Execute(null, this); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    public void Flush()
    {
        if (!_typing.IsDirty || _note is null) return;
        _typing.Clear();
        var document = BlockText.Read(Document, _note.Note.Document);
        _loading = true;
        var matches = BlockText.Stamp(Document, document);
        _loading = false;
        if (matches) _note.Typed(document, Caret()); else _note.Edit(document, Caret());
    }

    private void OnReset(CaretPosition? caret) { if (_note is { IsChecklist: false }) Render(caret); }

    private void Render(CaretPosition? caret)
    {
        _typing.Clear();
        _loading = true;
        var scroll = VerticalOffset;
        BeginChange();
        BlockText.Show(Document, _note!.Note.Document);
        EndChange();
        Document.PagePadding = new Thickness(0);
        _loading = false;
        if (caret is { } c && Find(c.BlockId) is { } p) CaretPosition = BlockText.PointerAt(p, c.Offset);
        ScrollToVerticalOffset(scroll);
    }

    private void Paste(IReadOnlyList<DocumentBlock> blocks)
    {
        if (blocks.All(b => b.Runs.IsEmpty))
        {
            Selection.Text = string.Join("\r\n", blocks.Select(b => b.Text));
            CaretPosition = Selection.End;
            return;
        }
        if (!Selection.IsEmpty) Selection.Text = "";
        Flush();
        if (Caret() is not { } caret) return;
        var (document, after) = _note!.Note.Document.InsertBlocks(caret, blocks);
        _note.Edit(document, after);
    }

    private CaretPosition? Caret() => CaretPosition.Paragraph is { Tag: Guid id } p ? new CaretPosition(id, BlockText.OffsetIn(p, CaretPosition)) : null;

    private Paragraph? Find(Guid id) => Document.Blocks.OfType<Paragraph>().FirstOrDefault(p => p.Tag is Guid g && g == id);

    public void FocusAt(CaretPosition? caret)
    {
        Focus();
        if (caret is { } c && Find(c.BlockId) is { } p) CaretPosition = BlockText.PointerAt(p, c.Offset);
    }

    public void Show(TextMatch m)
    {
        if (Find(m.BlockId) is not { } p) return;
        var start = BlockText.PointerAt(p, m.Start);
        Selection.Select(start, BlockText.PointerAt(p, m.Start + m.Length));
        p.BringIntoView();
        UpdateLayout();
        var line = start.GetCharacterRect(LogicalDirection.Forward);
        if (line.Top < 0 || line.Bottom > ActualHeight) ScrollToVerticalOffset(VerticalOffset + line.Top - ActualHeight / 3);
    }
}
