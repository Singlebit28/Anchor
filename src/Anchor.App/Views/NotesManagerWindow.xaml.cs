using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.Core.Models;

namespace Anchor.App.Views;

/// <summary>Finds, opens and tidies notes. A plain list on purpose.</summary>
public partial class NotesManagerWindow : Window
{
    public sealed record Row(NoteViewModel Note, string Title, string Snippet, string When, string State, Brush Swatch)
    {
        public string Label => $"{Title}. {When}{State}";
        public override string ToString() => Label;
    }

    private readonly Workspace _workspace;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public NotesManagerWindow(Workspace workspace)
    {
        _workspace = workspace;
        InitializeComponent();
        workspace.Theme.Dress(this);
        _refresh.Tick += (_, _) => Refresh();
        workspace.Changed += Later;
        workspace.Theme.Changed += Later;
        Closed += (_, _) => { workspace.Changed -= Later; workspace.Theme.Changed -= Later; _refresh.Stop(); };
        Loaded += (_, _) => SearchBox.Focus();
        Refresh();
    }

    public void ShowTrash() => TrashTab.IsChecked = true;

    private bool InTrash => TrashTab.IsChecked == true;
    private void Later() { _refresh.Stop(); _refresh.Start(); }

    private void Refresh()
    {
        _refresh.Stop();
        var query = SearchBox.Text.Trim();
        var selected = (List.SelectedItem as Row)?.Note;
        NotesTab.Content = $"Notes ({_workspace.Notes.Count(n => !n.IsDeleted)})";
        TrashTab.Content = $"Trash ({_workspace.Notes.Count(n => n.IsDeleted)})";
        var rows = _workspace.Notes.Where(n => n.IsDeleted == InTrash && (query.Length == 0 || n.Note.Matches(query)))
            .OrderByDescending(n => InTrash ? n.Note.Deleted : n.Note.Modified).Select(ToRow).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => r.Note == selected);
        EmptyTrash.Visibility = InTrash && rows.Count > 0 && query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = query.Length > 0 ? $"Nothing matches “{query}”." : InTrash ? "Trash is empty. Deleted notes wait here until you remove them." : "No notes yet. Press New note to write one.";
    }

    private Row ToRow(NoteViewModel vm)
    {
        var n = vm.Note;
        var lines = n.Document.Blocks.Where(b => !b.IsBlank).Select(b => b.Text.Trim());
        if (string.IsNullOrWhiteSpace(n.Title)) lines = lines.Skip(1); // the first line is already shown as the title
        var snippet = string.Join("  ", lines.Take(4));
        if (snippet.Length > 160) snippet = snippet[..160];
        var state = new List<string>();
        if (n.Kind == NoteKind.Checklist && n.Document.Progress is { Total: > 0 } p) state.Add($"{p.Done}/{p.Total} completed");
        if (_workspace.IsOpen(vm)) state.Add(n.Pin.Mode switch { PinMode.Desktop => "On desktop", PinMode.Window => "Pinned to window", PinMode.AlwaysOnTop => "Always on top", _ => "Open" });
        return new Row(vm, n.DisplayTitle, snippet, vm.IsDeleted ? "Deleted " + Ago(n.Deleted!.Value) : Ago(n.Modified), state.Count > 0 ? "  ·  " + string.Join("  ·  ", state) : "", (Brush)FindResource("Mark." + n.Appearance.Color));
    }

    private static string Ago(DateTimeOffset time)
    {
        var (then, now) = (time.LocalDateTime, DateTime.Now);
        if (now - then < TimeSpan.FromMinutes(1)) return "just now";
        if (then.Date == now.Date) return "today " + then.ToString("t");
        return then.Date == now.Date.AddDays(-1) ? "yesterday " + then.ToString("t") : then.ToString("d MMM yyyy");
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Later();
    private void OnTab(object sender, RoutedEventArgs e) { if (IsInitialized) Refresh(); }
    private void OnNew(object sender, RoutedEventArgs e) => _workspace.Create();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { _workspace.Create(); e.Handled = true; }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return; // an open list or the search box uses Esc first
        e.Handled = true;
        Close();
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0) { SearchBox.Clear(); e.Handled = true; }
        if (e.Key is not (Key.Down or Key.Enter) || List.Items.Count == 0) return;
        Refresh();
        if (List.Items.Count == 0) return;
        List.SelectedIndex = 0;
        if (e.Key == Key.Enter) Open((Row)List.SelectedItem);
        else { List.UpdateLayout(); (List.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); }
        e.Handled = true;
    }

    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: Row row }) Open(row);
    }

    private void Open(Row row)
    {
        if (!InTrash) { _workspace.Locate(row.Note); return; }
        if (DialogWindow.Confirm(this, _workspace.Theme, "This note is in the Trash", "Recover it to open it?", "Recover")) { _workspace.Recover(row.Note); _workspace.Open(row.Note); }
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not Row row) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Enter: Open(row); break;
            case Key.F2 when !InTrash: Rename(row); break;
            case Key.Delete when !InTrash: _workspace.Trash(row.Note); break;
            case Key.Delete: DeleteForever([row]); break;
            default: e.Handled = false; break;
        }
    }

    private void OnRowMenu(object sender, RoutedEventArgs e)
    {
        var row = (Row)((FrameworkElement)sender).DataContext;
        List.SelectedItem = row;
        MenuFor(row).OpenBelow((UIElement)sender);
    }

    private void OnListMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (List.SelectedItem is not Row row) return;
        var menu = MenuFor(row);
        menu.PlacementTarget = List;
        menu.IsOpen = true;
    }

    private ContextMenu MenuFor(Row row)
    {
        var vm = row.Note;
        if (InTrash) return Menus.Of(Menus.Item("_Recover", () => _workspace.Recover(vm)), new Separator(), Menus.Item("_Delete permanently…", () => DeleteForever([row]), "Del"));
        var open = _workspace.IsOpen(vm);
        return Menus.Of(
            Menus.Item(open ? "_Bring to front" : "_Open", () => Open(row), "Enter"),
            open ? Menus.Item("_Close window", () => _workspace.CloseNote(vm)) : null,
            Menus.Item("Reset _position", () => _workspace.ResetPosition(vm)),
            new Separator(),
            Menus.Item("Re_name…", () => Rename(row), "F2"),
            Menus.Item("D_uplicate", () => _workspace.Duplicate(vm)),
            Menus.Group("_Export", Menus.Item("Plain _text (.txt)…", () => _workspace.Export(vm, false, this)), Menus.Item("_Markdown (.md)…", () => _workspace.Export(vm, true, this))),
            new Separator(),
            Menus.Item("Move to _Trash", () => _workspace.Trash(vm), "Del"));
    }

    private void Rename(Row row)
    {
        if (DialogWindow.Prompt(this, _workspace.Theme, "Rename note", row.Note.Title) is { } title) row.Note.Title = title;
    }

    private void OnEmptyTrash(object sender, RoutedEventArgs e) => DeleteForever([.. List.Items.Cast<Row>()]);

    private async void DeleteForever(IReadOnlyList<Row> rows)
    {
        var what = rows.Count == 1 ? $"“{rows[0].Title}”" : $"{rows.Count} notes";
        if (!DialogWindow.ConfirmIrreversible(this, _workspace.Theme, $"Permanently delete {what}?", "This cannot be undone. Automatic backups from earlier days may still contain it.", "Delete permanently")) return;
        if (!await _workspace.Forget([.. rows.Select(r => r.Note)])) DialogWindow.Ask(this, _workspace.Theme, "Nothing was deleted", "The notes file could not be changed right now. Try again in a moment.", "OK");
    }
}
