using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Anchor.App.Controls;

/// <summary>Sizes a task's checkbox from the text size (for Width) and keeps it level with the first line of the text (for Margin).</summary>
public sealed class TaskCheckLayout : IValueConverter
{
    public static readonly TaskCheckLayout Instance = new();

    private const double Box = 1.1, Line = 1.33; // times the text size; Line is the line height of Segoe UI

    // Top: the row padding (5) plus half of what the line is taller than the box. Right: 4, because WPF keeps another 5 free for the caret.
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        targetType == typeof(Thickness) ? new Thickness(0, 5 + (double)value * (Line - Box) / 2, 4, 0) : (double)value * Box;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
