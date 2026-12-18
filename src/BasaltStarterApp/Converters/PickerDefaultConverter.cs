using BasaltStarterApp.Models;

namespace BasaltStarterApp.Converters;

/// <summary>
/// Picker item ↔ nullable string. Null is displayed as the ConverterParameter label
/// ("(Basalt default)" = field not set); selecting that label stores null again.
/// </summary>
public class PickerDefaultConverter : IValueConverter
{
    public const string Placeholder = ProfileParameters.NotSetLabel;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? parameter as string ?? Placeholder : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && s == (parameter as string ?? Placeholder) ? null : value;
}
