using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Anchor.App.Controls;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using Anchor.Core.Services;

namespace Anchor.App.Views;

/// <summary>Checklist mode. Text editing stays in each row; everything that changes the list goes through the note.</summary>
public partial class ChecklistView : UserControl, INoteBody
{
    private readonly TypingTimer _typing;
    private NoteViewModel? _note;
    private TaskTextBox? _edited;
    private TaskViewModel? _dragging;
    private Point _dragStart;
    private long _lastScroll;

    public ChecklistView()
    {
        InitializeComponent();
        _typing = new TypingTimer(Flush);
    }

    public NoteTextBox? Editor => Keyboard.FocusedElement as TaskTextBox;

    public void Attach(NoteViewModel note)
    {
        _note = note;
        List.ItemsSource = note.Tasks;
        note.Reset += OnReset;
        note.FlushRequested += Flush;
    }

    public void Detach()
    {
        if (_note is null) return;
        Flush();
        _note.Reset -= OnReset;
        _note.FlushRequested -= Flush;
        List.ItemsSource = null;
        _note = null;
    }

    // ---- Typing ----

    private void OnEdited(TaskTextBox box)
    {
        if (_edited is not null && _edited != box) Flush();
        _edited = box;
        _typing.Touch();
    }

    private void OnTaskLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Flush();

    public void Flush()
    {
        if (!_typing.IsDirty) return;
        _typing.Clear();
        var box = _edited;
        _edited = null;
        if (_note is null || box?.Task is null) return;
        var block = box.ReadBlock();
        _note.Typed(_note.Note.Document.Replace(block), new CaretPosition(block.Id, box.CaretOffset));
    }

    private void PasteInto(TaskTextBox box, IReadOnlyList<DocumentBlock> blocks)
    {
        if (_note is null || box.Task is null) return;
        var lines = blocks.Where(b => !b.IsBlank).ToList(); // blank lines are not tasks
        if (lines.Count == 0) return;
        if (!box.Selection.IsEmpty) box.Selection.Text = "";
        Flush();
        var (document, caret) = _note.Note.Document.InsertBlocks(new CaretPosition(box.Task.Id, box.CaretOffset), lines);
        _note.Edit(document, caret);
    }

    // ---- Keyboard ----

    private void OnTaskKey(object sender, KeyEventArgs e)
    {
        if (_note is null || sender is not TaskTextBox { Task: { } task } box) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var (empty, at, end) = (box.Selection.IsEmpty, box.CaretOffset, BlockText.OffsetIn(box.Line, box.Line.ContentEnd));
        var index = _note.Tasks.IndexOf(task);
        e.Handled = true;
        switch (key, Keyboard.Modifiers)
        {
            case (Key.Enter, ModifierKeys.None or ModifierKeys.Shift):
                if (!empty) box.Selection.Text = "";
                _note.SplitTask(task.Id, box.CaretOffset);
                break;
            case (Key.Enter, ModifierKeys.Control): _note.SetDone(task.Id, !task.IsDone); break;
            case (Key.Up, ModifierKeys.Alt): _note.MoveTask(task.Id, index - 1); break;
            case (Key.Down, ModifierKeys.Alt): if (index < _note.Tasks.Count - 1) _note.MoveTask(task.Id, index + 1); break;
            case (Key.Back, ModifierKeys.None) when empty && at == 0: _note.JoinWithPrevious(task.Id); break;
            case (Key.Delete, ModifierKeys.None) when empty && at == end:
                if (index + 1 < _note.Tasks.Count) _note.JoinWithPrevious(_note.Tasks[index + 1].Id);
                break;
            case (Key.Up, ModifierKeys.None) when index > 0 && box.CaretPosition.GetLineStartPosition(-1) is null:
                FocusAt(new CaretPosition(_note.Tasks[index - 1].Id, Math.Min(at, _note.Tasks[index - 1].Block.Text.Length)));
                break;
            case (Key.Down, ModifierKeys.None) when index + 1 < _note.Tasks.Count && box.CaretPosition.GetLineStartPosition(1) is null:
                FocusAt(new CaretPosition(_note.Tasks[index + 1].Id, Math.Min(at, _note.Tasks[index + 1].Block.Text.Length)));
                break;
            default: e.Handled = false; break;
        }
    }

