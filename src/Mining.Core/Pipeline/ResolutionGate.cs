using System.Globalization;

namespace Mining.Core.Pipeline;

/// <summary>
/// Decides whether a captured frame is tall enough to read. The readers are tuned at the 2160 px
/// reference; much lower resolutions upscale the UI text too far to read reliably.
/// </summary>
public static class ResolutionGate
{
    /// <summary>True when <paramref name="frameHeight"/> (the live frame's <see cref="Frame.Height"/>) is at least <paramref name="minReadable"/>.</summary>
    public static bool IsReadable(int frameHeight, int minReadable) => frameHeight > 0 && frameHeight >= minReadable;

    public static string TooLowText(int frameHeight, int minReadable) =>
        string.Create(CultureInfo.InvariantCulture, $"Resolution too low to read reliably ({frameHeight} px; minimum {minReadable} px)");
}
