using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using Anchor.App.Controls;
using Anchor.App.Services;
using Anchor.App.ViewModels;
using Anchor.Core.Models;
using Anchor.Core.Pinning;
using Anchor.Core.Services;
using Anchor.Windows.Display;
using Anchor.Windows.Pinning;
using InputMode = Anchor.Core.Models.InputMode;

namespace Anchor.App.Views;

/// <summary>
/// One note on screen. Holds what is about the window itself: layout, shortcuts, position and pinning.
/// The note's content and rules live in <see cref="NoteViewModel"/>.
/// </summary>
public partial class NoteWindow : Window
{
    private readonly Workspace _workspace;
    private readonly ThemeService _theme;
    private readonly NotePin _pin;
    private readonly PinStateMachine _state;
    private readonly WindowEffects _effects;
    private readonly WindowChrome _chrome;
    private readonly nint _handle;
    private INoteBody? _body;
    private InkSurface? _page; // only for a note with handwriting or paper lines
    private InkToolbar? _tools;
    private IReadOnlyList<TextMatch> _matches = [];
    private int _match = -1;
    private bool _closed;

    public NoteViewModel Note { get; }

    public NoteWindow(NoteViewModel note, Workspace workspace, ThemeService theme, PinningService pinning)
    {
        (Note, _workspace, _theme) = (note, workspace, theme);
        InitializeComponent();
        DataContext = note;
        _chrome = new WindowChrome { CaptionHeight = 36, ResizeBorderThickness = new Thickness(6), CornerRadius = default, GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false };
        WindowChrome.SetWindowChrome(this, _chrome);

        _handle = new WindowInteropHelper(this).EnsureHandle();
        _pin = pinning.Register(_handle);
        _pin.Offset = note.Note.Pin.Offset;
        _pin.TargetLost += OnTargetLost;
        _state = new PinStateMachine(_pin);
        _effects = new WindowEffects(_handle);
        HwndSource.FromHwnd(_handle).AddHook(WndProc);
        _effects.RoundCorners();
        _state.Detach(); // applies the plain floating styles

        note.PropertyChanged += OnNoteChanged;
        theme.Changed += ApplyLook;
        DpiChanged += (_, _) => _pin.Refresh();
        IsKeyboardFocusWithinChanged += (_, _) => UpdateFormatBar();
        ShowBody();
        ApplyLook();
        ApplyPlacement(note.Note.Pin.Mode);
        if (note.Notice is not null) ShowNotice(); // set while the note was being read
    }

    // ---- Showing and closing ----

    public void Reveal(bool activate)
    {
        _pin.Hidden = false;
        ShowActivated = activate;
        if (!IsVisible && !_closed) Show();
        if (WindowPlacer.IsMinimized(_handle)) WindowPlacer.Restore(_handle);
        if (!activate || !_pin.BringToFront()) return;
        Activate();
        WindowPlacer.Activate(_handle);
        _body?.FocusAt(null);
    }

    public void Conceal() => _pin.Hidden = true;

    /// <summary>Restores the pin mode the note had. Called once the window is on screen.</summary>
    public void RestorePin()
    {
        var pin = Note.Note.Pin;
        if (pin.Mode is PinMode.Desktop or PinMode.AlwaysOnTop) SetPin(pin.Mode);
        else if (pin.Mode == PinMode.Window)
        {
            // Window handles do not survive a restart, and guessing the window by name could pick the wrong one.
            Note.Update(Note.Note with { Pin = pin with { Mode = PinMode.Floating } });
            Note.Notice = new Notice($"This note was pinned to {Friendly(pin.TargetApp)}.", "Choose window", PickWindow);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Note.Flush();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _tools?.Detach();
        _page?.Detach();
        _body?.Detach();
        Note.PropertyChanged -= OnNoteChanged;
        _theme.Changed -= ApplyLook;
        _pin.Dispose();
        base.OnClosed(e);
        _workspace.OnWindowClosed(this);
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0112 && Note.IsLocked && (wParam & 0xFFF0) is 0xF010 or 0xF000) handled = true; // SC_MOVE, SC_SIZE
        if (_pin.HandleMessage(message, wParam, lParam) || _effects.HandleMessage(message, wParam, lParam)) handled = true;
        if (message == 0x0232) RememberPlacement(); // WM_EXITSIZEMOVE: the user finished moving or resizing
        return 0;
    }

