using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using Anchor.Windows.Display;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.App.Controls;

/// <summary>
/// The drawing tools, on a row of their own so that they never cover the note. What does not fit moves into the menu at the end.
/// </summary>
internal sealed class InkToolbar : DockPanel
{
    public const double Button = 32;

    internal static readonly (uint Color, string Name)[] Palette =
    [
        (0xFF000000, "Black"), (0xFFFFFFFF, "White"), (0xFFD13438, "Red"), (0xFF0F6CBD, "Blue"),
        (0xFF107C10, "Green"), (0xFFFFD400, "Yellow"), (0xFFF7630C, "Orange"), (0xFF8764B8, "Purple"),
    ];

    private readonly NoteViewModel _note;
    private readonly SettingsService _settings;
    private readonly InkSurface _page;
    private readonly Action _backToText, _openSettings, _clear;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly Button _more, _style, _undo, _redo;
    private readonly Ellipse _dot = new() { StrokeThickness = 1 };
    private readonly Dictionary<InkTool, RadioButton> _tools = [];
    private readonly ToggleButton _ruler, _mouse;
    private readonly string _group = Guid.NewGuid().ToString(); // radio buttons of two notes must not know each other
    private Popup? _popup;
    private bool _showing;

    /// <param name="backToText">Gives the keyboard back to the text after a click here.</param>
    public InkToolbar(NoteViewModel note, SettingsService settings, InkSurface page, Action backToText, Action openSettings, Action clear)
    {
        (_note, _settings, _page, _backToText, _openSettings, _clear) = (note, settings, page, backToText, openSettings, clear);
        AutomationProperties.SetName(this, "Drawing tools");
        Margin = new Thickness(6, 2, 6, 2);
        Height = Button;
        ClipToBounds = true;

        _more = Plain("\uE712", "More drawing tools", () => OpenMore());
        SetDock(_more, Dock.Right);
        Children.Add(_more);
        Children.Add(_row);

        Tool(InkTool.Text, "\uE13E", "Text: place the caret and select with a finger");
        Tool(InkTool.Pen, "\uE76D", "Pen");
        Tool(InkTool.Highlighter, "\uE7E6", "Highlighter");
        Tool(InkTool.Eraser, "\uE75C", "Eraser");
        _style = Plain("", "Colour and size", OpenStyle);
        _dot.SetResourceReference(Shape.StrokeProperty, "TextSecondary");
        _style.Content = _dot;
        _row.Children.Add(_style);
        Tool(InkTool.Lasso, "\uF408", "Select handwriting");
        _row.Children.Add(_undo = Plain("\uE7A7", "Undo (Ctrl+Z)", note.Undo));
        _row.Children.Add(_redo = Plain("\uE7A6", "Redo (Ctrl+Y)", note.Redo));
        Tool(InkTool.Pencil, "\uED63", "Pencil");
        Tool(InkTool.Line, "\uF7AF", "Straight line (Shift: every 15°)");
        _row.Children.Add(_ruler = Toggle("\uED5E", "Ruler", () => page.ShowRuler(!page.RulerShown)));
        Tool(InkTool.Hand, "\uE7C2", "Hand: move the page");
        _row.Children.Add(_mouse = Toggle("\uE962", "Draw with the mouse", () => Set(t => t with { MouseDraws = !t.MouseDraws })));

        SizeChanged += (_, _) => Fit();
        settings.InkChanged += Refresh;
        note.PropertyChanged += OnNoteChanged;
        page.RulerChanged += Refresh;
        Refresh();
    }

    public void Detach()
    {
        _settings.InkChanged -= Refresh;
        _note.PropertyChanged -= OnNoteChanged;
        _page.RulerChanged -= Refresh;
        if (_popup is { } p) p.IsOpen = false;
    }

    private void OnNoteChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Refresh();
    private void Set(Func<InkSettings, InkSettings> change) => _settings.UpdateTools(change);

    // ---- Buttons ----

    private Button Plain(string icon, string name, Action action)
    {
        var b = new Button { Content = icon, ToolTip = name, Style = (Style)FindResource("IconButton"), Width = Button, Height = Button };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => { action(); GiveBack(); };
        return b;
    }

