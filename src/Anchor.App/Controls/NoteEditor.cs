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

    // ---- For handwriting. All places are in this view's own units, which are the note's document units. ----

    bool IsReadOnly { get; set; }

    /// <summary>Every line in order: whether it is on screen, and whether it has to keep clear of drawings above it.</summary>
    IEnumerable<(Guid Id, bool Shown, bool Solid)> Lines { get; }

    double BlankHeight { get; }

    /// <summary>The rows with text between two heights, with the nearest one above and below them.</summary>
    IReadOnlyList<TextRow> Rows(double top, double bottom);

    int CharacterAt(TextRow row, double x);

    /// <summary>
    /// Where the text that ink belongs to is now: the top left of a character, or for a drawing the bottom of the nearest visible line above it.
    /// Null if the line is hidden or gone. Exact also while typing that the note has not been told about yet.
    /// </summary>
    IReadOnlyList<Point?> Places(IReadOnlyList<InkAnchor> anchors);

    /// <summary>Applies the space each line needs above it. Returns whether anything moved.</summary>
    bool SetSpaces(IReadOnlyDictionary<Guid, double> spaces);

    /// <summary>Goes on typing on a line after all others. Returns whether <paramref name="text"/> was already put there.</summary>
    bool ContinueAtEnd(string text);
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
    private readonly Dictionary<(Guid, int), TextPointer> _held = []; // characters with ink, followed by WPF itself while the text is edited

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
        _held.Clear();
        if (matches) _note.Typed(document, Caret()); else _note.Edit(document, Caret());
    }

    private void OnReset(CaretPosition? caret) { if (_note is { IsChecklist: false }) Render(caret); }

    private void Render(CaretPosition? caret)
    {
        _typing.Clear();
        _held.Clear();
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
        BringIntoView(line); // with handwriting, an outer viewer scrolls instead
    }

    // ---- For handwriting ----

    public IEnumerable<(Guid Id, bool Shown, bool Solid)> Lines
    {
        get
        {
            _loading = true;
            BlockText.Separate(Document);
            _loading = false;
            return Document.Blocks.OfType<Paragraph>().Select(p => ((Guid)p.Tag, true, p.NextBlock is null || !BlockText.IsBlank(p)));
        }
    }

    public double BlankHeight => FontSize * FontFamily.LineSpacing;

    public IReadOnlyList<TextRow> Rows(double top, double bottom)
    {
        var all = Document.Blocks.OfType<Paragraph>().ToList();
        var (first, end) = (0, all.Count); // the first paragraph that reaches below the top, found without measuring all of them
        while (first < end) { var middle = (first + end) / 2; if (BottomOf(all[middle]) < top) first = middle + 1; else end = middle; }
        while (first > 0 && BlockText.IsBlank(all[--first])) { }
        var rows = new List<TextRow>();
        for (var i = first; i < all.Count; i++)
        {
            if (BlockText.IsBlank(all[i])) continue;
            foreach (var row in BlockText.Rows(all[i], (Guid)all[i].Tag))
            {
                rows.Add(row);
                if (row.Top > bottom) return rows;
            }
        }
        return rows;
    }

    public int CharacterAt(TextRow row, double x) =>
        GetPositionFromPoint(new Point(x, (row.Top + row.Bottom) / 2), true) is { Paragraph: { } p } at && p.Tag is Guid id && id == row.Block ? BlockText.OffsetIn(p, at) : 0;

    public IReadOnlyList<Point?> Places(IReadOnlyList<InkAnchor> anchors)
    {
        var lines = Document.Blocks.OfType<Paragraph>().Where(p => p.Tag is Guid).GroupBy(p => (Guid)p.Tag).ToDictionary(g => g.Key, g => g.First());
        return [.. anchors.Select(a =>
        {
            if (a.Block == Guid.Empty) return new Point();
            if (a.IsDrawing) return lines.TryGetValue(a.Block, out var above) ? new Point(0, BottomOf(above)) : null;
            if (!_held.TryGetValue((a.Block, a.Offset), out var at))
            {
                if (!lines.TryGetValue(a.Block, out var line)) return (Point?)null;
                _held[(a.Block, a.Offset)] = at = BlockText.PointerAt(line, a.Offset);
            }
            return at.GetCharacterRect(LogicalDirection.Forward).TopLeft;
        })];
    }

    private static double BottomOf(Paragraph p) => p.ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom;

    public bool SetSpaces(IReadOnlyDictionary<Guid, double> spaces)
    {
        var moved = false;
        _loading = true;
        foreach (var p in Document.Blocks.OfType<Paragraph>())
        {
            var space = p.Tag is Guid id ? spaces.GetValueOrDefault(id) : 0;
            if (Math.Abs(p.Margin.Top - space) < 0.01) continue;
            p.Margin = new Thickness(0, space, 0, 0);
            moved = true;
        }
        _loading = false;
        return moved;
    }

    public bool ContinueAtEnd(string text)
    {
        CaretPosition = Document.ContentEnd;
        if (Document.Blocks.LastBlock is Paragraph last && !BlockText.IsBlank(last)) EditingCommands.EnterParagraphBreak.Execute(null, this);
        return false;
    }
}