    // ---- Position ----

    private void ApplyPlacement(PinMode mode)
    {
        var placements = Note.Note.Placements;
        if (placements.TryGetValue(mode, out var p) || placements.TryGetValue(PinMode.Floating, out p)) WindowPlacer.Move(_handle, Placement.ToPixels(p, Monitors.All()));
        else { WindowPlacer.Move(_handle, _workspace.NextPlace()); RememberPlacement(); }
    }

    private void RememberPlacement()
    {
        if (_closed || WindowPlacer.IsMinimized(_handle)) return;
        var n = Note.Note;
        Note.Update(n with
        {
            Placements = n.Placements.SetItem(n.Pin.Mode, Placement.ToPlacement(_pin.Bounds, Monitors.All())),
            Pin = n.Pin with { Offset = _pin.Offset },
        });
    }

    /// <summary>After displays changed: go back to the saved place if it exists again, otherwise to a visible one.</summary>
    public void Replace()
    {
        if (_state.Mode == PinMode.Window) _pin.Refresh(); else if (!WindowPlacer.IsMinimized(_handle)) ApplyPlacement(_state.Mode);
    }

    public bool IsOffScreen => !Placement.IsReachable(_pin.Bounds, Monitors.All(), _pin.Scale);

    /// <summary>Default size on the main screen; for an attached note, the target's top-right corner.</summary>
    public void ResetPosition()
    {
        var m = Placement.Primary(Monitors.All());
        var rect = _workspace.NextPlace();
        if (_state.Mode == PinMode.Window)
        {
            var now = _pin.Bounds;
            WindowPlacer.Move(_handle, now with { Width = (int)(WindowPlacement.DefaultWidth * m.Scale), Height = (int)(WindowPlacement.DefaultHeight * m.Scale) });
            _pin.Offset = new AttachOffset(true, false, 24, 72);
            _pin.Refresh();
        }
        else WindowPlacer.Move(_handle, rect);
        RememberPlacement();
    }

    public System.Drawing.Point TopLeft => new(_pin.Bounds.Left, _pin.Bounds.Top);

    // ---- Pinning ----

    private void SetPin(PinMode mode, nint target = 0, string? app = null)
    {
        var wasDesktop = _state.Mode == PinMode.Desktop;
        var result = _state.Change(mode, target);
        var pin = Note.Note.Pin with { Mode = result.Mode, Offset = _pin.Offset, TargetApp = app ?? Note.Note.Pin.TargetApp };
        Note.Update(Note.Note with { Pin = pin });
        Note.Notice = result.Ok ? null : new Notice(result.Problem! + " The note is floating instead.", IsError: true);
        if (!result.Ok) return;
        // A place on the desktop is worth returning to. In the other modes the note stays where it is.
        if (mode == PinMode.Desktop && !wasDesktop && Note.Note.Placements.TryGetValue(PinMode.Desktop, out var p)) WindowPlacer.Move(_handle, Placement.ToPixels(p, Monitors.All()));
        RememberPlacement();
    }

    private void PickWindow()
    {
        var picker = new WindowPickerWindow(this, _theme, Note.Note.Pin.TargetApp);
        if (picker.ShowDialog() != true || picker.Chosen is not { } target) return;
        if (!string.Equals(target.AppFile, Note.Note.Pin.TargetApp, StringComparison.OrdinalIgnoreCase)) _pin.Offset = null; // a different app: start from a fresh corner
        SetPin(PinMode.Window, target.Handle, target.AppFile);
        _pin.BringToFront(); // the chosen window may be covered or minimized, and the note would vanish with it
    }

    public void ApplyDefaultPin(PinMode mode)
    {
        if (mode == PinMode.Window) PickWindow();
        else if (mode != PinMode.Floating) { SetPin(mode); Reveal(true); }
    }

