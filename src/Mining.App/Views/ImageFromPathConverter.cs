using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Mining.App.Views;

/// <summary>
/// A file path to a picture for an Image control; null (no picture) when the path is empty or the file is gone. Decoded 480 wide
/// to save memory, unless the parameter is "full".
/// </summary>
public sealed class ImageFromPathConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || path.Length == 0 || !File.Exists(path)) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (!string.Equals(parameter as string, "full", StringComparison.OrdinalIgnoreCase)) image.DecodePixelWidth = 480;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
