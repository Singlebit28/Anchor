using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Anchor.App.Services;

namespace Anchor.App.Views;

/// <summary>A short question or message in the app's own style.</summary>
public partial class DialogWindow : Window
{
    private int _result = -1;

    private DialogWindow() => InitializeComponent();

    /// <summary>
    /// Returns the index of the chosen button, or -1 if dismissed. The first button is the default and the
    /// last one is the safe way out that Escape chooses.
    /// </summary>
    public static int Ask(Window? owner, ThemeService? theme, string heading, string body, params string[] buttons) => Ask(owner, theme, heading, body, false, buttons);

    private static int Ask(Window? owner, ThemeService? theme, string heading, string body, bool irreversible, string[] buttons)
    {
        var d = Create(owner, theme, heading, body);
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = new Button { Content = buttons[i], MinWidth = 88, Margin = new Thickness(8, 0, 0, 0), IsDefault = i == (irreversible ? buttons.Length - 1 : 0), IsCancel = i == buttons.Length - 1 && i > 0 };
            if (i == 0 && irreversible) b.SetResourceReference(ForegroundProperty, "Danger");
            else if (i == 0) b.SetResourceReference(StyleProperty, "AccentButtonStyle");
            b.Click += (_, _) => { d._result = index; d.DialogResult = true; };
            d.Buttons.Children.Add(b);
        }
        d.ShowDialog();
        return d._result;
    }

    /// <summary>For actions that cannot be undone: Enter chooses Cancel, so the action needs a deliberate click.</summary>
    public static bool ConfirmIrreversible(Window? owner, ThemeService? theme, string heading, string body, string action) => Ask(owner, theme, heading, body, true, [action, "Cancel"]) == 0;

    public static bool Confirm(Window? owner, ThemeService? theme, string heading, string body, string action) => Ask(owner, theme, heading, body, action, "Cancel") == 0;

    /// <summary>Asks for one line of text. Null means cancelled.</summary>
    public static string? Prompt(Window? owner, ThemeService? theme, string heading, string value)
    {
        var d = Create(owner, theme, heading, "");
        d.Body.Visibility = Visibility.Collapsed;
        d.Input.Visibility = Visibility.Visible;
        d.Input.Text = value;
        AutomationProperties.SetName(d.Input, heading);
        d.Loaded += (_, _) => { d.Input.Focus(); d.Input.SelectAll(); };
        var ok = new Button { Content = "Save", MinWidth = 88, IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => d.DialogResult = true;
        d.Buttons.Children.Add(ok);
        d.Buttons.Children.Add(new Button { Content = "Cancel", MinWidth = 88, Margin = new Thickness(8, 0, 0, 0), IsCancel = true });
        return d.ShowDialog() == true ? d.Input.Text.Trim() : null;
    }

    private static DialogWindow Create(Window? owner, ThemeService? theme, string heading, string body)
    {
        var d = new DialogWindow();
        d.Heading.Text = heading;
        d.Body.Text = body;
        if (owner is { IsVisible: true }) d.Owner = owner; else { d.WindowStartupLocation = WindowStartupLocation.CenterScreen; d.ShowInTaskbar = true; }
        theme?.Dress(d);
        return d;
    }
}
