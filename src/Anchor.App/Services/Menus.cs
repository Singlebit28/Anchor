using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Anchor.App.Services;

/// <summary>Small helpers that keep menu definitions readable.</summary>
internal static class Menus
{
    public static MenuItem Item(string text, Action action, string? keys = null, bool? check = null, bool enabled = true, object? icon = null)
    {
        var item = new MenuItem { Header = text, InputGestureText = keys ?? "", IsEnabled = enabled, IsCheckable = check is not null, IsChecked = check == true, Icon = icon };
        AutomationProperties.SetName(item, text.Replace("_", ""));
        if (check is null) item.Click += (_, _) => action();
        else
        {
            // Screen readers change the tick without a click. Later, because a mouse click changes the tick before the menu has closed.
            RoutedEventHandler changed = (_, _) => item.Dispatcher.BeginInvoke(action, DispatcherPriority.Input);
            item.Checked += changed;
            item.Unchecked += changed;
        }
        return item;
    }

    public static MenuItem Group(string text, params IEnumerable<object> children)
    {
        var item = new MenuItem { Header = text };
        foreach (var c in children) item.Items.Add(c);
        return item;
    }

    public static ContextMenu Of(params IEnumerable<object?> items)
    {
        var menu = new ContextMenu();
        foreach (var i in items) if (i is not null) menu.Items.Add(i);
        return menu;
    }

    public static void OpenBelow(this ContextMenu menu, UIElement anchor)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
