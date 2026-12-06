using System.Globalization;

namespace Mining.App.Overlay;

/// <summary>
/// The key the overlay layout is saved under: the monitor's device name and pixel size, e.g.
/// <c>\\.\DISPLAY1|3840x2160</c>. Each PC and each monitor size keeps its own layout; moving the game
/// to another monitor switches to that monitor's layout.
/// </summary>
public static class MonitorKey
{
    public const string UnknownDevice = "unknown";

    public static string For(string deviceName, int widthPx, int heightPx)
    {
        var device = string.IsNullOrWhiteSpace(deviceName) ? UnknownDevice : deviceName.Trim();
        return string.Create(CultureInfo.InvariantCulture, $"{device}|{widthPx}x{heightPx}");
    }
}
