using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Workspace.UI.Converters;

/// <summary>Parses an extension badge color (<c>#rrggbb</c>) into a brush.</summary>
public sealed class BadgeColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text && Color.TryParse(text, out var color) ? new SolidColorBrush(color) : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