    private void OnReset(CaretPosition? caret)
    {
        _typing.Clear();
        _edited = null;
        if (caret is not null && _note is { IsChecklist: true } && IsKeyboardFocusWithin) FocusAt(caret);
    }

    public void FocusAt(CaretPosition? caret)
    {
        if (_note is null || _note.Tasks.Count == 0) { AddButton.Focus(); return; }
        var task = _note.Tasks.FirstOrDefault(t => t.Id == caret?.BlockId) ?? _note.Tasks[0];
        if (Box(task) is not { } box) return;
        box.Focus();
        box.SetCaret(caret is { } c && c.BlockId == task.Id ? c.Offset : task.Block.Text.Length);
    }

    public void Show(TextMatch m)
    {
        if (_note?.Tasks.FirstOrDefault(t => t.Id == m.BlockId) is not { } task || Box(task) is not { } box) return;
        box.Selection.Select(BlockText.PointerAt(box.Line, m.Start), BlockText.PointerAt(box.Line, m.Start + m.Length));
    }

    private TaskTextBox? Box(TaskViewModel task)
    {
        List.ScrollIntoView(task);
        List.UpdateLayout();
        return List.ItemContainerGenerator.ContainerFromItem(task) is { } row ? Descendant<TaskTextBox>(row) : null;
    }

    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found || (found = Descendant<T>(child)!) is not null) return found;
        }
        return null;
    }

    // ---- Mouse ----

    private static TaskViewModel TaskOf(object sender) => (TaskViewModel)((FrameworkElement)sender).DataContext;
    private void OnCheck(object? sender, EventArgs e) => _note?.SetDone(TaskOf(sender!).Id, ((CheckBox)sender!).IsChecked == true);
    private void OnRemove(object sender, RoutedEventArgs e) => _note?.RemoveTask(TaskOf(sender).Id);

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (_note is null) return;
        Focus();
        _note.AddTask();
        if (_note.Tasks.LastOrDefault() is { } last) FocusAt(new CaretPosition(last.Id, 0));
    }

    private void OnGripDown(object sender, MouseButtonEventArgs e) { _dragging = TaskOf(sender); _dragStart = e.GetPosition(this); }
    private void OnGripUp(object sender, MouseButtonEventArgs e) => _dragging = null;

    private void OnGripMove(object sender, MouseEventArgs e)
    {
        if (_dragging is null || e.LeftButton != MouseButtonState.Pressed || Math.Abs(e.GetPosition(this).Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _note?.Flush();
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(TaskViewModel), _dragging), DragDropEffects.Move); }
        finally { _dragging = null; DropLine.Visibility = Visibility.Collapsed; }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (_dragging is null || !e.Data.GetDataPresent(typeof(TaskViewModel))) return; // text being dropped is handled by the row
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        ScrollAtEdge(e.GetPosition(List).Y);
        var (_, y) = DropTarget(e);
        DropLine.Margin = DropLine.Margin with { Top = Math.Max(0, y - 1) };
        DropLine.Visibility = Visibility.Visible;
    }

    /// <summary>Windows repeats the drag-over event about 8 times a second while the mouse is held still: about one task each time, and no faster when it moves.</summary>
    private void ScrollAtEdge(double y)
    {
        const double edge = 28, step = 36;
        var by = y < edge ? -step : y > List.ActualHeight - edge ? step : 0;
        if (by == 0 || Environment.TickCount64 - _lastScroll < 100 || Descendant<ScrollViewer>(List) is not { } scroll) return;
        _lastScroll = Environment.TickCount64;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + by);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropLine.Visibility = Visibility.Collapsed;
        if (_dragging is not { } task || _note is null) return;
        e.Handled = true;
        var (gap, _) = DropTarget(e);
        var from = _note.Tasks.IndexOf(task);
        _note.MoveTask(task.Id, gap > from ? gap - 1 : gap); // removing the task first shifts later rows up by one
    }

    /// <summary>The gap between rows nearest the mouse, and its height in the list.</summary>
    private (int Gap, double Y) DropTarget(DragEventArgs e)
    {
        var y = e.GetPosition(List).Y;
        var bottom = (Gap: 0, Y: 0.0);
        for (var i = 0; i < List.Items.Count; i++)
        {
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row) continue;
            var top = row.TranslatePoint(default, List).Y;
            if (y < top + row.ActualHeight / 2) return (i, top);
            bottom = (i + 1, top + row.ActualHeight);
        }
        return bottom;
    }
}
