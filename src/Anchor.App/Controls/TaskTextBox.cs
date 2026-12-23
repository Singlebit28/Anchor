using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Anchor.App.ViewModels;
using Anchor.Core.Models;

namespace Anchor.App.Controls;

/// <summary>The text of one task. The checklist view decides what Enter, Backspace and the arrows mean.</summary>
public sealed class TaskTextBox : NoteTextBox
{
    public static readonly DependencyProperty TaskProperty = DependencyProperty.Register(nameof(Task), typeof(TaskViewModel), typeof(TaskTextBox),
        new PropertyMetadata(null, (d, e) => ((TaskTextBox)d).OnTaskChanged((TaskViewModel?)e.OldValue, (TaskViewModel?)e.NewValue)));

    private DocumentBlock? _shown;
    private bool _loading;

    public TaskTextBox()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        AcceptsReturn = false;
        AllowDrop = true;
        Document.PagePadding = new Thickness(0);
        PasteRequested += blocks => Pasted?.Invoke(this, blocks);
    }

    public TaskViewModel? Task { get => (TaskViewModel?)GetValue(TaskProperty); set => SetValue(TaskProperty, value); }

    /// <summary>The user changed the text.</summary>
    public event Action<TaskTextBox>? Edited;

    public event Action<TaskTextBox, IReadOnlyList<DocumentBlock>>? Pasted;

    public Paragraph Line => Document.Blocks.FirstBlock as Paragraph ?? AddLine();
    public int CaretOffset => CaretPosition.Paragraph is { } p ? BlockText.OffsetIn(p, CaretPosition) : 0;

    /// <summary>The task as it now reads. Anything that sneaked in as a second line is joined with a space.</summary>
    public DocumentBlock ReadBlock()
    {
        var parts = Document.Blocks.OfType<Paragraph>().SelectMany(BlockText.Read).ToList();
        var text = parts.Count == 0 ? DocumentBlock.New() : parts.Skip(1).Aggregate(parts[0], (x, y) => x.Append(DocumentBlock.New(" ")).Append(y));
        return _shown = Task!.Block.WithText(text.Text, text.Runs);
    }

    public void SetCaret(int offset) => CaretPosition = BlockText.PointerAt(Line, offset);

    private void OnTaskChanged(TaskViewModel? old, TaskViewModel? next)
    {
        // Weak, because tasks live as long as the program: an ordinary subscription kept every closed checklist window in memory.
        if (old is not null) PropertyChangedEventManager.RemoveHandler(old, OnBlockChanged, "");
        _shown = null;
        if (next is null) return;
        PropertyChangedEventManager.AddHandler(next, OnBlockChanged, "");
        Render(next.Block);
    }

    private void OnBlockChanged(object? sender, PropertyChangedEventArgs e) { if (Task is { } t) Render(t.Block); }

    private void Render(DocumentBlock block)
    {
        if (block.Equals(_shown)) return;
        _loading = true;
        if (_shown is null || _shown.Text != block.Text || !_shown.Runs.AsSpan().SequenceEqual(block.Runs.AsSpan()))
        {
            while (Document.Blocks.Count > 1) Document.Blocks.Remove(Document.Blocks.LastBlock);
            BlockText.Fill(Line, block);
        }
        Line.Margin = new Thickness(0);
        Line.TextDecorations = block.Done ? TextDecorations.Strikethrough : null;
        SetResourceReference(ForegroundProperty, block.Done ? "TextSecondary" : "TextPrimary");
        _shown = block;
        _loading = false;
    }

    private Paragraph AddLine() { var p = new Paragraph { Margin = new Thickness(0) }; Document.Blocks.Add(p); return p; }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);
        if (!_loading && Task is not null) Edited?.Invoke(this);
    }
}
