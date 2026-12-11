using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Frames;

/// <summary>A frame rescaled to the reference UI height. Factor = normalised / original.</summary>
public sealed record NormalizedFrame(Frame Frame, double Factor)
{
    // Absorbs floating-point noise such as 200 / (2160 / 3240.0) = 300.00000000000006.
    private const double Epsilon = 1e-9;

    /// <summary>Maps a rectangle in normalised pixels back to original pixels, rounded outward.</summary>
    public PixelRect ToSource(PixelRect r)
    {
        var x0 = (int)Math.Floor(r.X / Factor + Epsilon);
        var y0 = (int)Math.Floor(r.Y / Factor + Epsilon);
        var x1 = (int)Math.Ceiling((r.X + r.Width) / Factor - Epsilon);
        var y1 = (int)Math.Ceiling((r.Y + r.Height) / Factor - Epsilon);
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }
}

/// <summary>
/// Rescales frames so the game UI is always <see cref="ReferenceHeight"/> pixels high, whatever the
/// monitor, resolution or scaling. Readers read only the normalised frame.
/// </summary>
public static class FrameNormalizer
{
    public const int ReferenceHeight = 2160;

    /// <param name="uiHeight">Height of the full game frame this image shows (the image may be a crop of it).</param>
    public static NormalizedFrame ToReference(Frame f, int uiHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(uiHeight);
        // The ping and the panel reader each ask for the same frame at the same height in one look; the second asks the
        // first's answer (a 1080p frame takes about half a second to enlarge). Frames are never changed after capture, so
        // the frame instance is the key. One slot: the next look's frame replaces it. A race only repeats the work.
        if (_last is { } known && ReferenceEquals(known.Source, f) && known.UiHeight == uiHeight) return known.Result;
        var factor = (double)ReferenceHeight / uiHeight;
        var result = new NormalizedFrame(Resize(f, factor), factor);
        _last = new Cached(f, uiHeight, result);
        return result;
    }

    private sealed record Cached(Frame Source, int UiHeight, NormalizedFrame Result);

    private static volatile Cached? _last;

    /// <summary>
    /// Scales a BGRA frame by <paramref name="factor"/>: area average when shrinking, bilinear when
    /// enlarging. The output is round(width * factor) x round(height * factor), at least 1 x 1.
    /// A factor of 1.0 returns the same instance.
    /// </summary>
    public static Frame Resize(Frame f, double factor)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (!(factor > 0) || double.IsInfinity(factor))
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "must be a positive finite number");
        if (factor == 1.0) return f;

        var w = Math.Max(1, (int)Math.Round(f.Width * factor));
        var h = Math.Max(1, (int)Math.Round(f.Height * factor));

        // Separable: horizontal into an intermediate (w x source height), then vertical.
        var xTaps = Taps(f.Width, w);
        var mid = new byte[w * f.Height * 4];
        for (var y = 0; y < f.Height; y++)
        {
            var src = y * f.Width * 4;
            var dst = y * w * 4;
            for (var x = 0; x < w; x++)
                Blend(f.Bgra, src, 4, xTaps[x], mid, dst + x * 4);
        }

        var yTaps = Taps(f.Height, h);
        var output = new byte[w * h * 4];
        var rowBytes = w * 4;
        for (var y = 0; y < h; y++)
        {
            var dst = y * rowBytes;
            for (var x = 0; x < w; x++)
                Blend(mid, x * 4, rowBytes, yTaps[y], output, dst + x * 4);
        }
        return new Frame(w, h, output);
    }

    private readonly record struct Tap(int Index, double Weight);

    /// <summary>Writes the weighted sum of the 4 channels at base + tap.Index * stride.</summary>
    private static void Blend(byte[] src, int baseOffset, int stride, Tap[] taps, byte[] dst, int dstOffset)
    {
        double b = 0, g = 0, r = 0, a = 0;
        foreach (var t in taps)
        {
            var i = baseOffset + t.Index * stride;
            b += src[i] * t.Weight;
            g += src[i + 1] * t.Weight;
            r += src[i + 2] * t.Weight;
            a += src[i + 3] * t.Weight;
        }
        dst[dstOffset] = ToByte(b);
        dst[dstOffset + 1] = ToByte(g);
        dst[dstOffset + 2] = ToByte(r);
        dst[dstOffset + 3] = ToByte(a);
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    /// <summary>For each output index along one axis, the source indices and weights (summing to 1).</summary>
    private static Tap[][] Taps(int srcLen, int dstLen)
    {
        var scale = (double)dstLen / srcLen;
        var taps = new Tap[dstLen][];
        for (var i = 0; i < dstLen; i++)
        {
            if (dstLen < srcLen)
            {
                // Area average: output pixel i covers source [start, end).
                var start = i / scale;
                var end = Math.Min(srcLen, (i + 1) / scale);
                var list = new List<Tap>();
                for (var s = (int)Math.Floor(start); s < end; s++)
                {
                    var overlap = Math.Min(end, s + 1) - Math.Max(start, s);
                    if (overlap > 0) list.Add(new Tap(s, overlap * scale));
                }
                taps[i] = [.. list];
            }
            else
            {
                // Bilinear on pixel centres, clamped at the edges.
                var c = Math.Clamp((i + 0.5) / scale - 0.5, 0, srcLen - 1);
                var i0 = (int)Math.Floor(c);
                var i1 = Math.Min(i0 + 1, srcLen - 1);
                var t = c - i0;
                taps[i] = t == 0 || i1 == i0 ? [new Tap(i0, 1)] : [new Tap(i0, 1 - t), new Tap(i1, t)];
            }
        }
        return taps;
    }
}
