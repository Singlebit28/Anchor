using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

/// Do paragraph tags (our block IDs) survive real RichTextBox edits?
static class EditorProbe
{
    public static int Run()
    {
        var box = new RichTextBox { Width = 300, Height = 300, IsUndoEnabled = false };
        var win = new Window { Content = box, Left = 100, Top = 100, Width = 320, Height = 340, ShowActivated = false, ShowInTaskbar = false, Title = "Editor probe", Topmost = true }; win.Show(); void Pump() => box.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); Pump(); Win32.ClickOwn(new System.Windows.Interop.WindowInteropHelper(win).Handle, 60, 90); Pump(); win.Activate(); box.Focus(); Pump(); Console.WriteLine($"focused={box.IsKeyboardFocused}");
        void Load(params string[] lines) { var d = new FlowDocument(); for (int i = 0; i < lines.Length; i++) d.Blocks.Add(new Paragraph(new Run(lines[i])) { Tag = (char)('A' + i) }); box.Document = d; }
        string Dump() => string.Join(" | ", box.Document.Blocks.Select(b => b is Paragraph p ? $"{p.Tag ?? "-"}:{string.Concat(p.Inlines.Select(i => i switch { Run r => r.Text, LineBreak => "<LB>", _ => $"<{i.GetType().Name}>" }))}" : $"[{b.GetType().Name}]"));
        Paragraph P(int i) => (Paragraph)box.Document.Blocks.ElementAt(i);
        TextPointer At(int p, int off) => P(p).ContentStart.GetPositionAtOffset(1 + off)!;
        void Do(string name, Action<string> _, Action act) { act(); box.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); Console.WriteLine($"{name,-34} {Dump()}"); }
        void Step(string name, Action act) => Do(name, _ => { }, act);
        void Cmd(RoutedUICommand c) { var can = c.CanExecute(null, box); if (can) c.Execute(null, box); else Console.WriteLine("   cannot execute " + c.Name); }
        Step("Enter mid", () => { Load("hello", "world"); box.CaretPosition = At(0, 2); Cmd(EditingCommands.EnterParagraphBreak); });
        Step("Enter at start", () => { Load("hello", "world"); box.CaretPosition = At(0, 0); Cmd(EditingCommands.EnterParagraphBreak); });
        Step("Enter at end", () => { Load("hello", "world"); box.CaretPosition = At(0, 5); Cmd(EditingCommands.EnterParagraphBreak); });
        Step("Shift+Enter", () => { Load("hello", "world"); box.CaretPosition = At(0, 2); Cmd(EditingCommands.EnterLineBreak); });
        Step("Backspace join", () => { Load("hello", "world"); box.CaretPosition = At(1, 0); Cmd(EditingCommands.Backspace); });
        Step("Delete join", () => { Load("hello", "world"); box.CaretPosition = At(0, 5); Cmd(EditingCommands.Delete); });
        Step("Delete across 3", () => { Load("one", "two", "three"); box.Selection.Select(At(0, 1), At(2, 2)); Cmd(EditingCommands.Delete); });
        Step("Selection.Text multi-line", () => { Load("hello", "world"); box.CaretPosition = At(0, 2); box.Selection.Text = "x\r\ny\r\nz"; });
        Step("Select all, delete", () => { Load("hello", "world"); box.SelectAll(); Cmd(EditingCommands.Delete); });
        Step("Bold then Enter", () => { Load("hello"); box.Selection.Select(At(0, 0), At(0, 3)); Cmd(EditingCommands.ToggleBold); box.CaretPosition = P(0).ContentEnd; Cmd(EditingCommands.EnterParagraphBreak); });
        foreach (var f in typeof(EditingCommands).GetProperties()) if (f.GetValue(null) is RoutedUICommand c && c.InputGestures.OfType<KeyGesture>().Any(g => g.Key == Key.L)) Console.WriteLine($"Ctrl+L family: {c.Name} {string.Join(",", c.InputGestures.OfType<KeyGesture>().Select(g => g.Modifiers + "+" + g.Key))}");
        win.Close(); return 0;
    }
}