    private void OnTargetLost()
    {
        var app = Friendly(Note.Note.Pin.TargetApp);
        _state.Detach();
        Note.Update(Note.Note with { Pin = Note.Note.Pin with { Mode = PinMode.Floating, Offset = _pin.Offset } });
        switch (_workspace.Settings.Current.TargetClosed)
        {
            case TargetClosed.CloseNote: Dispatcher.BeginInvoke(() => _workspace.CloseNote(Note)); return;
            case TargetClosed.PinToDesktop: SetPin(PinMode.Desktop); break;
        }
        Replace();
        Note.Notice = new Notice($"The {app} window closed. This note is safe.", "Choose window", PickWindow);
    }

    private static string Friendly(string? appFile) => string.IsNullOrEmpty(appFile) ? "a window" : System.IO.Path.GetFileNameWithoutExtension(appFile) is { Length: > 0 } n ? char.ToUpper(n[0]) + n[1..] : appFile;

    // ---- Look ----

    private void OnNoteChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed) return;
        if (e.PropertyName == nameof(NoteViewModel.Notice)) { ShowNotice(); return; }
        if (_body is not null && Note.IsChecklist != _body is ChecklistView) ShowBody(); else DressPage();
        ApplyLook();
        if (FindBar.IsVisible) Search(keepPosition: true);
    }

    private void ShowBody()
    {
        var hadFocus = _body is UIElement { IsKeyboardFocusWithin: true };
        _body?.Detach();
        _body = Note.IsChecklist ? new ChecklistView() : new NoteEditor();
        _body.Attach(Note);
        if (_page is null) BodyHost.Content = _body; else _page.Host(_body);
        DressPage();
        if (_body is NoteEditor editor)
        {
            AutomationProperties.SetName(editor, "Note text");
            editor.SelectionChanged += (_, _) => UpdateFormatBar();
            editor.ContextMenu = null;
            editor.ContextMenuOpening += OnEditorMenu;
        }
        else ((ChecklistView)_body).ContextMenuOpening += OnEditorMenu;
        if (hadFocus) Dispatcher.BeginInvoke(() => _body.FocusAt(null), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Puts the text view on a page for ink, or back into the window. An ordinary text note never gets a page, so it works and costs what it always did.
    /// </summary>
    private void DressPage()
    {
        var needed = Note.Input != InputMode.Note || Note.Ink.Count > 0 || Note.Note.Paper.Style != PaperStyle.Blank;
        if (needed != _page is not null)
        {
            var hadFocus = _body is UIElement { IsKeyboardFocusWithin: true };
            if (needed)
            {
                var top = (_body as NoteEditor)?.VerticalOffset ?? 0;
                BodyHost.Content = null;
                BodyHost.Content = _page = new InkSurface(Note, _workspace.Settings, _body!);
                _page.UpdateLayout();
                _page.ScrollTo(0, top);
            }
            else
            {
                var top = _page!.VerticalOffset;
                _page.Detach();
                _page.Release();
                _page = null;
                BodyHost.Content = _body;
                if (_body is NoteEditor editor) { editor.UpdateLayout(); editor.ScrollToVerticalOffset(top); }
            }
            if (hadFocus && _body is NoteEditor text) text.Focus(); else if (hadFocus) _body!.FocusAt(null);
        }
        var draws = Note.Input != InputMode.Note && Note.Ink.IsLoaded;
        ToolsButton.Visibility = draws ? Visibility.Visible : Visibility.Collapsed;
        if (_tools is not null && (!draws || ToolsButton.IsChecked != true)) { _tools.Detach(); ToolsHost.Content = _tools = null; }
        else if (_tools is null && draws && ToolsButton.IsChecked == true)
            ToolsHost.Content = _tools = new InkToolbar(Note, _workspace.Settings, _page!, BackToText, () => _workspace.ShowSettings("Handwriting"), ClearInk);
    }

    private void OnToolsToggle(object sender, RoutedEventArgs e) { DressPage(); BackToText(); }

    /// <summary>In a note that is typed in, the keyboard belongs to the text. The caret stays where it is.</summary>
    private void BackToText()
    {
        if (Note.Input == InputMode.Notepad) _page?.Focus();
        else if (_body is NoteEditor editor) editor.Focus();
        else if (_body is ChecklistView { IsKeyboardFocusWithin: false }) { if (_page is not null) _page.Focus(); else _body.FocusAt(null); }
    }

    private void ClearInk()
    {
        if (_page is null || !DialogWindow.Confirm(this, _theme, "Clear all handwriting in this note?", "The typed text stays. You can undo this until you close the note.", "Clear")) return;
        _page.ClearInk();
    }

    private void SetInput(InputMode mode)
    {
        if (mode == Note.Input) return;
        Note.SetInput(mode);
        BackToText();
    }

    private void ApplyLook()
    {
        var look = Note.Appearance;
        var compact = look.Compact;
        HeaderRow.Height = new GridLength(compact ? 30 : 36);
        _chrome.CaptionHeight = compact ? 30 : 36;
        _chrome.ResizeBorderThickness = new Thickness(Note.IsLocked ? 0 : 6);
        Footer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        TitleBox.Visibility = compact && Note.Title.Length == 0 && !TitleBox.IsKeyboardFocused ? Visibility.Hidden : Visibility.Visible;
        if (_body is NoteEditor editor) { editor.FontSize = look.FontSize; editor.Padding = compact ? new Thickness(9, 0, 6, 8) : new Thickness(9, 2, 6, 8); }
        else if (_body is ChecklistView list) list.FontSize = look.FontSize;

        var brush = (SolidColorBrush)FindResource("Note." + look.Color);
        var frosted = look.Frosted && !_theme.IsHighContrast && _effects.Frost(true);
        if (!frosted) _effects.Frost(false);
        _effects.DarkFrame(_theme.IsDark);
        _effects.Opacity(frosted || _theme.IsHighContrast ? 1 : look.Opacity);
        // With frosted glass only the background is see-through, so text stays fully sharp.
        var tint = frosted ? Color.FromArgb((byte)(255 * look.Opacity * 0.75), brush.Color.R, brush.Color.G, brush.Color.B) : brush.Color;
        _chrome.GlassFrameThickness = frosted ? new Thickness(-1) : new Thickness(0, 0, 0, 1);
        HwndSource.FromHwnd(_handle)!.CompositionTarget!.BackgroundColor = frosted ? Colors.Transparent : brush.Color;
        Background = frosted ? Brushes.Transparent : new SolidColorBrush(tint);
        Root.Background = frosted ? new SolidColorBrush(tint) : null;

        var (icon, text) = _state.Mode switch
        {
            PinMode.Desktop => ("\uE7F4", "Pinned to the desktop"),
            PinMode.Window => ("\uE737", $"Pinned to {Friendly(Note.Note.Pin.TargetApp)}"),
            PinMode.AlwaysOnTop => ("\uE840", "Always on top"),
            _ => ("\uE718", "Pin this note"),
        };
        PinButton.Content = icon;
        PinButton.ToolTip = text + " (Ctrl+P)";
        AutomationProperties.SetName(PinButton, text);
        PinButton.SetResourceReference(ForegroundProperty, _state.Mode == PinMode.Floating ? "TextSecondary" : "Accent");
        LockIcon.Visibility = Note.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        ModeButton.Content = Note.IsChecklist ? "\uE8A4" : "\uE73A";
        ModeButton.ToolTip = (Note.IsChecklist ? "Show as text" : "Show as checklist") + " (Ctrl+Shift+L)";
        AutomationProperties.SetName(ModeButton, Note.IsChecklist ? "Show as text" : "Show as checklist");
    }

    private void UpdateFormatBar() =>
        FormatBar.Visibility = IsKeyboardFocusWithin && _body is NoteEditor { Selection.IsEmpty: false } ? Visibility.Visible : Visibility.Collapsed;

    private void ShowNotice()
    {
        var n = Note.Notice;
        NoticeBar.Visibility = n is null ? Visibility.Collapsed : Visibility.Visible;
        if (n is null) return;
        NoticeText.Text = n.Text;
        NoticeText.SetResourceReference(TextBlock.ForegroundProperty, n.IsError ? "Danger" : "TextPrimary");
        NoticeAction.Content = n.ActionText;
        NoticeAction.Visibility = n.ActionText is null ? Visibility.Collapsed : Visibility.Visible;
        if (_theme.Animate) NoticeBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
    }

    private void OnDismissNotice(object sender, RoutedEventArgs e) => Note.Notice = null;
    private void OnNoticeAction(object sender, RoutedEventArgs e) { var action = Note.Notice?.Action; Note.Notice = null; action?.Invoke(); }

    // ---- Buttons and menus ----

    private void OnNew(object sender, RoutedEventArgs e) => _workspace.Create();
    private void OnToggleMode(object sender, RoutedEventArgs e) => Note.ToggleChecklist();
    private void OnClose(object sender, RoutedEventArgs e) => _workspace.CloseNote(Note);
    private void OnBold(object sender, RoutedEventArgs e) => _body?.Editor?.Toggle(TextStyle.Bold);
    private void OnItalic(object sender, RoutedEventArgs e) => _body?.Editor?.Toggle(TextStyle.Italic);
    private void OnUnderline(object sender, RoutedEventArgs e) => _body?.Editor?.Toggle(TextStyle.Underline);

    private void OnTitleKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Down) { _body?.FocusAt(null); e.Handled = true; }
    }

    /// <summary>
    /// A long title fills the header, so it must also work as a handle: pressing and dragging it moves the note,
    /// a click without moving puts the caret there. While the title is being edited the mouse selects text as usual.
    /// </summary>
    private void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (TitleBox.IsKeyboardFocused || Mouse.LeftButton != MouseButtonState.Pressed) return; // a quick tap may already be over
        e.Handled = true;
        var at = e.GetPosition(TitleBox);
        var before = _pin.Bounds;
        DragMove(); // returns when the button is released
        if (_pin.Bounds != before) return;
        TitleBox.Focus();
        var i = TitleBox.GetCharacterIndexFromPoint(at, true);
        if (i < 0) return;
        var middle = (TitleBox.GetRectFromCharacterIndex(i).X + TitleBox.GetRectFromCharacterIndex(i, true).X) / 2;
        TitleBox.CaretIndex = at.X > middle ? i + 1 : i;
    }

    private void OnPinMenu(object sender, RoutedEventArgs e) => OpenPinMenu();

    private void OpenPinMenu()
    {
        var mode = _state.Mode;
        void Toggle(PinMode m) => SetPin(mode == m ? PinMode.Floating : m);
        Menus.Of(
            Menus.Item("Pin to _desktop", () => Toggle(PinMode.Desktop), check: mode == PinMode.Desktop),
            Menus.Item(mode == PinMode.Window ? $"Pinned to {Friendly(Note.Note.Pin.TargetApp)}. _Change window…" : "Pin to a _window…", PickWindow, check: mode == PinMode.Window),
            Menus.Item("Keep always on _top", () => Toggle(PinMode.AlwaysOnTop), check: mode == PinMode.AlwaysOnTop),
            new Separator(),
            Menus.Item("_Unpin", () => SetPin(PinMode.Floating), enabled: mode != PinMode.Floating),
            new Separator(),
            Menus.Item("_Lock position", () => Note.Update(Note.Note with { Pin = Note.Note.Pin with { Locked = !Note.IsLocked } }), check: Note.IsLocked),
            Menus.Item("_Reset position", ResetPosition)).OpenBelow(PinButton);
    }

    private void OnMoreMenu(object sender, RoutedEventArgs e)
    {
        var look = Note.Appearance;
        MenuItem Colour(NoteColor c, string name)
        {
            var swatch = new Ellipse { Width = 14, Height = 14, StrokeThickness = 1 };
            swatch.SetResourceReference(Shape.FillProperty, "Mark." + c);
            swatch.SetResourceReference(Shape.StrokeProperty, "TextSecondary");
            return Menus.Item(name + (look.Color == c ? "  ✓" : ""), () => Note.SetAppearance(Note.Appearance with { Color = c }), icon: swatch);
        }
        MenuItem Input(InputMode mode, string name, string hint) => Menus.Item(name, () => SetInput(mode), hint, check: Note.Input == mode);
        Menus.Of(
            Menus.Item("_Find", OpenFind, "Ctrl+F"),
            Menus.Item("D_uplicate", () => _workspace.Duplicate(Note), "Ctrl+D"),
            Menus.Item("_Rename", FocusTitle, "F2"),
            new Separator(),
            Menus.Group("_Colour", Colour(NoteColor.Default, "Plain"), Colour(NoteColor.Sand, "Sand"), Colour(NoteColor.Rose, "Rose"), Colour(NoteColor.Sage, "Sage"),
                Colour(NoteColor.Sky, "Sky"), Colour(NoteColor.Lavender, "Lavender"), Colour(NoteColor.Graphite, "Graphite")),
            Menus.Group("_Text size", Menus.Item("_Larger", () => Note.ChangeFontSize(1), "Ctrl+Plus"), Menus.Item("_Smaller", () => Note.ChangeFontSize(-1), "Ctrl+Minus"), Menus.Item("_Reset", () => Note.ChangeFontSize(null), "Ctrl+0")),
            Menus.Group("Trans_parency", new[] { 100, 90, 80, 70, 60, 50, 40 }.Select(v => Menus.Item(v == 100 ? "Solid" : $"{v}% visible", () => Note.SetAppearance(Note.Appearance with { Opacity = v / 100.0 }), check: (int)Math.Round(look.Opacity * 100) == v))),
            Menus.Item("Frosted _glass", () => Note.SetAppearance(Note.Appearance with { Frosted = !look.Frosted }), check: look.Frosted),
            Menus.Item("Co_mpact", () => Note.SetAppearance(Note.Appearance with { Compact = !look.Compact }), check: look.Compact),
            new Separator(),
            Menus.Group("_Input mode", Input(InputMode.Note, "_Note", "Type"), Input(InputMode.Notepad, "Note_pad", "Draw"), Input(InputMode.Both, "_Both", "Type and draw")),
            Menus.Item(Note.IsChecklist ? "Show as te_xt" : "Show as chec_klist", Note.ToggleChecklist, "Ctrl+Shift+L"),
            Note.IsChecklist ? Menus.Item("_Hide completed", Note.ToggleHideCompleted, check: Note.HideCompleted) : null,
            Note.IsChecklist ? Menus.Item("Clear c_ompleted", Note.ClearCompleted, enabled: Note.HasCompleted) : null,
            new Separator(),
            Menus.Item("New _note", () => _workspace.Create(), "Ctrl+N"),
            _workspace.ExportMenu(Note, this),
            Menus.Item("All n_otes…", () => _workspace.ShowManager()),
            Menus.Item("_Settings…", () => _workspace.ShowSettings()),
            _state.Mode is PinMode.Floating or PinMode.AlwaysOnTop ? Menus.Item("Minimi_ze", () => WindowState = WindowState.Minimized) : null,
            new Separator(),
            Menus.Item("Move to T_rash", () => _workspace.Trash(Note))).OpenBelow(MoreButton);
    }

    private void OnEditorMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (_body?.Editor is not { } box) return;
        var selected = !box.Selection.IsEmpty;
        var style = box.SelectionStyle;
        var menu = Menus.Of(
            Menus.Item("Cu_t", box.Cut, "Ctrl+X", enabled: selected), Menus.Item("_Copy", box.Copy, "Ctrl+C", enabled: selected),
            Menus.Item("_Paste", box.Paste, "Ctrl+V"), Menus.Item("Select _all", box.SelectAll, "Ctrl+A"),
            new Separator(),
            Menus.Item("_Bold", () => box.Toggle(TextStyle.Bold), "Ctrl+B", style.HasFlag(TextStyle.Bold)), Menus.Item("_Italic", () => box.Toggle(TextStyle.Italic), "Ctrl+I", style.HasFlag(TextStyle.Italic)),
            Menus.Item("_Underline", () => box.Toggle(TextStyle.Underline), "Ctrl+U", style.HasFlag(TextStyle.Underline)));
        menu.PlacementTarget = box;
        if (e.CursorLeft < 0) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Center; // opened from the keyboard
        menu.IsOpen = true;
    }

    private void FocusTitle() { TitleBox.Visibility = Visibility.Visible; TitleBox.Focus(); TitleBox.SelectAll(); }

    // ---- Shortcuts ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_page?.HandleKey(key, Keyboard.Modifiers) == true) { e.Handled = true; return; }
        var plainBox = Keyboard.FocusedElement is TextBox; // title and find have their own undo
        Action? action = (key, Keyboard.Modifiers) switch
        {
            (Key.N, ModifierKeys.Control) => () => _workspace.Create(),
            (Key.L, ModifierKeys.Control | ModifierKeys.Shift) => Note.ToggleChecklist,
            (Key.P, ModifierKeys.Control) => OpenPinMenu,
            (Key.F, ModifierKeys.Control) => OpenFind,
            (Key.S, ModifierKeys.Control) => () => _ = _workspace.SaveNow(Note),
            (Key.Z, ModifierKeys.Control) when !plainBox => Note.Undo,
            (Key.Y, ModifierKeys.Control) or (Key.Z, ModifierKeys.Control | ModifierKeys.Shift) when !plainBox => Note.Redo,
            (Key.D, ModifierKeys.Control) => () => _workspace.Duplicate(Note),
            (Key.W, ModifierKeys.Control) => () => _workspace.CloseNote(Note),
            (Key.OemPlus or Key.Add, ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)) => () => Note.ChangeFontSize(1),
            (Key.OemMinus or Key.Subtract, ModifierKeys.Control) => () => Note.ChangeFontSize(-1),
            (Key.D0 or Key.NumPad0, ModifierKeys.Control) => () => Note.ChangeFontSize(null),
            (Key.F2, ModifierKeys.None) => FocusTitle,
            (Key.Escape, ModifierKeys.None) when FindBar.IsVisible => CloseFind,
            (Key.Escape, ModifierKeys.None) when Note.Notice is not null => () => Note.Notice = null,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        action();
    }

    // ---- Find ----

    private void OpenFind()
    {
        Note.Flush();
        if (_body?.Editor is { Selection: { IsEmpty: false } s } && !s.Text.Contains('\n')) FindBox.Text = s.Text;
        FindBar.Visibility = Visibility.Visible;
        FindBox.Focus();
        FindBox.SelectAll();
        Search(keepPosition: false);
    }

    private void CloseFind()
    {
        FindBar.Visibility = Visibility.Collapsed;
        var at = _match >= 0 && _match < _matches.Count ? new CaretPosition(_matches[_match].BlockId, _matches[_match].Start) : (CaretPosition?)null;
        (_matches, _match) = ([], -1);
        _body?.FocusAt(at);
    }

    private void Search(bool keepPosition)
    {
        var visible = Note.IsChecklist ? Note.Tasks.Select(t => t.Block) : Note.Note.Document.Blocks;
        _matches = NoteSearch.Find(visible, FindBox.Text);
        _match = _matches.Count == 0 ? -1 : keepPosition ? Math.Clamp(_match, 0, _matches.Count - 1) : 0;
        FindCount.Text = FindBox.Text.Length == 0 ? "" : _matches.Count == 0 ? "None" : $"{_match + 1} of {_matches.Count}";
        if (!keepPosition && _match >= 0) _body?.Show(_matches[_match]);
    }

    private void Step(int by)
    {
        if (_matches.Count == 0) return;
        _match = (_match + by + _matches.Count) % _matches.Count;
        FindCount.Text = $"{_match + 1} of {_matches.Count}";
        _body?.Show(_matches[_match]);
    }

    private void OnFindChanged(object sender, TextChangedEventArgs e) => Search(keepPosition: false);
    private void OnFindNext(object sender, RoutedEventArgs e) => Step(1);
    private void OnFindPrevious(object sender, RoutedEventArgs e) => Step(-1);
    private void OnFindClose(object sender, RoutedEventArgs e) => CloseFind();
    private void OnFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Step(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
        e.Handled = true;
    }
}
