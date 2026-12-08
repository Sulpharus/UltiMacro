using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;

namespace UltiMacro;

/// <summary>Shows enum values as words: "PixelMatches" → "Pixel matches".</summary>
public sealed class EnumLabel : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Regex.Replace(value?.ToString() ?? "", "(?<=[a-z])([A-Z])", m => " " + m.Value.ToLowerInvariant());

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
