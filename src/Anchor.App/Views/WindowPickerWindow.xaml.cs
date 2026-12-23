using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anchor.App.Services;
using Anchor.Windows.WindowTracking;

namespace Anchor.App.Views;

public partial class WindowPickerWindow : Window
{
    public sealed record Entry(TargetWindow Target, string Title, string App, ImageSource? Icon)
    {
        public string Label => $"{Title}, {App}";
        public override string ToString() => Label; // what screen readers fall back to
    }

    private readonly string? _suggested;

    public TargetWindow? Chosen { get; private set; }

    /// <param name="suggestedApp">The app this note was attached to before, preselected if it is open.</param>
    public WindowPickerWindow(Window owner, ThemeService theme, string? suggestedApp)
    {
        InitializeComponent();
        Owner = owner;
        _suggested = suggestedApp;
        theme.Dress(this);
        Activated += (_, _) => Refresh(); // windows may have opened or closed while the user was elsewhere
    }

    private void Refresh()
    {
        var selected = (Windows.SelectedItem as Entry)?.Target.Handle;
        var entries = WindowFinder.List().Select(w => new Entry(w, w.Title, w.AppName, IconOf(w))).ToList();
        Windows.ItemsSource = entries;
        Windows.SelectedItem = entries.FirstOrDefault(e => e.Target.Handle == selected)
            ?? entries.FirstOrDefault(e => e.Target.AppFile.Equals(_suggested, StringComparison.OrdinalIgnoreCase)) ?? entries.FirstOrDefault();
        Empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PinButton.IsEnabled = entries.Count > 0;
        if (selected is null) Windows.Focus();
    }

    private static ImageSource? IconOf(TargetWindow w)
    {
        var icon = WindowFinder.Icon(w, out var owned);
        if (icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.COMException) { return null; } // the window closed meanwhile
        finally { if (owned) WindowFinder.ReleaseIcon(icon); }
    }

    private void OnPin(object sender, RoutedEventArgs e)
    {
        if (Windows.SelectedItem is not Entry entry) return;
        if (WindowFinder.Inspect(entry.Target.Handle) is { } target && target.ProcessId == entry.Target.ProcessId) { Chosen = target; DialogResult = true; return; }
        Problem.Text = "That window has closed. Choose another one.";
        Problem.Visibility = Visibility.Visible;
        Refresh();
    }
}
