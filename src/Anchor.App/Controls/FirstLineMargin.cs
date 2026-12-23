using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Anchor.App.Controls;

/// <summary>Keeps a task's checkbox level with the first line of its text at any text size.</summary>
public sealed class FirstLineMargin : IValueConverter
{
    public static readonly FirstLineMargin Instance = new();

    // Row padding (5) plus half of what the line (1.33 x font size) is taller than the 18-unit box.
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => new Thickness(0, Math.Max(0, 5 + ((double)value * 1.33 - 18) / 2), 8, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
