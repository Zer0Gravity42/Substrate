using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;

namespace Mining.Reader.Hud;

/// <summary>An opaque RGB colour.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2} ({R},{G},{B})";
}

/// <summary>
/// Samples the colour of the translucent box behind a game ping tag: the ship's HUD colour. Works in
/// the frame's own pixels at any resolution: every distance is a fraction of the tag's height.
/// <para>
/// The box tints the scene at a low opacity (<see cref="GameAlpha"/>), so what the screen shows inside it depends
/// on the sky behind. The sampler takes the median colour inside the box (the icon slot included;
/// text, its anti-aliased edges, bright and violet icon pixels are left out) and the median
/// just outside it (bands left and right), and un-blends: box = outside + (inside - outside) / alpha.
/// That recovers the HUD's own saturated colour, which the overlay draws (at its own 50 %).
/// </para>
/// </summary>
public static class HudColourSampler
{
    // All relative to the tag height T (tag bounds = icon + text; measured on 4K Argo tags, T = 21-22 px:
    // the box ends about 0.4 T left of the icon, 0.25 T right of the text and 1-2 px above and below).
    // The icon slot is box interior too: only the icon's own (bright or violet) pixels are left out.
    private const double LeftNear = 0.65, LeftFar = 1.0;
    private const double RightNear = 0.5, RightFar = 0.85;
    private const double AboveNear = 0.25, AboveFar = 0.6;
    private const int MinTagHeight = 6;           // smaller tags have too few pixels to tell box from text
    private const int MinInside = 12;             // pixels left inside after the text and icon are taken out
    private const int MinOutside = 8;
    /// <summary>Least |R|+|G|+|B| difference between inside and outside for the box to count as found.</summary>
    public const int MinContrast = 24;

    /// <summary>
    /// The opacity the game's tag box tints the scene with, used to un-blend: measured on the fixtures
    /// (the value that gives the least spread of the recovered colour over four Argo and three Hyun
    /// tags; see HudColourTests.Fixtures_AlphaSweep and task-19-report.md).
    /// </summary>
    public const double GameAlpha = 0.35;

    /// <summary>Least HSV saturation ((max - min) / max) of a recovered colour: a near-grey result is sky or noise, not a HUD colour.</summary>
    public const double MinSaturation = 0.3;

    /// <summary>The box colour, or null when the tag is degenerate, off the frame, no box shows against the sky, or the result is near-grey.</summary>
    public static Rgb? Sample(Frame f, PixelRect gameTag) => Sample(f, gameTag, GameAlpha);

