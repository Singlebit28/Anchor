using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Anchor.Core.Models;
using Anchor.Windows.Display;

namespace Anchor.App.Services;

/// <summary>Switches light, dark and high-contrast resources while the app runs.</summary>
public sealed class ThemeService : IDisposable
{
    private readonly Application _app;
    private AppSettings _settings = new();
    private string? _current;

    public bool IsDark { get; private set; }
    public bool IsHighContrast => SystemParameters.HighContrast;
    public bool Animate => _settings.Motion switch { MotionChoice.On => true, MotionChoice.Off => false, _ => SystemParameters.ClientAreaAnimation };

    /// <summary>Raised after new resources are in place.</summary>
    public event Action? Changed;

    public ThemeService(Application app)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    public void Apply(AppSettings settings)
    {
        _settings = settings;
        IsDark = settings.Theme == ThemeChoice.Dark || (settings.Theme == ThemeChoice.System && SystemUsesDark());
        var name = IsHighContrast ? "HighContrast" : IsDark ? "Dark" : "Light";
        if (name == _current && !IsHighContrast) return; // there are several high-contrast themes
        _current = name;
        var fluent = name == "HighContrast" ? "HC" : name;
        Swap(0, "PresentationFramework.Fluent", $"Fluent.{fluent}");
        Swap(1, "Anchor", name);
        if (!IsHighContrast) UseOwnAccent();
        Changed?.Invoke();
    }

    /// <summary>Windows controls normally take the user's system accent. Anchor has its own, so the few brushes in use are redirected.</summary>
    private void UseOwnAccent()
    {
        var own = _app.Resources.MergedDictionaries[1];
        void Set(string brush, params string[] keys) { foreach (var k in keys) own[k] = own[brush]; }
        Set("Accent", "AccentButtonBackground", "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked", "SliderThumbBackground", "SliderThumbBackgroundPressed",
            "SliderTrackValueFill", "SliderTrackValueFillPressed", "SliderTrackValueFillPointerOver", "TextControlFocusedBorderBrush", "TextControlElevationBorderFocusedBrush", "TextControlSelectionHighlightColor", "ComboBoxBorderBrushFocused", "ComboBoxItemPillFillBrush", "AccentFillColorDefaultBrush");
        Set("AccentHover", "AccentButtonBackgroundPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "SliderThumbBackgroundPointerOver", "AccentFillColorSecondaryBrush");
        Set("AccentPressed", "AccentButtonBackgroundPressed", "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed", "AccentFillColorTertiaryBrush");
        Set("OnAccent", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed");
    }

    private void Swap(int slot, string assembly, string file)
    {
        // Matched by address, not by instance: WPF replaces the Fluent dictionary with its own copy behind our back.
        var merged = _app.Resources.MergedDictionaries;
        var next = new ResourceDictionary { Source = new Uri($"pack://application:,,,/{assembly};component/Themes/{file}.xaml") };
        var old = merged.FirstOrDefault(d => d.Source?.OriginalString is { } s && s.Contains(assembly + ";") && !s.EndsWith("/Controls.xaml"));
        if (old is null) merged.Insert(slot, next); else merged[merged.IndexOf(old)] = next;
    }

    /// <summary>Gives an ordinary window (with a Windows title bar) a matching frame.</summary>
    public void Dress(Window window)
    {
        void Frame() { if (new WindowInteropHelper(window).Handle is var h and not 0) new WindowEffects(h).DarkFrame(IsDark); }
        window.SourceInitialized += (_, _) => Frame();
        Changed += Frame;
        window.Closed += (_, _) => Changed -= Frame;
    }

    private static bool SystemUsesDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    private void OnPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
            _app.Dispatcher.BeginInvoke(() => Apply(_settings));
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
}