    private void Tool(InkTool tool, string icon, string name)
    {
        var b = new RadioButton { Content = icon, ToolTip = name, Style = (Style)FindResource("ToolButton"), GroupName = _group, Tag = tool };
        AutomationProperties.SetName(b, name.Split(':', '(')[0].Trim());
        var (was, byMouse) = (false, false);
        b.PreviewMouseLeftButtonDown += (_, e) => (was, byMouse) = (b.IsChecked == true, e.StylusDevice is null); // WPF repeats a touch as a mouse press
        b.PreviewKeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) was = b.IsChecked == true; };
        // Screen readers and the arrow keys choose without a click.
        b.Checked += (_, _) => { if (!_showing) Set(t => t with { Tool = tool }); };
        b.Click += (_, _) =>
        {
            // Who takes the pen with the mouse wants to draw with the mouse. The text tool gives it back to the text.
            var starts = byMouse && _note.Input == InputMode.Both && !_settings.Ink.MouseDraws && tool is InkTool.Pen or InkTool.Pencil or InkTool.Highlighter;
            byMouse = false;
            if (starts) { Set(t => t with { MouseDraws = true }); was = false; }
            if (was && tool is InkTool.Pen or InkTool.Pencil or InkTool.Highlighter or InkTool.Eraser) OpenStyle(); else GiveBack();
            was = false;
        };
        _tools[tool] = b;
        _row.Children.Add(b);
    }

    private ToggleButton Toggle(string icon, string name, Action action)
    {
        var b = new ToggleButton { Content = icon, ToolTip = name, Style = (Style)FindResource("ToolButton") };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => { action(); GiveBack(); };
        return b;
    }

    /// <summary>After a click typing goes on in the text. With Tab and Space the focus stays here, or the next button could not be reached.</summary>
    private void GiveBack() { if (_popup is not { IsOpen: true } && InputManager.Current.MostRecentInputDevice is not KeyboardDevice) _backToText(); }

    private void Refresh()
    {
        _showing = true;
        var t = _settings.Ink;
        _tools[_page.Tool].IsChecked = true;
        _ruler.IsChecked = _page.RulerShown;
        _mouse.IsChecked = t.MouseDraws;
        (_undo.IsEnabled, _redo.IsEnabled) = (_note.CanUndo, _note.CanRedo);
        var (_, color, size) = _page.Brush(Drawing);
        if (color == InkSettings.Automatic) _dot.SetResourceReference(Shape.FillProperty, "TextPrimary"); else _dot.Fill = InkShapes.ToBrush(color);
        _dot.Width = _dot.Height = Math.Clamp(size + 4, 6, 20);
        var name = $"Colour and size: {NameOf(color)}, {size:0.#}";
        _style.ToolTip = name;
        AutomationProperties.SetName(_style, name);
        _showing = false;
        Fit();
    }

    /// <summary>The tool whose colour is shown: while erasing or selecting, still the pen.</summary>
    private InkTool Drawing => _page.Tool is InkTool.Pencil or InkTool.Highlighter ? _page.Tool : InkTool.Pen;

    private static string NameOf(uint color) => color == InkSettings.Automatic ? "Automatic" : Palette.FirstOrDefault(p => p.Color == color).Name ?? $"#{color & 0xFFFFFF:X6}";

    /// <summary>Shows as many tools as fit, most used first, and always the one in use. The rest is in the menu.</summary>
    private void Fit()
    {
        if (ActualWidth <= 0) return;
        var room = (int)((ActualWidth - Button) / Button);
        var shown = _row.Children.Cast<FrameworkElement>().Where(Belongs).Take(Math.Max(room, 0)).ToList();
        if (_tools[_page.Tool] is var used && !shown.Contains(used) && shown.FindLastIndex(b => b != _style) is >= 0 and var last) shown[last] = used;
        foreach (FrameworkElement b in _row.Children) b.Visibility = shown.Contains(b) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>In Notepad there is no caret to place, and the mouse always draws.</summary>
    private bool Belongs(FrameworkElement b) => _note.Input == InputMode.Both || b != _tools[InkTool.Text] && b != _mouse;

    private bool Missing(FrameworkElement b) => Belongs(b) && b.Visibility != Visibility.Visible;

    // ---- The menu at the end ----

    private void OpenMore()
    {
        var items = new List<object?>();
        foreach (var (tool, b) in _tools) if (Missing(b)) items.Add(Menus.Item(AutomationProperties.GetName(b), () => Set(t => t with { Tool = tool }), check: _page.Tool == tool));
        if (Missing(_style)) items.Add(Menus.Item("Colour and size…", OpenStyle));
        if (Missing(_undo)) items.Add(Menus.Item("Undo", _note.Undo, "Ctrl+Z", enabled: _undo.IsEnabled));
        if (Missing(_redo)) items.Add(Menus.Item("Redo", _note.Redo, "Ctrl+Y", enabled: _redo.IsEnabled));
        if (Missing(_ruler)) items.Add(Menus.Item("Ruler", () => _page.ShowRuler(!_page.RulerShown), check: _page.RulerShown));
        if (Missing(_mouse)) items.Add(Menus.Item("Draw with the mouse", () => Set(t => t with { MouseDraws = !t.MouseDraws }), check: _settings.Ink.MouseDraws));
        if (items.Count > 0) items.Add(new Separator());
        items.Add(Paper());
        items.Add(Menus.Item("_Paste handwriting", () => _page.PasteInk(), "Ctrl+V", enabled: InkSurface.CanPasteInk));
        if (_page.Zoom != 1) items.Add(Menus.Item($"_Zoom back to 100% (now {_page.Zoom * 100:0}%)", () => _page.SetZoom(1)));
        items.Add(Menus.Item("_Clear handwriting…", _clear, enabled: _page.HasInk));
        items.Add(new Separator());
        items.Add(Menus.Item("Handwriting _settings…", _openSettings));
        Menus.Of(items).OpenBelow(_more);
    }

    private MenuItem Paper()
    {
        var p = _note.Note.Paper;
        MenuItem Style(PaperStyle s, string name) => Menus.Item(name, () => _note.SetPaper(_note.Note.Paper with { Style = s }), check: p.Style == s);
        MenuItem Spacing(double v, string name) => Menus.Item(name, () => _note.SetPaper(_note.Note.Paper with { Spacing = v }), check: p.Spacing == v, enabled: p.Style != PaperStyle.Blank);
        return Menus.Group("P_aper", Style(PaperStyle.Blank, "_Blank"), Style(PaperStyle.Ruled, "_Ruled"), Style(PaperStyle.Grid, "_Grid"), Style(PaperStyle.Dotted, "_Dotted"), Style(PaperStyle.Margin, "Ruled with _margin"),
            new Separator(), Spacing(Core.Models.Paper.Narrow, "_Narrow lines"), Spacing(Core.Models.Paper.Medium, "M_edium lines"), Spacing(Core.Models.Paper.Wide, "_Wide lines"),
            Menus.Item("_Custom…", OpenPaper, enabled: p.Style != PaperStyle.Blank));
    }

    // ---- Panels ----

    /// <summary>Opened from a menu, a panel must wait until the menu has closed, or it closes with it.</summary>
    private void Open(string name, Panel content)
    {
        if (_popup is { } old) old.IsOpen = false;
        AutomationProperties.SetName(content, name);
        content.Margin = new Thickness(10, 8, 10, 10);
        var box = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusPanel"), Margin = new Thickness(8, 4, 8, 8), Width = 236 };
        box.SetResourceReference(Border.BackgroundProperty, "Surface");
        box.SetResourceReference(Border.BorderBrushProperty, "Line");
        System.Windows.Documents.TextElement.SetFontFamily(box, (FontFamily)FindResource("TextFont"));
        KeyboardNavigation.SetTabNavigation(box, KeyboardNavigationMode.Cycle);
        var byKeyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        var popup = _popup = new Popup { Child = box, PlacementTarget = this, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; } };
        popup.Closed += (_, _) => { if (_popup == popup) _popup = null; _backToText(); };
        Dispatcher.BeginInvoke(() =>
        {
            if (_popup != popup || !IsVisible) return;
            popup.IsOpen = true;
            if (byKeyboard) box.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private TextBlock Caption(string text) { var t = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 6) }; t.SetResourceReference(StyleProperty, "Caption"); return t; }

    private void OpenStyle()
    {
        if (_page.Tool == InkTool.Eraser) { OpenEraser(); return; }
        var tool = Drawing;
        var panel = new StackPanel();
        var colors = new WrapPanel { Margin = new Thickness(-3, 0, 0, 6) };
        void Fill()
        {
            var t = _settings.Ink;
            var now = tool switch { InkTool.Pencil => t.PencilColor, InkTool.Highlighter => t.HighlighterColor, _ => t.PenColor };
            colors.Children.Clear();
            if (tool != InkTool.Highlighter) colors.Children.Add(Swatch(InkSettings.Automatic, "Automatic: suits the note", now));
            foreach (var (c, name) in Palette) colors.Children.Add(Swatch(c, name, now));
            foreach (var c in Recent(t)) colors.Children.Add(Swatch(c, NameOf(c), now));
        }
        RadioButton Swatch(uint color, string name, uint now)
        {
            var b = new RadioButton { Style = (Style)FindResource("Swatch"), GroupName = "Swatch" + _group, IsChecked = color == now, ToolTip = name, Background = InkShapes.ToBrush(color == InkSettings.Automatic ? InkShapes.FromColor(((SolidColorBrush)FindResource("TextPrimary")).Color) : color), Content = color == InkSettings.Automatic ? "A" : null };
            AutomationProperties.SetName(b, name);
            b.Checked += (_, _) => Colour(color);
            return b;
        }
        void Colour(uint c) => Set(t => tool switch { InkTool.Pencil => t with { PencilColor = c }, InkTool.Highlighter => t with { HighlighterColor = c }, _ => t with { PenColor = c } });
        Fill();
        panel.Children.Add(Caption("Colour"));
        panel.Children.Add(colors);
        var more = new Button { Content = "More colours…", Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 8) };
        more.Click += (_, _) =>
        {
            var owner = new WindowInteropHelper(Window.GetWindow(this)!).Handle;
            if (_popup is { } p) p.IsOpen = false;
            if (ColorPicker.Ask(owner, _page.Brush(tool).Color & 0xFFFFFF) is not { } rgb) return;
            var c = rgb | 0xFF000000;
            if (Palette.All(x => x.Color != c)) Set(t => t with { RecentColors = string.Join(',', Recent(t).Where(r => r != c).Prepend(c).Take(7).Select(r => $"{r & 0xFFFFFF:X6}")) });
            Colour(c);
        };
        panel.Children.Add(more);
        var marker = tool == InkTool.Highlighter;
        AddSizes(panel, marker ? [8, 12, 16, 20, 28, 36] : [1, 2, 3, 5, 8, 12], marker ? 4 : 0.5, marker ? 48 : 24, _page.Brush(tool).Size,
            v => Set(t => tool switch { InkTool.Pencil => t with { PencilSize = v }, InkTool.Highlighter => t with { HighlighterSize = v }, _ => t with { PenSize = v } }));
        Open(tool + " colour and size", panel);
    }

    private static IEnumerable<uint> Recent(InkSettings t) =>
        t.RecentColors.Split(',').Select(s => uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var c) && s.Length == 6 ? c | 0xFF000000 : 0).Where(c => c != 0).Take(7);

    private void OpenEraser()
    {
        var panel = new StackPanel();
        RadioButton Way(string text, bool whole)
        {
            var b = new RadioButton { Content = text, GroupName = "Eraser" + _group, IsChecked = _settings.Ink.EraseStrokes == whole };
            b.Checked += (_, _) => Set(t => t with { EraseStrokes = whole });
            return b;
        }
        panel.Children.Add(Way("Erase what I touch", false));
        panel.Children.Add(Way("Erase whole strokes", true));
        panel.Children.Add(new Border { Height = 8 });
        AddSizes(panel, [8, 12, 16, 24, 36, 48], 4, InkStroke.MaxSize, _settings.Ink.EraserSize, v => Set(t => t with { EraserSize = v }));
        Open("Eraser", panel);
    }

    private void OpenPaper()
    {
        var panel = new StackPanel();
        var p = _note.Note.Paper;
        AddSlider(panel, "Line spacing", v => $"{v:0}", Core.Models.Paper.MinSpacing, Core.Models.Paper.MaxSpacing, p.Spacing, 1, v => _note.SetPaper(_note.Note.Paper with { Spacing = v }));
        AddSlider(panel, "Line strength", v => $"{v:0}%", 10, 100, p.Opacity * 100, 5, v => _note.SetPaper(_note.Note.Paper with { Opacity = v / 100 }));
        Open("Paper", panel);
    }

    /// <summary>The common sizes to tap, and a slider for everything between.</summary>
    private void AddSizes(Panel panel, double[] sizes, double min, double max, double now, Action<double> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 0, 0, 4) };
        var presets = new List<RadioButton>();
        Slider slider = null!;
        foreach (var size in sizes)
        {
            var dot = new Ellipse { Width = Math.Clamp(size, 1.5, 22), Height = Math.Clamp(size, 1.5, 22) };
            dot.SetResourceReference(Shape.FillProperty, "TextPrimary");
            var b = new RadioButton { Content = dot, Style = (Style)FindResource("ToolButton"), GroupName = "Size" + _group, IsChecked = size == now, ToolTip = $"{size:0.#}" };
            AutomationProperties.SetName(b, $"Size {size:0.#}");
            b.Checked += (_, _) => slider.Value = size;
            presets.Add(b);
            row.Children.Add(b);
        }
        slider = AddSlider(panel, "Size", v => $"{v:0.#}", min, max, now, 0.5, v => { for (var i = 0; i < sizes.Length; i++) presets[i].IsChecked = sizes[i] == v; set(v); });
        panel.Children.Insert(panel.Children.Count - 1, row);
    }

    private Slider AddSlider(Panel panel, string name, Func<double, string> text, double min, double max, double now, double step, Action<double> set)
    {
        var label = Caption($"{name}: {text(now)}");
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Value = now, Margin = new Thickness(0, 0, 0, 4), IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += (_, e) => { label.Text = $"{name}: {text(e.NewValue)}"; set(e.NewValue); };
        panel.Children.Add(label);
        panel.Children.Add(slider);
        return slider;
    }
}
