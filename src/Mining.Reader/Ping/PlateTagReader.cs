using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>Knobs of <see cref="PlateTagReader"/>; the defaults are the measured ones.</summary>
public sealed record PlateTagOptions
{
    /// <summary>A digit is believed only when the network's top class has at least this probability.</summary>
    public double MinDigit { get; init; } = 0.80;

    /// <summary>The thousands comma likewise.</summary>
    public double MinComma { get; init; } = 0.60;
}

/// <summary>
/// Reads the ping marker of the Argo HUD at the game's default field of view: an orange map pin on a dark plate with
/// the signature number beside it ("21,500"), drawn near the top centre of the screen. The layout never varies, so
/// instead of searching the whole frame for text the reader looks in one region (a band around the marker) for the
/// pin, cuts the near-white, unsaturated pixels right of it into one component per glyph, and names each glyph with
/// <see cref="GlyphNet"/>. It rests on a plate-learned threshold, a pin check that tells the marker from every other
/// text, and digits as their own components; the glyphs are named by our own classifier.
/// <para>
/// A number is returned only when all of these hold: the pin is found; the glyph count is 4 to 7 with the comma in the
/// fourth place from the right; every glyph is named with the options' minimum probability; and, when text recognition
/// is given, it does not <em>contradict</em> the digits (an empty or partial read says nothing; a complete read that
/// differs, or a partial read that is not a piece of the digits, refuses). Anything else that has a pin comes back
/// Unclear with the reason, so the overlay can show "Reading…". Without a pin nothing is returned, which lets a
/// fallback reader look at the whole frame.
/// </para>
/// Region and size limits are fractions of the frame height (2160 reference). Never throws.
/// </summary>
public sealed class PlateTagReader : IPingReader
{
    public const string ReasonGlyphCount = "glyph count";
    public const string ReasonUnsureGlyph = "unsure glyph";
    public const string ReasonFormat = "not a thousands number";
    public const string ReasonOcrDisagrees = "text recognition disagrees";

    private readonly GlyphNet _net;
    private readonly ITextReader? _ocr;
    private readonly PlateTagOptions _o;

    public PlateTagReader(GlyphNet net, ITextReader? ocr = null, PlateTagOptions? options = null)
    {
        _net = net ?? throw new ArgumentNullException(nameof(net));
        _ocr = ocr;
        _o = options ?? new PlateTagOptions();
    }

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        try
        {
            return ReadCore(f) is { } r ? [r] : [];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
    }