    /// <summary>As <see cref="Sample(Frame, PixelRect)"/>, un-blending at <paramref name="alpha"/> (0 &lt; alpha &lt;= 1).</summary>
    public static Rgb? Sample(Frame f, PixelRect gameTag, double alpha)
    {
        if (!(alpha > 0 && alpha <= 1)) throw new ArgumentOutOfRangeException(nameof(alpha), alpha, "must be in (0, 1]");
        if (MeasureBox(f, gameTag) is not var (a, b)) return null;
        var c = new Rgb(Unblend(a.R, b.R, alpha), Unblend(a.G, b.G, alpha), Unblend(a.B, b.B, alpha));
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        var min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max == 0 || (double)(max - min) / max < MinSaturation) return null;
        return c;
    }

    /// <summary>Box colour = outside + (inside - outside) / alpha, clamped to 0..255.</summary>
    private static byte Unblend(int inside, int outside, double alpha) =>
        (byte)Math.Clamp((int)Math.Round(outside + (inside - outside) / alpha), 0, 255);

    /// <summary>
    /// The median colour inside the box and just outside it, or null when the tag is degenerate, off the
    /// frame, or the two differ by less than <see cref="MinContrast"/> (no box shows against the sky).
    /// </summary>
    internal static ((int R, int G, int B) Inside, (int R, int G, int B) Outside)? MeasureBox(Frame f, PixelRect gameTag)
    {
        if (f is null || f.Bgra is null || f.Width <= 0 || f.Height <= 0 || f.Bgra.Length < (long)f.Width * f.Height * 4)
            return null;
        var t = gameTag.Height;
        if (t < MinTagHeight || gameTag.Width < t) return null;
        if (gameTag.X < 0 || gameTag.Y < 0 || (long)gameTag.X + gameTag.Width > f.Width || (long)gameTag.Y + gameTag.Height > f.Height)
            return null;

        int R(double k) => (int)Math.Round(k * t);
        var left = gameTag.X;
        var right = gameTag.X + gameTag.Width; // exclusive
        var top = gameTag.Y;
        var bottom = gameTag.Y + gameTag.Height;

        // Inside: the text part of the tag, without the text (dilated by one pixel), violet or bright pixels.
        var ix0 = left;
        if (right - ix0 < 2) return null;
        var text = new bool[(right - ix0 + 2) * (bottom - top + 2)];
        var tw = right - ix0 + 2;
        for (var y = top; y < bottom; y++)
            for (var x = ix0; x < right; x++)
                if (IsTextLike(f, x, y))
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var cx = x + dx - ix0 + 1;
                            var cy = y + dy - top + 1;
                            if (cx >= 0 && cy >= 0 && cx < tw && cy < bottom - top + 2) text[cy * tw + cx] = true;
                        }
        var inside = new Samples();
        for (var y = top; y < bottom; y++)
            for (var x = ix0; x < right; x++)
                if (!text[(y - top + 1) * tw + (x - ix0 + 1)])
                    inside.Add(f, x, y);
        if (inside.Count < MinInside) return null;

        // Outside: bands beyond the box's ends on the same rows (the sky right beside the box: the sky
        // above it is often a different shade); the band above only when those are off the frame.
        var outside = new Samples();
        outside.AddRect(f, left - R(LeftFar), top, left - R(LeftNear), bottom);
        outside.AddRect(f, right + R(RightNear), top, right + R(RightFar), bottom);
        if (outside.Count < MinOutside)
            outside.AddRect(f, ix0, top - R(AboveFar), right, top - R(AboveNear));
        if (outside.Count < MinOutside) return null;

        var a = inside.Median();
        var b = outside.Median();
        if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < MinContrast) return null;
        return (a, b);
    }

    /// <summary>Inside the box: text (near-white), the violet icon, or anything bright and pale enough to be part of either.</summary>
    private static bool IsTextLike(Frame f, int x, int y)
    {
        var o = (y * f.Width + x) * 4;
        byte b = f.Bgra[o], g = f.Bgra[o + 1], r = f.Bgra[o + 2];
        return IsLight(r, g, b) || PingTagFinder.IsViolet(r, g, b);
    }

    /// <summary>
    /// Near-white or bright and pale (text and its anti-aliased edges). Outside the box only this is left
    /// out: a bright blue sky passes the violet test (measured 47c4f8), so violet is not.
    /// </summary>
    private static bool IsLight(byte r, byte g, byte b) =>
        PingTagFinder.IsText(r, g, b) || (r + g + b >= 3 * 0xb0 && Math.Min(r, Math.Min(g, b)) >= 0x80);

    /// <summary>Per-channel colour values for a median.</summary>
    private sealed class Samples
    {
        private readonly List<byte> _r = [], _g = [], _b = [];

        public int Count => _r.Count;

        public void Add(Frame f, int x, int y)
        {
            var o = (y * f.Width + x) * 4;
            byte b = f.Bgra[o], g = f.Bgra[o + 1], r = f.Bgra[o + 2];
            _b.Add(b); _g.Add(g); _r.Add(r);
        }

        /// <summary>[x0, x1) x [y0, y1) clipped to the frame, light (text) pixels left out.</summary>
        public void AddRect(Frame f, int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
            x1 = Math.Min(f.Width, x1); y1 = Math.Min(f.Height, y1);
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var o = (y * f.Width + x) * 4;
                    if (!IsLight(f.Bgra[o + 2], f.Bgra[o + 1], f.Bgra[o]))
                        Add(f, x, y);
                }
        }

        public (int R, int G, int B) Median() => (Mid(_r), Mid(_g), Mid(_b));

        private static int Mid(List<byte> v)
        {
            v.Sort();
            return v[v.Count / 2];
        }
    }
}
