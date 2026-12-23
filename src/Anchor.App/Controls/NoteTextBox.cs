using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Anchor.Core.Models;

namespace Anchor.App.Controls;

/// <summary>
/// The rich text box behind both modes. It allows only bold, italic and underline, cleans what is pasted,
/// and leaves undo to the note so that undo also works across mode changes.
/// </summary>
public class NoteTextBox : RichTextBox
{
    private static readonly HashSet<ICommand> BlockedCommands =
    [
        EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering, EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation,
        EditingCommands.AlignLeft, EditingCommands.AlignRight, EditingCommands.AlignCenter, EditingCommands.AlignJustify,
        EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript,
    ];

    /// <summary>Raised instead of the default paste.</summary>
    public event Action<IReadOnlyList<DocumentBlock>>? PasteRequested;

    public NoteTextBox()
    {
        SetResourceReference(StyleProperty, typeof(NoteTextBox)); // implicit styles do not reach subclasses
        IsUndoEnabled = false;
        IsInactiveSelectionHighlightEnabled = true;
        AutoWordSelection = false;
        CommandManager.AddPreviewCanExecuteHandler(this, (_, e) =>
        {
            if (BlockedCommands.Contains(e.Command)) { e.CanExecute = false; e.Handled = true; }
        });
        DataObject.AddPastingHandler(this, (_, e) =>
        {
            if (e.IsDragDrop)
            {
                // Dropped text goes where the mouse is, which only the control knows, so it is limited to plain text.
                if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is string text) { e.DataObject = new DataObject(DataFormats.UnicodeText, text); e.FormatToApply = DataFormats.UnicodeText; }
                else e.CancelCommand();
                return;
            }
            e.CancelCommand();
            if (BlockText.FromClipboard(e.SourceDataObject) is { } blocks) PasteRequested?.Invoke(blocks);
        });
    }

    public TextStyle SelectionStyle
    {
        get
        {
            var s = Selection;
            return (s.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w >= FontWeights.SemiBold ? TextStyle.Bold : 0)
                | (s.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle f && f != FontStyles.Normal ? TextStyle.Italic : 0)
                | (s.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection { Count: > 0 } ? TextStyle.Underline : 0);
        }
    }

    public void Toggle(TextStyle style) => (style switch
    {
        TextStyle.Bold => EditingCommands.ToggleBold,
        TextStyle.Italic => EditingCommands.ToggleItalic,
        _ => EditingCommands.ToggleUnderline,
    }).Execute(null, this);
}
