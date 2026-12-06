using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Mining.App.Views;

/// <summary>A 0..1 fraction as a star column width (or, for <see cref="Rest"/>, the rest of it): a bar that fills that share.</summary>
public sealed class StarConverter : IValueConverter
{
    private readonly bool _rest;

    private StarConverter(bool rest) => _rest = rest;

    public static StarConverter Instance { get; } = new(false);
    public static StarConverter Rest { get; } = new(true);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var f = value is double d && double.IsFinite(d) ? Math.Clamp(d, 0, 1) : 0;
        return new GridLength(_rest ? 1 - f : f, GridUnitType.Star);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