    private PingReading? ReadCore(Frame f)
    {
        if (f.Width < 640 || f.Height < 360) return null;
        var s = f.Height / 2160.0;
        var rx0 = Math.Max(0, (int)(1600 * s));
        var rx1 = Math.Min(f.Width, (int)(2300 * s));
        var ry0 = Math.Max(0, (int)(640 * s));
        var ry1 = Math.Min(f.Height, (int)(790 * s));
        if (rx1 - rx0 < 8 || ry1 - ry0 < 8) return null;

        var pin = FindPin(f, rx0, ry0, rx1 - rx0, ry1 - ry0, s);
        if (pin is not { } p) return null;

        var gx0 = rx0 + p.X + p.W + (int)(4 * s);
        var gx1 = Math.Min(f.Width, rx0 + p.X + p.W + (int)(260 * s));
        var gy0 = Math.Max(0, ry0 + p.Y - (int)(6 * s));
        var gy1 = Math.Min(f.Height, ry0 + p.Y + p.H + (int)(6 * s));
        var plate = new PixelRect(rx0 + p.X - (int)(6 * s), gy0, 0, gy1 - gy0);
        if (gx1 - gx0 < 16 || gy1 - gy0 < 8) return Unclear(plate with { Width = (int)(120 * s) }, null, ReasonGlyphCount, 0, null);

        var band = Band.Cut(f, gx0, gy0, gx1 - gx0, gy1 - gy0);
        var comps = band.Components(s);
        // A translucent plate over a bright sky is brighter than the threshold learnt from the band (its 60th percentile is
        // mostly sky), so plate and digits join into one blob: look again at white ink only (digits peak at 255 and are
        // unsaturated; the plate is violet).
        if (comps.Count is < 4 or > 7)
        {
            var white = band.Components(s, WhiteFloor, WhiteMaxSaturation);
            if (white.Count is >= 4 and <= 7) comps = white;
        }
        var tagRight = comps.Count > 0 ? gx0 + comps.Max(c => c.X + c.W) : gx0 + (int)(100 * s);
        var bounds = new PixelRect(plate.X, plate.Y, Math.Max(1, tagRight + (int)(10 * s) - plate.X), plate.Height);
        PixelRect? text = comps.Count > 0
            ? new PixelRect(gx0 + comps.Min(c => c.X), gy0 + comps.Min(c => c.Y),
                comps.Max(c => c.X + c.W) - comps.Min(c => c.X), comps.Max(c => c.Y + c.H) - comps.Min(c => c.Y))
            : null;

        // A pin with no row of digits beside it is not a tag. The extraction and fracture mode arrows at the top centre, laser
        // streaks and bulkhead edges are all orange or red blobs of a pin's size, and answered "Reading…" every look (41 of 46
        // reads on 607 tester frames, 2026-12-11; the real tags in them had a text box about 2.3 times wider than tall).
        if (!LooksLikeDigitRow(comps.Count, text)) return null;

        if (comps.Count is < 4 or > 7)
            return Unclear(bounds, text, ReasonGlyphCount, 0, null);

        var windows = band.Windows(comps);
        var chars = new char[comps.Count];
        var minP = 1.0;
        var sure = true;
        for (var i = 0; i < comps.Count; i++)
        {
            var probs = _net.Predict(windows[i].Window, windows[i].Shape);
            var best = 0;
            for (var k = 1; k < probs.Length; k++) if (probs[k] > probs[best]) best = k;
            var need = best == GlyphNet.Comma ? _o.MinComma : _o.MinDigit;
            if (best == GlyphNet.Other || probs[best] < need)
            {
                sure = false;
                chars[i] = '?';
            }
            else
            {
                chars[i] = best == GlyphNet.Comma ? ',' : (char)('0' + best);
            }
            minP = Math.Min(minP, probs[best]);
        }
        var raw = new string(chars);
        if (!sure) return Unclear(bounds, text, ReasonUnsureGlyph, minP, raw);

        var commaAt = chars.Length - 4;
        for (var i = 0; i < chars.Length; i++)
        {
            if ((i == commaAt) != (chars[i] == ',')) return Unclear(bounds, text, ReasonFormat, minP, raw);
        }
        var digits = new string(chars.Where(char.IsAsciiDigit).ToArray());
        if (digits[0] == '0' || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            return Unclear(bounds, text, ReasonFormat, minP, raw);

        if (_ocr is { Available: true } && text is { } t
            && Contradicts(digits, AgreeingPingReader.ReadDigits(_ocr, f, t, bounds)))
            return Unclear(bounds, text, ReasonOcrDisagrees, minP, raw);

        return new PingReading(PingReadKind.Number, bounds, n, raw, minP, TextBounds: text);
    }

    /// <summary>
    /// Whether text recognition's digits contradict the network's. An empty, absent or non-digit read says nothing, and
    /// so does a shorter read that is a piece of the network's digits in order (OCR often drops digits); a complete or
    /// longer read that differs, or a shorter one that is not a piece, contradicts.
    /// </summary>
    public static bool Contradicts(string digits, string? ocr)
    {
        if (string.IsNullOrEmpty(ocr) || ocr == digits) return false;
        if (ocr.Length >= digits.Length) return true;
        var j = 0;
        foreach (var c in digits)
        {
            if (j < ocr.Length && ocr[j] == c) j++;
        }
        return j != ocr.Length;
    }

    private static PingReading Unclear(PixelRect bounds, PixelRect? text, string reason, double confidence, string? raw) =>
        new(PingReadKind.Unclear, bounds, Raw: raw, Confidence: confidence, Reason: reason, TextBounds: text);

    private readonly record struct Pin(int X, int Y, int W, int H);

    /// <summary>Lowest saturation of the pin's orange. The pin is washed out against a bright sky (measured median 60 on
    /// the 2026-12-04 capture of a 7,800 marker over it; 230 on a dark background), so the gate is low; hue 3-22 and
    /// the pin's size and shape keep sky and HUD art out, and every glyph beside it still has to read.</summary>
    private const int PinMinSaturation = 60;

    /// <summary>The second look at a tag's glyphs when the first finds none or too many: white only (value 215 or more, saturation
    /// at most 60). Measured 2026-12-07 on a 51,000 tag over a pale sky: digits 255 and unsaturated, plate value 170-180.</summary>
    private const double WhiteFloor = 215;
    private const int WhiteMaxSaturation = 60;

    /// <summary>Tallest blob taken for the pin, at 2160. Measured 2026-12-04: real pins are 23-34 px tall over every labelled frame;
    /// the rust and bright-metal edges of a ship interior and spark glare that read as a pin were 39-41, and drew a grey "Reading…"
    /// at a bulkhead.</summary>
    private const int MaxPinHeight = 37;

    /// <summary>The colours a map pin is drawn in. Argo's HUD is orange; Gatac's is violet (lavender pin on a violet plate: measured
    /// 2026-12-04 over 22 labelled frames, pin hue 111-130 and value 188-255, while the plate over a bright sky is hue 105-109, so the
    /// violet band starts at 111 and needs a bright pin); a red HUD draws it a dim rose (value 140-195).</summary>
    private readonly record struct PinColour(int Hue0, int Hue1, int MinSat, int MinVal, int MinWidth, int MinHeight, int MaxHeight, bool Join = false);

    private static readonly PinColour[] PinColours =
    [
        new(3, 22, PinMinSaturation, 150, 16, 20, MaxPinHeight),   // Argo orange
        new(111, 135, PinMinSaturation, 170, 26, 30, 42),          // Gatac violet: its pin is 29-34 x 33-40 px at 2160, bigger than
        new(160, 180, 55, 110, 26, 30, 42),                        // the icons of its signature chips (heat 25 x 24, power 20 x 27,
        new(0, 2, 55, 110, 26, 30, 42),                            // cross-section 35 x 22), which must not pass for it;
        new(130, 159, 100, 110, 26, 30, 42, true),                 // red HUD rose (160-179 and 0-2), dimmed HUD magenta (value 120-155)
        new(138, 160, 35, 235, 24, 28, 42, true),                  // a violet pin blown out to pale pink over a bright sky (measured 2026-12-07: hue 142-158,
                                                                   // saturation 41-90, value 243-255); white text is under saturation 35, the plate under value 235
    ];

    /// <summary>The map pin in the region, in the first colour that has one (about 16-35 x 23-40 px at 2160): the largest blob of that size
    /// that lies wholly inside the region (a blob cut by its edge is part of something bigger, such as a bulkhead edge, not a pin).</summary>
    private static Pin? FindPin(Frame f, int x0, int y0, int w, int h, double s)
    {
        var hues = new int[w * h];
        var sats = new int[w * h];
        var vals = new int[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y0 + y) * f.Width + x0 + x) * 4;
                Hsv.Of(f.Bgra[i], f.Bgra[i + 1], f.Bgra[i + 2], out hues[y * w + x], out sats[y * w + x], out vals[y * w + x]);
            }
        }
        Pin? best = null;
        var bestArea = 0;
        var mask = new bool[w * h];
        foreach (var colour in PinColours)
        {
            for (var i = 0; i < mask.Length; i++)
                mask[i] = hues[i] >= colour.Hue0 && hues[i] <= colour.Hue1 && sats[i] >= colour.MinSat && vals[i] >= colour.MinVal;
            // A dimmed pin falls apart at its neck (head and base a pixel or two apart): one step of 8-neighbour growth joins them.
            if (colour.Join) mask = Grow(mask, w, h);
            foreach (var c in Blobs.Label(mask, w, h))
            {
                if (c.W < colour.MinWidth * s || c.W > 45 * s || c.H < colour.MinHeight * s || c.H > colour.MaxHeight * s || c.Area < 120 * s * s) continue;
                if (c.X == 0 || c.Y == 0 || c.X + c.W >= w || c.Y + c.H >= h) continue; // cut off by the region: part of something bigger
                if (c.H < 0.85 * c.W) continue; // a pin is taller than wide; the signature chips' icons (heat, power, cross-section) are wider
                if (c.Area > bestArea) { bestArea = c.Area; best = new Pin(c.X, c.Y, c.W, c.H); }
            }
        }
        return best;
    }

    /// <summary>The fewest glyphs a number can start with, and how much wider than tall their row must be.</summary>
    internal const int MinRowGlyphs = 3;
    internal const double MinRowAspect = 1.6;

    internal static bool LooksLikeDigitRow(int glyphs, PixelRect? text) =>
        glyphs >= MinRowGlyphs && text is { Height: > 0 } t && t.Width >= MinRowAspect * t.Height;

    private static bool[] Grow(bool[] mask, int w, int h)
    {
        var grown = new bool[mask.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (!mask[y * w + x]) continue;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx >= 0 && ny >= 0 && nx < w && ny < h) grown[ny * w + nx] = true;
                    }
            }
        return grown;
    }

    // ---------------------------------------------------------------- shared pieces (also used by the tests)

    internal readonly record struct Blob(int X, int Y, int W, int H, int Area);

    internal static class Blobs
    {
        /// <summary>8-connected components of a mask, with their boxes and pixel counts.</summary>
        public static List<Blob> Label(bool[] mask, int w, int h)
        {
            var seen = new bool[mask.Length];
            var result = new List<Blob>();
            var stack = new Stack<int>();
            for (var start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || seen[start]) continue;
                int minX = w, minY = h, maxX = -1, maxY = -1, area = 0;
                stack.Push(start);
                seen[start] = true;
                while (stack.Count > 0)
                {
                    var i = stack.Pop();
                    int x = i % w, y = i / w;
                    area++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            var j = ny * w + nx;
                            if (mask[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                        }
                    }
                }
                result.Add(new Blob(minX, minY, maxX - minX + 1, maxY - minY + 1, area));
            }
            return result;
        }
    }

    /// <summary>OpenCV-style HSV of a BGR pixel: hue 0-179, saturation and value 0-255.</summary>
    internal static class Hsv
    {
        public static void Of(byte b, byte g, byte r, out int hue, out int sat, out int val)
        {
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            val = max;
            var delta = max - min;
            sat = max == 0 ? 0 : (int)Math.Round(255.0 * delta / max);
            if (delta == 0) { hue = 0; return; }
            double hd = max == r ? 60.0 * (g - b) / delta : max == g ? 120.0 + 60.0 * (b - r) / delta : 240.0 + 60.0 * (r - g) / delta;
            if (hd < 0) hd += 360;
            hue = (int)Math.Round(hd / 2);
            if (hue >= 180) hue = 0;
        }
    }

    /// <summary>A cut-out of the frame with its value and saturation planes, and the glyph cutting of <see cref="Components"/>.</summary>
    internal sealed class Band
    {
        public int W { get; }
        public int H { get; }
        public float[] V { get; }
        public int[] S { get; }

        private Band(int w, int h, float[] v, int[] s) { W = w; H = h; V = v; S = s; }

        public static Band Cut(Frame f, int x0, int y0, int w, int h)
        {
            var v = new float[w * h];
            var s = new int[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = ((y0 + y) * f.Width + x0 + x) * 4;
                    Hsv.Of(f.Bgra[i], f.Bgra[i + 1], f.Bgra[i + 2], out _, out var sat, out var val);
                    v[y * w + x] = val;
                    s[y * w + x] = sat;
                }
            }
            return new Band(w, h, v, s);
        }

        public static Band FromPlanes(int w, int h, float[] v, int[] s) => new(w, h, v, s);

        /// <summary>numpy-style linear percentile.</summary>
        public static double Percentile(float[] values, double q)
        {
            var sorted = (float[])values.Clone();
            Array.Sort(sorted);
            var pos = q / 100.0 * (sorted.Length - 1);
            var lo = (int)Math.Floor(pos);
            var hi = Math.Min(sorted.Length - 1, lo + 1);
            return sorted[lo] + (pos - lo) * (sorted[hi] - sorted[lo]);
        }

        /// <summary>
        /// The glyph boxes, left to right: bright (above a threshold learnt from the plate: its 60th percentile + 40, at least
        /// 150) and unsaturated (at most 120) pixels, as 8-connected components; a digit-sized box (10-30 px high,
        /// at most 24 wide at 2160), or a small one low in the band (a comma).
        /// </summary>
        public List<Blob> Components(double s, double? floor = null, int maxSaturation = 120)
        {
            var thr = floor ?? Math.Max(150.0, Percentile(V, 60) + 40);
            var mask = new bool[W * H];
            for (var i = 0; i < mask.Length; i++) mask[i] = V[i] >= thr && S[i] <= maxSaturation;
            var result = new List<Blob>();
            foreach (var c in Blobs.Label(mask, W, H))
            {
                if (c.H >= 10 * s && c.H <= 30 * s && c.W <= 24 * s && c.Area >= 6 * s * s) result.Add(c);
                else if (c.H < 10 * s && c.Area >= 4 * s * s && c.Y > H * 0.45) result.Add(c);
            }
            return Tidy(result.OrderBy(c => c.X).ThenBy(c => c.Y).ToList(), s);
        }

        /// <summary>
        /// Keeps the one tag: cuts at the first gap wider than 30 px (a second tag, a rock outline or text beside it), keeps as digits
        /// the boxes at least 0.7 of the tallest, and keeps a smaller box only between two digits and only at a comma's size
        /// (at most 8 px wide). Measured on 22 Gatac frames, where bright specks beside the tag were taken for glyphs.
        /// </summary>
        public static List<Blob> Tidy(List<Blob> comps, double s)
        {
            var cut = new List<Blob>();
            foreach (var c in comps)
            {
                if (cut.Count > 0 && c.X - (cut[^1].X + cut[^1].W) > 30 * s) break;
                cut.Add(c);
            }
            if (cut.Count == 0) return cut;
            var mh = cut.Max(c => c.H);
            var first = cut.FindIndex(c => c.H >= 0.7 * mh);
            var last = cut.FindLastIndex(c => c.H >= 0.7 * mh);
            var kept = new List<Blob>();
            for (var i = first; i <= last; i++)
                if (cut[i].H >= 0.7 * mh || cut[i].W <= 8 * s) kept.Add(cut[i]);
            return kept;
        }

        /// <summary>One network input per component: a window of 1.5 digit heights around it, contrast-normalised, resized to 24 x 24.</summary>
        public List<(float[] Window, float[] Shape)> Windows(List<Blob> comps)
        {
            var result = new List<(float[], float[])>();
            if (comps.Count == 0) return result;
            var maxH = comps.Max(c => c.H);
            var tall = comps.Where(c => c.H >= 0.7 * maxH).Select(c => (double)c.H).Order().ToList();
            var dh = tall.Count % 2 == 1 ? tall[tall.Count / 2] : (tall[tall.Count / 2 - 1] + tall[tall.Count / 2]) / 2;
            double lo = Percentile(V, 5), hi = Percentile(V, 99.5);
            if (hi - lo < 1) hi = lo + 1;
            var side = Math.Max(8, (int)Math.Round(1.5 * dh));
            foreach (var c in comps)
            {
                double cx = c.X + c.W / 2.0, cy = c.Y + c.H / 2.0;
                int x0 = (int)Math.Round(cx - side / 2.0), y0 = (int)Math.Round(cy - side / 2.0);
                var win = new float[side * side];
                Array.Fill(win, (float)lo);
                for (var y = Math.Max(0, y0); y < Math.Min(H, y0 + side); y++)
                    for (var x = Math.Max(0, x0); x < Math.Min(W, x0 + side); x++)
                        win[(y - y0) * side + (x - x0)] = V[y * W + x];
                var small = AreaResize(win, side, GlyphNet.Window);
                for (var i = 0; i < small.Length; i++) small[i] = (float)Math.Clamp((small[i] - lo) / (hi - lo), 0, 1);
                result.Add((small, [(float)(c.W / dh), (float)(c.H / dh), (float)((cy - H / 2.0) / dh)]));
            }
            return result;
        }

        /// <summary>Exact-overlap (box) resampling of a square image, the same as <c>area_resize</c> in ml/glyphnet.py.</summary>
        public static float[] AreaResize(float[] src, int srcSize, int dst)
        {
            var m = new float[dst * srcSize];
            var sc = (double)srcSize / dst;
            for (var i = 0; i < dst; i++)
            {
                double a = i * sc, b = (i + 1) * sc;
                for (var j = 0; j < srcSize; j++) m[i * srcSize + j] = (float)(Math.Max(0.0, Math.Min(b, j + 1) - Math.Max(a, j)) / sc);
            }
            var tmp = new float[dst * srcSize];   // rows: M @ src
            for (var i = 0; i < dst; i++)
                for (var x = 0; x < srcSize; x++)
                {
                    float acc = 0;
                    for (var j = 0; j < srcSize; j++) acc += m[i * srcSize + j] * src[j * srcSize + x];
                    tmp[i * srcSize + x] = acc;
                }
            var o = new float[dst * dst];         // columns: tmp @ M.T
            for (var i = 0; i < dst; i++)
                for (var k = 0; k < dst; k++)
                {
                    float acc = 0;
                    for (var j = 0; j < srcSize; j++) acc += tmp[i * srcSize + j] * m[k * srcSize + j];
                    o[i * dst + k] = acc;
                }
            return o;
        }
    }
}
