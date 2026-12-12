using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Frames;

/// <summary>
/// Caps the size of a normalised frame so a tiny uiHeight or a very wide frame can neither overflow
/// nor allocate gigabytes: such a frame is treated as unreadable.
/// </summary>
public static class ScaleAwarePixelBudget
{
    /// <summary>The most pixels a normalised frame may have (64 million; a 4K frame is 8.3 million).</summary>
    public const long MaxPixels = 64_000_000;

    /// <summary>True when <paramref name="width"/> x <paramref name="height"/> rescaled to the reference for <paramref name="uiHeight"/> stays within <see cref="MaxPixels"/>.</summary>
    public static bool Fits(int width, int height, int uiHeight)
    {
        if (width <= 0 || height <= 0 || uiHeight <= 0) return false;
        var factor = (double)FrameNormalizer.ReferenceHeight / uiHeight;
        // Same rounding as FrameNormalizer.Resize, in double so nothing overflows.
        var w = Math.Max(1.0, Math.Round(width * factor));
        var h = Math.Max(1.0, Math.Round(height * factor));
        return w * h <= MaxPixels;
    }
}

internal static class ScaleAware
{
    /// <summary>Frames smaller than this on either side cannot hold a tag or a panel.</summary>
    public const int MinSide = 16;

    /// <summary>
    /// The normalised frame, or null when the frame is too small, uiHeight is not positive, or the
    /// normalised frame would exceed <see cref="ScaleAwarePixelBudget.MaxPixels"/>.
    /// </summary>
    public static NormalizedFrame? Normalize(Frame f, Func<Frame, int>? uiHeight)
    {
        if (f.Width < MinSide || f.Height < MinSide) return null;
        var height = uiHeight?.Invoke(f) ?? f.Height;
        if (!ScaleAwarePixelBudget.Fits(f.Width, f.Height, height)) return null;
        return FrameNormalizer.ToReference(f, height);
    }
}

/// <summary>
/// Runs <paramref name="inner"/> on the frame rescaled to <see cref="FrameNormalizer.ReferenceHeight"/>
/// and maps every rectangle back to the original frame's pixels.
/// </summary>
/// <param name="uiHeight">Height of the full game frame a given image shows; default the image's own height.</param>
public sealed class ScaleAwarePingReader(IPingReader inner, Func<Frame, int>? uiHeight = null) : IPingReader
{
    public IReadOnlyList<PingReading> Read(Frame f)
    {
        if (ScaleAware.Normalize(f, uiHeight) is not { } n) return [];
        return inner.Read(n.Frame)
            .Select(p => p with { Bounds = n.ToSource(p.Bounds), TextBounds = p.TextBounds is { } t ? n.ToSource(t) : null })
            .ToList();
    }
}

/// <summary>A panel reader that also wants to know how much the frame was enlarged to reach the reference (Factor: 2 for 1080p).</summary>
public interface ISourceScaleAwarePanelReader : IPanelReader
{
    PanelReading? Read(Frame f, double sourceFactor);
}

/// <inheritdoc cref="ScaleAwarePingReader"/>
public sealed class ScaleAwarePanelReader(IPanelReader inner, Func<Frame, int>? uiHeight = null) : IPacedPanelReader
{
    /// <summary>Passed to the inner reader when it rests between searches; ignored otherwise.</summary>
    public bool MayRest
    {
        get => inner is not IPacedPanelReader paced || paced.MayRest;
        set { if (inner is IPacedPanelReader paced) paced.MayRest = value; }
    }

    public bool LastLookRested { get; private set; }

    public PanelReading? Read(Frame f)
    {
        LastLookRested = false;
        if (ScaleAware.Normalize(f, uiHeight) is not { } n) return null;
        try
        {
            return ReadNormalized(n);
        }
        finally
        {
            LastLookRested = inner is IPacedPanelReader { LastLookRested: true };
        }
    }

    private PanelReading? ReadNormalized(NormalizedFrame n)
    {
        if ((inner is ISourceScaleAwarePanelReader scaled ? scaled.Read(n.Frame, n.Factor) : inner.Read(n.Frame)) is not { } p) return null;
        return p with
        {
            Bounds = n.ToSource(p.Bounds),
            BadgeBounds = n.ToSource(p.BadgeBounds),
            Rows = p.Rows.Select(r => r with { Bounds = n.ToSource(r.Bounds) }).ToList(),
        };
    }
}
