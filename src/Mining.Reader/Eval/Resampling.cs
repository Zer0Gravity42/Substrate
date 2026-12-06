using Mining.Core.Pipeline;
using Mining.Reader.Frames;

namespace Mining.Reader.Eval;

/// <summary>ReaderEval's <c>--resample</c>: approximates lower-resolution screens from the labelled ones.</summary>
public static class Resampling
{
    /// <summary>Parses "2160,1440,1080" into heights; throws <see cref="FormatException"/> on anything else.</summary>
    public static IReadOnlyList<int> ParseHeights(string spec)
    {
        var heights = new List<int>();
        foreach (var part in spec.Split(','))
        {
            if (!int.TryParse(part.Trim(), out var h) || h <= 0)
                throw new FormatException($"--resample expects positive heights separated by commas, got \"{spec}\"");
            heights.Add(h);
        }
        return heights;
    }

    /// <summary>
    /// Area-resamples a labelled frame as if its screen were <paramref name="targetHeight"/> high, scaling the
    /// screen height with it. Never enlarges: a target at or above the screen height returns the frame as is.
    /// </summary>
    /// <param name="screenHeight">The label's ScreenHeight; null means the frame's own height.</param>
    public static (Frame Frame, int ScreenHeight) ResampleCase(Frame f, int? screenHeight, int targetHeight)
    {
        var screen = screenHeight ?? f.Height;
        if (targetHeight >= screen) return (f, screen);
        return (FrameNormalizer.Resize(f, (double)targetHeight / screen), targetHeight);
    }
}
