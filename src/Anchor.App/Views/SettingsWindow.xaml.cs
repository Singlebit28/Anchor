using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Anchor.App.Controls;
using Anchor.App.Services;
using Anchor.Core.Models;
using Anchor.Infrastructure;
using Anchor.Infrastructure.Database;
using Anchor.Windows.Hotkeys;
using Anchor.Windows.Startup;

namespace Anchor.App.Views;

/// <summary>Preferences. Each change is stored and applied at once, so there is no Save button.</summary>
public partial class SettingsWindow : Window
{
    private readonly Workspace _workspace;
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private readonly BackupService _backups;
    private readonly Func<string, bool> _tryHotkey;
    private readonly string _exe = Environment.ProcessPath!;

    /// <param name="tryHotkey">Registers a shortcut now and says whether Windows accepted it.</param>
    public SettingsWindow(Workspace workspace, AppPaths paths, BackupService backups, Func<string, bool> tryHotkey, bool hotkeyWorks)
    {
        (_workspace, _settings, _paths, _backups, _tryHotkey) = (workspace, workspace.Settings, paths, backups, tryHotkey);
        InitializeComponent();
        workspace.Theme.Dress(this);
        var s = _settings.Current;

        Startup.IsChecked = StartupRegistration.IsEnabled(_exe);
        Startup.IsEnabled = !paths.IsPortable;
        if (paths.IsPortable) StartupNote.Visibility = Visibility.Visible;
        Startup.Toggled += (_, _) => { if (!workspace.TryFile(this, "The startup setting could not be changed.", () => StartupRegistration.Set(_exe, Startup.IsChecked == true))) Startup.IsChecked = StartupRegistration.IsEnabled(_exe); };
        Check(RestoreNotes, s.RestoreNotes, (x, v) => x with { RestoreNotes = v });
        Check(ExitOnLast, s.ExitWhenLastNoteCloses, (x, v) => x with { ExitWhenLastNoteCloses = v });
        Choose(DefaultKind, s.DefaultKind, (x, v) => x with { DefaultKind = v }, (NoteKind.Text, "Plain notes"), (NoteKind.Checklist, "Checklists"));
        Choose(SecondLaunch, s.SecondLaunch, (x, v) => x with { SecondLaunch = v }, (Core.Models.SecondLaunch.ShowNotes, "Show my notes"), (Core.Models.SecondLaunch.NewNote, "Create a new note"));
        ShowHotkey(hotkeyWorks);

        Choose(ThemeBox, s.Theme, (x, v) => x with { Theme = v }, (ThemeChoice.System, "Same as Windows"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark"));
        Choose(Motion, s.Motion, (x, v) => x with { Motion = v }, (MotionChoice.System, "Same as Windows"), (MotionChoice.On, "On"), (MotionChoice.Off, "Off"));
        Choose(DefaultColor, s.DefaultAppearance.Color, (x, v) => x with { DefaultAppearance = x.DefaultAppearance with { Color = v } },
            (NoteColor.Default, "Plain"), (NoteColor.Sand, "Sand"), (NoteColor.Rose, "Rose"), (NoteColor.Sage, "Sage"), (NoteColor.Sky, "Sky"), (NoteColor.Lavender, "Lavender"), (NoteColor.Graphite, "Graphite"));
        Slide(Size, SizeLabel, s.DefaultAppearance.FontSize, v => $"Text size: {v:0}", (x, v) => x with { DefaultAppearance = x.DefaultAppearance with { FontSize = v } });
        Slide(OpacitySlider, OpacityLabel, s.DefaultAppearance.Opacity * 100, v => v >= 100 ? "Transparency: solid" : $"Transparency: {v:0}% visible", (x, v) => x with { DefaultAppearance = x.DefaultAppearance with { Opacity = v / 100 } });
        Check(Compact, s.DefaultAppearance.Compact, (x, v) => x with { DefaultAppearance = x.DefaultAppearance with { Compact = v } });
        Check(Frosted, s.DefaultAppearance.Frosted, (x, v) => x with { DefaultAppearance = x.DefaultAppearance with { Frosted = v } });

        Choose(DefaultPin, s.DefaultPinMode, (x, v) => x with { DefaultPinMode = v }, (PinMode.Floating, "Not pinned"), (PinMode.Desktop, "Pinned to the desktop"), (PinMode.AlwaysOnTop, "Always on top"), (PinMode.Window, "Pinned to a window I choose"));
        Check(DefaultLocked, s.DefaultLocked, (x, v) => x with { DefaultLocked = v });
        Choose(TargetClosedBox, s.TargetClosed, (x, v) => x with { TargetClosed = v }, (TargetClosed.KeepFloating, "Leave the note on screen"), (TargetClosed.PinToDesktop, "Pin the note to the desktop"), (TargetClosed.CloseNote, "Close the note, keep it saved"));

        DataFolder.Text = paths.Root + (paths.IsPortable ? "\nPortable: this folder travels with the app." : paths.IsStore ? "\nUninstalling Anchor deletes this folder, with your notes and the automatic backups. Back up to another folder first." : "");
        var assembly = Assembly.GetExecutingAssembly();
        Version.Text = $"Version {assembly.GetName().Version?.ToString(3)}, build {assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}, .NET {Environment.Version}";
        using var licences = assembly.GetManifestResourceStream("Licences.txt");
        if (licences is not null) Licences.Text = new StreamReader(licences).ReadToEnd();
    }

    // ---- Binding helpers: show the stored value, store on change ----

    private bool Store(Func<AppSettings, AppSettings> change) => _workspace.TryFile(this, "The setting could not be saved.", () => _settings.Update(change));

    private void Check(ToggleBox box, bool value, Func<AppSettings, bool, AppSettings> change)
    {
        box.IsChecked = value;
        box.Toggled += (_, _) => { if (!Store(s => change(s, box.IsChecked == true))) box.IsChecked = !box.IsChecked; };
    }

    private void Choose<T>(ComboBox box, T value, Func<AppSettings, T, AppSettings> change, params (T Value, string Text)[] options)
    {
        box.ItemsSource = options.Select(o => o.Text).ToList();
        box.SelectedIndex = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, value));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Store(s => change(s, options[box.SelectedIndex].Value)); };
    }

    private void Slide(Slider slider, TextBlock label, double value, Func<double, string> text, Func<AppSettings, double, AppSettings> change)
    {
        slider.Value = value;
        label.Text = text(value);
        slider.ValueChanged += (_, e) => { label.Text = text(e.NewValue); Store(s => change(s, e.NewValue)); };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return; // an open list or the search box uses Esc first
        e.Handled = true;
        Close();
    }

    // ---- Shortcut ----

    private void ShowHotkey(bool works)
    {
        var keys = _settings.Current.NewNoteHotkey;
        Hotkey.Text = keys.Length == 0 ? "Off" : keys;
        HotkeyStatus.Text = keys.Length == 0 ? "Click the box and press the keys you want." : works ? "Click the box and press other keys to change it." : "Another program already uses these keys. Press a different combination.";
    }

    private void OnHotkeyKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        var m = Keyboard.Modifiers;
        var name = key switch { >= Key.A and <= Key.Z => key.ToString(), >= Key.D0 and <= Key.D9 => key.ToString()[1..], >= Key.F1 and <= Key.F24 => key.ToString(), _ => null };
        if (name is null) return;
        var text = (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (m.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + name;
        if (!KeyChord.TryParse(text, out var chord)) { HotkeyStatus.Text = "Include Ctrl, Alt or the Windows key, so normal typing still works."; return; }
        if (!_tryHotkey(chord.ToString())) { HotkeyStatus.Text = $"{chord} is already used by another program. The previous shortcut still applies."; _tryHotkey(_settings.Current.NewNoteHotkey); return; }
        if (Store(s => s with { NewNoteHotkey = chord.ToString() })) ShowHotkey(true);
    }

    private void OnHotkeyOff(object sender, RoutedEventArgs e) { if (Store(s => s with { NewNoteHotkey = "" })) { _tryHotkey(""); ShowHotkey(true); } }

    // ---- Pinning ----

    private void OnRecover(object sender, RoutedEventArgs e)
    {
        var n = _workspace.RecoverOffScreen();
        PinStatus.Text = n == 0 ? "All open notes are on screen." : n == 1 ? "Moved 1 note back on screen." : $"Moved {n} notes back on screen.";
    }

    private void OnResetAll(object sender, RoutedEventArgs e) { _workspace.ResetAllPositions(); PinStatus.Text = "Open notes are back at their starting place and size."; }

    // ---- Data ----

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = $"Anchor {DateTime.Now:yyyy-MM-dd}", DefaultExt = BackupService.Extension, Filter = $"Anchor backup|*{BackupService.Extension}" };
        if (dialog.ShowDialog(this) != true) return;
        if (!await _workspace.SaveAll()) { DialogWindow.Ask(this, _workspace.Theme, "No backup was made", "Your latest changes could not be saved first. Try again in a moment.", "OK"); return; }
        if (string.Equals(Path.GetFullPath(dialog.FileName), _paths.Database, StringComparison.OrdinalIgnoreCase)) return; // never write over the live file
        if (_workspace.TryFile(this, "The backup could not be made.", () => _backups.Create(dialog.FileName))) DialogWindow.Ask(this, _workspace.Theme, "Backup complete and checked", dialog.FileName, "OK");
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { InitialDirectory = _paths.Backups, Filter = $"Anchor backup|*{BackupService.Extension};*.sticklybackup|All files|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        if (!_workspace.TryFile(this, "This backup cannot be used.", () => NotesDatabase.ValidateForRestore(dialog.FileName))) return;
        if (!DialogWindow.Confirm(this, _workspace.Theme, "Replace all current notes with this backup?", "Your current notes are backed up first, so you can go back. Anchor then restarts.", "Restore")) return;
        _workspace.RestoreRequested?.Invoke(dialog.FileName);
    }

    private void OnExportMarkdown(object sender, RoutedEventArgs e) => _workspace.ExportAll(true, this);
    private void OnExportText(object sender, RoutedEventArgs e) => _workspace.ExportAll(false, this);
    private void OnOpenFolder(object sender, RoutedEventArgs e) => _workspace.TryFile(this, "The folder could not be opened.", () => Process.Start(new ProcessStartInfo(_paths.Root) { UseShellExecute = true })?.Dispose());
    private void OnOpenTrash(object sender, RoutedEventArgs e) => _workspace.ShowManager(trash: true);
}
