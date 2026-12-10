using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace RailReader2.Views;

/// <summary>Turns an inherited font size into a fraction of it (ConverterParameter = fraction of the
/// 14-pt base), so small text follows the UI font scale instead of staying a fixed size.</summary>
public sealed class RelativeFontSizeConverter : IValueConverter
{
    public static readonly RelativeFontSizeConverter Instance = new();
    private const double Base = 14.0;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double size = value is double d && d > 0 ? d : Base;
        double px = parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : Base;
        return size * px / Base;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
