using System.Globalization;
using Avalonia.Data.Converters;

namespace Workspace.UI.Converters;

/// <summary>True when both bound values are the same instance, e.g. an item and the active item.</summary>
public sealed class ReferenceEqualsConverter : IMultiValueConverter
{
    public static ReferenceEqualsConverter Instance { get; } = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count == 2 && values[0] is not null && ReferenceEquals(values[0], values[1]);
}
