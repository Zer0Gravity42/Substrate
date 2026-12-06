using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using Mining.Core.Pipeline;
using Mining.Reader.Ping;

namespace Mining.Reader.Templates;

/// <summary>
/// Glyph templates rendered from the game's HUD font (Blender Pro Medium and Bold), so digits that no
/// screenshot has supplied yet (and ships whose digits are wider or bolder) can still be matched.
/// <para>
/// The fonts are the user's own local files, read from a folder (the app uses
/// %LOCALAPPDATA%\MiningOverlay\fonts); they are never bundled. A missing folder, missing or unreadable
/// fonts give an empty set, never an exception.
/// </para>
/// <para>
/// How (measured in the font spike, 2026-12-03): each character is rendered alone at 8x supersampling so
/// that a flat digit is H = 11, 12 or 13 reference pixels high, squeezed horizontally to 0.7, 0.8, 0.9 or
/// 1.0 of its natural width (Argo tag digits are about 0.75x Blender Pro, Hyun about 0.9-1.0x), and
/// thickened by 0, +0.5 or +1 px (thinner strokes fall under the text brightness test and vanish). The
/// characters are laid out as a tag line with a fixed gap, downsampled at four sub-pixel phases and drawn
/// as tag text (#bcffff) on a dark box into a real <see cref="Frame"/>, and the reader's own
/// <see cref="PingTagFinder"/> cuts the cells, so binarisation, cell geometry and comma placement are
/// exactly those of harvested glyphs. Samples whose line segments into the wrong glyph count are dropped,
/// and identical cells are kept once.
/// </para>
/// <para>
/// These templates are close to but not the same as the in-game faces (the Hyun 3 is flat-topped, the
/// Argo 5 and 6 are boxy): margins between 0/8/9/6, 5/6 and 3/6 are small. They are meant to be one of two
/// readers that must agree, not a reader on their own.
/// </para>
/// </summary>
public static class FontGlyphSynth
{
    public const string MediumFile = "BlenderPro-Medium.ttf";
    public const string BoldFile = "BlenderPro-Bold.ttf";

    /// <summary>The characters <see cref="Digits"/> renders.</summary>
    public const string DigitCharacters = "0123456789,";

    internal static readonly int[] Heights = [11, 12, 13];
    internal static readonly double[] Widths = [0.7, 0.8, 0.9, 1.0];
    internal static readonly double[] Strokes = [0.0, 0.5, 1.0];

    /// <summary>Font x height x width x stroke combinations rendered per call.</summary>
    public static int VariantCount => 2 * Heights.Length * Widths.Length * Strokes.Length;

    private const int S = 8;                       // supersampling factor
    private const int Gap = 2;                     // reference pixels between laid-out glyphs (plus the stroke growth)
    private static readonly string[] DigitLines = ["1,234,567,890", "98,765,432,10"];
    private static readonly (int X, int Y)[] Phases = [(0, 0), (S / 2, 0), (0, S / 2), (S / 2, S / 2)];
    private static readonly byte[] Box = [55, 45, 40];       // B, G, R: the dark tag box
    private static readonly byte[] Ink = [255, 255, 188];    // B, G, R: tag text #bcffff

    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<GlyphTemplate>>> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Digits 0-9 and the comma, cut as ping-tag cells. Built once per folder and cached (the first call
    /// costs the render time; later calls copy the cached list). Empty when the fonts are not there.
    /// </summary>
    public static TemplateSet Digits(string fontFolder) => Cached(fontFolder, DigitCharacters);

    /// <summary>
    /// <see cref="Digits"/> for the app's reader set-up, which must tell "not there" from "there but unreadable" (final
    /// review M2): missing fonts still give an empty set, but font files that are there and give no templates throw an
    /// <see cref="InvalidDataException"/> naming the file and the reason (a corrupt or truncated file, no access).
    /// </summary>
    public static TemplateSet LoadDigits(string fontFolder)
    {
        var set = Digits(fontFolder);
        if (set.Templates.Count > 0 || string.IsNullOrWhiteSpace(fontFolder) || !FontsPresent(fontFolder)) return set;
        throw new InvalidDataException(ReadProblem(fontFolder) ?? "the font files gave no digit templates");
    }

    /// <summary>Why a font file in <paramref name="fontFolder"/> cannot be used, or null when both load.</summary>
    private static string? ReadProblem(string fontFolder)
    {
        foreach (var name in new[] { MediumFile, BoldFile })
        {
            var path = Path.Combine(fontFolder, name);
            try
            {
                using (File.OpenRead(path)) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"{name} could not be opened: {ex.Message}";
            }
            try
            {
                using var fonts = new PrivateFontCollection();
                fonts.AddFontFile(path);
                if (fonts.Families.Length == 0) return $"{name} is not a readable font file (no font found in it)";
            }
            catch (Exception ex)
            {
                // GDI+ reports a file that is not a font as FileNotFoundException ("File not found", though the file is
                // there: it was opened above), ArgumentException or ExternalException.
                return ex is FileNotFoundException
                    ? $"{name} is not a readable font file (GDI+ could not load it as a font)"
                    : $"{name} is not a readable font file ({ex.GetType().Name}: {ex.Message})";
            }
        }
        return null;
    }

    /// <summary>
    /// Arbitrary characters (letters, '%', '.') cut with the ping-tag cell geometry: cap-height rows from a
    /// reference 'H' on the same line, 1.5 cap heights deep, one column beside the ink, at least 0.8 cap
    /// heights wide. Cached per folder and character list. Empty when the fonts are not there.
    /// </summary>
    public static TemplateSet Letters(string fontFolder, string characters) =>
        string.IsNullOrEmpty(characters) ? new TemplateSet() : Cached(fontFolder, "L:" + characters);

    /// <summary>
    /// Panel characters (digits, letters, '.', '%', ':', parentheses) cut with the scan panel's own geometry: each
    /// character is laid out between two reference 'H's as panel ink (white on a dark box, see
    /// <see cref="Panel.PanelLocator.Ink"/>), and <see cref="Panel.PanelLocator"/>'s line builder bands, thresholds and
    /// groups the ink and cuts the cell (the cap band padded 0.3 H above and below), exactly as for a real panel line.
    /// Cap heights <see cref="PanelHeights"/> (the Gatac Hyun draws its panel text 9-10 px high, the Argo 12-13 px);
    /// the same widths and strokes as the tag digits. Pruned with the panel matcher's normalisation
    /// (<see cref="Panel.PanelMatcher"/>, <see cref="PanelNearCopy"/>), then confusables dropped as for the digits; no
    /// character is ever pruned away. Cached per folder and character list; empty when the fonts are not there.
    /// <para>
    /// Measured: the game draws the Hyun's 9-10 px panel text with its own hinting, so a synthetic glyph scores about
    /// 0.6-0.75 against a real one, mostly under the reading floor (0.85): these templates rarely read a Hyun glyph on
    /// their own. One synthetic set for every ship, unioned with the harvested sets only while OCR reads (with OCR
    /// unavailable the panel reader is v1 over the harvested set alone, see <see cref="Panel.TemplatePanelReader"/>).
    /// </para>
    /// <para>
    /// Off by default: the app builds no synthetic panel set, and ReaderEval only with <c>--panel-synth on</c>, until it
    /// changes a decision on labelled data. Task 5b measured no row gained (0 correct / 29 refused / 0 wrong with and
    /// without it) for +28 ms median (+76 ms worst) per panel read and about 3 s at start-up (build and matcher setup).
    /// </para>
    /// </summary>
    public static TemplateSet Panel(string fontFolder, string characters) =>
        string.IsNullOrEmpty(characters) ? new TemplateSet() : Cached(fontFolder, "P:" + characters);

    /// <summary>Panel cap heights rendered, in reference pixels.</summary>
    internal static readonly int[] PanelHeights = [9, 12];

    private enum Kind { Digits, Letters, Panel }

    private static TemplateSet Cached(string fontFolder, string what)
    {
        var set = new TemplateSet();
        if (string.IsNullOrWhiteSpace(fontFolder)) return set;
        string key;
        try
        {
            key = Path.GetFullPath(fontFolder) + "|" + what;
        }
        catch (Exception)
        {
            return set;
        }
        if (!FontsPresent(fontFolder)) return set;

        var lazy = Cache.GetOrAdd(key, _ => new Lazy<IReadOnlyList<GlyphTemplate>>(
            () => (what.StartsWith("L:", StringComparison.Ordinal) ? Build(fontFolder, what[2..], letters: true)
                : what.StartsWith("P:", StringComparison.Ordinal) ? BuildPanel(fontFolder, what[2..])
                : Build(fontFolder, what)).Templates));
        var list = lazy.Value;
        // An empty result (fonts unreadable) is not kept, so fixing the folder later takes effect.
        if (list.Count == 0) Cache.TryRemove(key, out _);
        foreach (var t in list) set.Add(t);
        return set;
    }

    private static bool FontsPresent(string folder) =>
        File.Exists(Path.Combine(folder, MediumFile)) && File.Exists(Path.Combine(folder, BoldFile));

    /// <summary>
    /// Templates whose zero-shift correlation with one already kept (same name) is at least this are dropped.
    /// Measured on the 41 labelled tag glyphs (Release): 2787 templates at 85 ms per glyph keep the true character
    /// top-1 on all 41; 0.97 leaves 855 at 27 ms per glyph, still 41/41 with the same accepted and wrong counts;
    /// 0.96 and below start to lose top-1 glyphs.
    /// </summary>
    internal const double NearCopy = 0.97;

    /// <summary>Uncached build (tests and timing). Digit characters are cut by the tag finder from a tag line.</summary>
    internal static TemplateSet Build(string fontFolder, string characters, bool letters = false, double nearCopy = NearCopy) =>
        Build(fontFolder, characters, letters ? Kind.Letters : Kind.Digits, nearCopy);

    /// <summary>
    /// <see cref="NearCopy"/> for panel templates (correlation of the panel matcher's normalisation). Measured on the
    /// labelled panel glyphs that pair one to one (130 Hyun, 327 Argo; Release, 2 fonts x heights 9 and 12):
    /// 0.97 at four heights keeps 9824 templates (54 s cold build) with the true character at the reading floor on
    /// 57 Hyun / 136 Argo glyphs; 0.9 at heights 9 and 12 keeps 1744 (2 s) with 42 / 55; 0.85 keeps about 1000 with 18 / 23.
    /// Template count drives the panel read time, which must stay well inside the tick next to the pings.
    /// </summary>
    internal const double PanelNearCopy = 0.9;

    /// <summary>Uncached panel build (tests and timing): see <see cref="Panel"/>.</summary>
    internal static TemplateSet BuildPanel(string fontFolder, string characters, double nearCopy = PanelNearCopy) =>
        Build(fontFolder, characters, Kind.Panel, nearCopy);

    private static TemplateSet Build(string fontFolder, string characters, Kind kind, double nearCopy)
    {
        var set = new TemplateSet();
        var all = new List<GlyphTemplate>();
        try
        {
            if (string.IsNullOrWhiteSpace(fontFolder) || !FontsPresent(fontFolder)) return set;
            using var medium = new PrivateFontCollection();
            using var bold = new PrivateFontCollection();
            medium.AddFontFile(Path.Combine(fontFolder, MediumFile));
            bold.AddFontFile(Path.Combine(fontFolder, BoldFile));
            if (medium.Families.Length == 0 || bold.Families.Length == 0) return set;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var renderChars = kind == Kind.Digits ? characters : "H" + characters;
            foreach (var family in new[] { medium.Families[0], bold.Families[0] })
            {
                var style = new[] { FontStyle.Regular, FontStyle.Bold }.FirstOrDefault(family.IsStyleAvailable, FontStyle.Regular);
                var flatHeight = FlatDigitRatio(family, style);
                if (flatHeight <= 0) continue;
                foreach (var h in kind == Kind.Panel ? PanelHeights : Heights)
                {
                    // Rendering is the GDI+ part: once per character and height, then reused for every width and stroke.
                    var em = (float)(h * S / flatHeight);
                    var hi = new Dictionary<char, HiGlyph>();
                    foreach (var ch in renderChars.Distinct())
                        if (Render(family, style, em, ch) is { } g) hi[ch] = g;

                    var variants = Widths.SelectMany(sx => Strokes.Select(d => (Sx: sx, D: d))).ToList();
                    var results = new List<GlyphTemplate>[variants.Count];
                    Parallel.For(0, variants.Count, i =>
                    {
                        var (sx, d) = variants[i];
                        results[i] = kind switch
                        {
                            Kind.Letters => CutLetters(hi, characters, sx, d),
                            Kind.Panel => CutPanel(hi, characters, sx, d),
                            _ => CutDigitLines(hi, sx, d),
                        };
                    });
                    foreach (var r in results)
                        foreach (var t in r)
                            if (seen.Add(t.Name + "\n" + Mask(t.Pixels)))
                                all.Add(t);
                }
            }
            Func<GlyphTemplate, float[]> vector = kind == Kind.Panel ? t => Mining.Reader.Panel.PanelMatcher.Normalize(t.Pixels) : t => t.Normalized;
            foreach (var t in nearCopy > 1 ? all : DropConfusable(Reduce(all, nearCopy, vector), vector))
                set.Add(t);
        }
        catch (Exception)
        {
            // Unreadable or invalid font files (GDI+ reports a bad font as ArgumentException, ExternalException or
            // FileNotFoundException): no synthetic templates rather than a crash.
            return new TemplateSet();
        }
        return set;
    }

    /// <summary>
    /// Keeps, per name, only templates that are not near-copies of one already kept (zero-shift Pearson
    /// correlation of the normalised masks below <paramref name="tau"/>). Matching cost grows with the template
    /// count, and most variants differ by a sub-pixel phase that the matcher's own shift search absorbs.
    /// </summary>
    internal static List<GlyphTemplate> Reduce(IReadOnlyList<GlyphTemplate> templates, double tau, Func<GlyphTemplate, float[]>? vector = null)
    {
        vector ??= t => t.Normalized;
        var kept = new List<GlyphTemplate>();
        foreach (var group in templates.GroupBy(t => t.Name, StringComparer.Ordinal))
        {
            var reps = new List<float[]>();
            foreach (var t in group)
            {
                var z = Standardise(vector(t));
                if (z is null) continue;
                var near = false;
                foreach (var r in reps)
                    if (Dot(z, r) >= tau) { near = true; break; }
                if (near) continue;
                reps.Add(z);
                kept.Add(t);
            }
        }
        return kept;
    }

    /// <summary>
    /// Drops every template that is at least as close to a template of another character as to any other template
    /// of its own (zero-shift correlation): such a rendering (an 8 whose waist closed up, say) would pull a real
    /// glyph of the other character towards a wrong read, and the remaining samples of its own character cover it.
    /// Repeated until stable, because a removal changes the neighbours of the rest.
    /// <para>
    /// Never removes a character: when every remaining template of a name is flagged in a pass, the one with the
    /// best own-minus-other margin is kept, and from then on it has no own neighbour and is always kept.
    /// Flat templates (no correlation defined) are passed through untouched.
    /// </para>
    /// </summary>
    internal static List<GlyphTemplate> DropConfusable(IReadOnlyList<GlyphTemplate> templates, Func<GlyphTemplate, float[]>? vector = null)
    {
        vector ??= t => t.Normalized;
        var flat = templates.Where(t => Standardise(vector(t)) is null).ToList();
        var items = templates.Select(t => (T: t, Z: Standardise(vector(t)))).Where(x => x.Z is not null).ToList();
        while (true)
        {
            var drop = new bool[items.Count];
            var margin = new float[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                float own = float.NegativeInfinity, other = float.NegativeInfinity;
                for (var j = 0; j < items.Count; j++)
                {
                    if (i == j) continue;
                    var s = Dot(items[i].Z!, items[j].Z!);
                    if (items[j].T.Name == items[i].T.Name) own = Math.Max(own, s);
                    else other = Math.Max(other, s);
                }
                // A character's only template has no own neighbour: keep it (nothing else would cover the character).
                drop[i] = !float.IsNegativeInfinity(own) && other >= own;
                margin[i] = own - other;
            }
            // Re-check class population before applying: a name must keep at least one template.
            foreach (var name in items.Select(x => x.T.Name).Distinct(StringComparer.Ordinal).ToList())
            {
                var members = Enumerable.Range(0, items.Count).Where(i => items[i].T.Name == name).ToList();
                if (members.All(i => drop[i]))
                    drop[members.MaxBy(i => margin[i])] = false;
            }
            if (!drop.Contains(true)) return [.. items.Select(x => x.T), .. flat];
            items = items.Where((_, i) => !drop[i]).ToList();
        }
    }

    /// <summary>(x - mean) / norm, so the dot product of two is their Pearson correlation; null when flat.</summary>
    private static float[]? Standardise(float[] v)
    {
        double mean = 0;
        foreach (var x in v) mean += x;
        mean /= v.Length;
        double ss = 0;
        foreach (var x in v) ss += (x - mean) * (x - mean);
        if (ss <= 1e-12) return null;
        var inv = 1 / Math.Sqrt(ss);
        var z = new float[v.Length];
        for (var i = 0; i < v.Length; i++) z[i] = (float)((v[i] - mean) * inv);
        return z;
    }

    private static float Dot(float[] a, float[] b)
    {
        var n = System.Numerics.Vector<float>.Count;
        var acc = System.Numerics.Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - n; i += n)
            acc += new System.Numerics.Vector<float>(a, i) * new System.Numerics.Vector<float>(b, i);
        var s = System.Numerics.Vector.Sum(acc);
        for (; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    /// <summary>A character rendered at 8x: ink mask cropped to its columns, full render height, shared baseline.</summary>
    private sealed record HiGlyph(bool[] Mask, int Width, int Height);

    private static string Mask(bool[,] m)
    {
        var sb = new StringBuilder(m.Length + m.GetLength(0));
        for (var r = 0; r < m.GetLength(0); r++)
        {
            for (var c = 0; c < m.GetLength(1); c++) sb.Append(m[r, c] ? '#' : '.');
            sb.Append('/');
        }
        return sb.ToString();
    }

    /// <summary>Height of the flat digit '1' as a share of the em size.</summary>
    private static double FlatDigitRatio(FontFamily family, FontStyle style)
    {
        const float em = 400;
        var mask = RenderRaw(family, style, em, "1", out var w, out var h);
        int top = h, bottom = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (mask[y * w + x]) { top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        return bottom < 0 ? 0 : (bottom - top + 1) / (double)em;
    }

    private static HiGlyph? Render(FontFamily family, FontStyle style, float em, char ch)
    {
        var mask = RenderRaw(family, style, em, ch.ToString(), out var w, out var h);
        int l = w, r = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (mask[y * w + x]) { l = Math.Min(l, x); r = Math.Max(r, x); }
        if (r < 0) return null;
        var cw = r - l + 1;
        var crop = new bool[cw * h];
        for (var y = 0; y < h; y++)
            Array.Copy(mask, y * w + l, crop, y * cw, cw);
        return new HiGlyph(crop, cw, h);
    }

    private static bool[] RenderRaw(FontFamily family, FontStyle style, float em, string text, out int w, out int h)
    {
        using var font = new Font(family, em, style, GraphicsUnit.Pixel);
        w = (int)(em * text.Length * 1.2) + 100;
        h = (int)(em * 1.6) + 100;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawString(text, font, Brushes.White, 50, 50, StringFormat.GenericTypographic);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * h];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        var mask = new bool[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                mask[y * w + x] = bytes[y * data.Stride + x * 4 + 2] >= 128;
        return mask;
    }

    /// <summary>Squeezes a glyph horizontally by <paramref name="sx"/> and grows its stroke by <paramref name="delta"/> reference px (half per side).</summary>
    private static HiGlyph? Shape(HiGlyph g, double sx, double delta)
    {
        var nw = Math.Max(1, (int)Math.Round(g.Width * sx));
        var pad = 2 * S;
        var w = nw + 2 * pad;
        var h = g.Height;
        var o = new bool[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < nw; x++)
                o[y * w + pad + x] = g.Mask[y * g.Width + Math.Min(g.Width - 1, (int)((x + 0.5) / sx))];
        var radius = delta / 2 * S;
        if (radius > 0) o = Dilate(o, w, h, radius);

        int l = w, r = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (o[y * w + x]) { l = Math.Min(l, x); r = Math.Max(r, x); }
        if (r < 0) return null;
        var tw = r - l + 1;
        var t = new bool[tw * h];
        for (var y = 0; y < h; y++)
            Array.Copy(o, y * w + l, t, y * tw, tw);
        return new HiGlyph(t, tw, h);
    }

    /// <summary>Disk dilation: stamps a disk of <paramref name="r"/> hi-res pixels at every ink pixel.</summary>
    private static bool[] Dilate(bool[] m, int w, int h, double r)
    {
        var rad = (int)Math.Ceiling(r);
        var span = new List<(int Dx, int Dy)>();
        for (var dy = -rad; dy <= rad; dy++)
            for (var dx = -rad; dx <= rad; dx++)
                if (dx * dx + dy * dy <= r * r) span.Add((dx, dy));
        var o = new bool[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (!m[y * w + x]) continue;
                foreach (var (dx, dy) in span)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < w && ny < h) o[ny * w + nx] = true;
                }
            }
        return o;
    }

    /// <summary>Lays out the two digit lines and lets the tag finder cut them at each sub-pixel phase.</summary>
    private static List<GlyphTemplate> CutDigitLines(Dictionary<char, HiGlyph> hi, double sx, double delta)
    {
        var result = new List<GlyphTemplate>();
        var shaped = new Dictionary<char, HiGlyph>();
        foreach (var (ch, g) in hi)
        {
            if (Shape(g, sx, delta) is not { } s) return result; // a character vanished: the variant is unusable
            shaped[ch] = s;
        }
        foreach (var text in DigitLines)
        {
            if (text.Any(c => !shaped.ContainsKey(c))) continue;
            var (line, lw, lh) = Layout(text, shaped, delta);
            foreach (var (px, py) in Phases)
            {
                var frame = Compose(line, lw, lh, px, py);
                var found = PingTagFinder.FindLines(PingTagFinder.Analyse(frame)).OrderByDescending(l => l.Glyphs.Count).FirstOrDefault();
                if (found is null || found.Glyphs.Count != text.Length) continue; // mis-segmented sample: dropped
                for (var i = 0; i < text.Length; i++)
                    result.Add(new GlyphTemplate(text[i].ToString(), found.Glyphs[i].Cell));
            }
        }
        return result;
    }

    /// <summary>
    /// Each character on its own line after a reference 'H' (the 'H' gives the cap top and baseline, as a
    /// line's digits do for a tag); the character's cell is cut with the tag finder's cell rules.
    /// </summary>
    private static List<GlyphTemplate> CutLetters(Dictionary<char, HiGlyph> hi, string characters, double sx, double delta)
    {
        var result = new List<GlyphTemplate>();
        if (!hi.TryGetValue('H', out var hRaw) || Shape(hRaw, sx, delta) is not { } reference) return result;
        foreach (var ch in characters.Distinct())
        {
            if (!hi.TryGetValue(ch, out var raw) || Shape(raw, sx, delta) is not { } g) continue;
            var shaped = new Dictionary<char, HiGlyph> { ['\u0001'] = reference, [ch] = g };
            var (line, lw, lh) = Layout("\u0001" + ch, shaped, delta);
            foreach (var (px, py) in Phases)
            {
                var frame = Compose(line, lw, lh, px, py);
                if (LetterCell(frame) is { } cell) result.Add(new GlyphTemplate(ch.ToString(), cell));
            }
        }
        return result;
    }

    /// <summary>
    /// Each character on its own panel line between two reference 'H's (they set the line's cap band, as a real line's
    /// full-height glyphs do); the panel line builder cuts the character's ink and cell.
    /// </summary>
    private static List<GlyphTemplate> CutPanel(Dictionary<char, HiGlyph> hi, string characters, double sx, double delta)
    {
        var result = new List<GlyphTemplate>();
        if (!hi.TryGetValue('H', out var hRaw) || Shape(hRaw, sx, delta) is not { } reference) return result;
        foreach (var ch in characters.Distinct())
        {
            if (!hi.TryGetValue(ch, out var raw) || Shape(raw, sx, delta) is not { } g) continue;
            var shaped = new Dictionary<char, HiGlyph> { ['\u0001'] = reference, [ch] = g };
            var (line, lw, lh) = Layout("\u0001" + ch + "\u0001", shaped, delta);
            foreach (var (px, py) in Phases)
                if (Mining.Reader.Panel.PanelLocator.MiddleCell(Compose(line, lw, lh, px, py, PanelBox, PanelInk)) is { } cell)
                    result.Add(new GlyphTemplate(ch.ToString(), cell));
        }
        return result;
    }

    private static readonly byte[] PanelBox = [70, 25, 20];     // B, G, R: a dark indigo panel (ink min(R,G) = 20)
    private static readonly byte[] PanelInk = [255, 240, 240];  // B, G, R: near-white panel text (ink 240)

    private static (bool[] Line, int Width, int Height) Layout(string text, Dictionary<char, HiGlyph> glyphs, double delta)
    {
        var gap = Gap * S + (int)Math.Round(Math.Max(0, delta) * S);
        var w = 40 * S + text.Sum(c => glyphs[c].Width + gap);
        var h = glyphs[text[0]].Height;
        var line = new bool[w * h];
        var cx = 20 * S;
        foreach (var c in text)
        {
            var g = glyphs[c];
            for (var y = 0; y < g.Height; y++)
                for (var x = 0; x < g.Width; x++)
                    if (g.Mask[y * g.Width + x]) line[y * w + cx + x] = true;
            cx += g.Width + gap;
        }
        return (line, w, h);
    }

    /// <summary>Box-downsamples the 8x line at a sub-pixel phase into tag-coloured text on a dark box.</summary>
    private static Frame Compose(bool[] hi, int hw, int hh, int px, int py) => Compose(hi, hw, hh, px, py, Box, Ink);

    private static Frame Compose(bool[] hi, int hw, int hh, int px, int py, byte[] box, byte[] inkColour)
    {
        var w = hw / S + 2;
        var h = hh / S + 2;
        var bgra = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var ink = 0;
                for (var j = 0; j < S; j++)
                {
                    var sy = y * S + j - py;
                    if (sy < 0 || sy >= hh) continue;
                    for (var i = 0; i < S; i++)
                    {
                        var sxx = x * S + i - px;
                        if (sxx >= 0 && sxx < hw && hi[sy * hw + sxx]) ink++;
                    }
                }
                var c = ink / (double)(S * S);
                var o = (y * w + x) * 4;
                for (var ch = 0; ch < 3; ch++) bgra[o + ch] = (byte)Math.Round(box[ch] + c * (inkColour[ch] - box[ch]));
                bgra[o + 3] = 255;
            }
        return new Frame(w, h, bgra);
    }

    /// <summary>
    /// The cell of the glyph after the reference 'H', with <see cref="PingTagFinder"/>'s geometry: rows from the
    /// 'H' top, 1.5 H deep and ending at the baseline + 1 (a comma may go deeper), one column beside the ink,
    /// at least 0.8 H wide and centred, thresholded halfway between the median text and box brightness.
    /// </summary>
    private static bool[,]? LetterCell(Frame f)
    {
        var comps = PingTagFinder.Analyse(f).Components.OrderBy(c => c.Left).ToList();
        if (comps.Count < 2) return null;
        var reference = comps[0];
        var h = reference.Height;
        if (h < PingTagFinder.MinDigitHeight || h > PingTagFinder.MaxDigitHeight) return null;
        var top = reference.Top;
        var bottom = reference.Bottom;
        var glyph = comps.Skip(1).Where(c => c.Left > reference.Right).ToList();
        if (glyph.Count == 0) return null;

        var gl = glyph.Min(c => c.Left);
        var gr = glyph.Max(c => c.Right);
        var gb = glyph.Max(c => c.Bottom);
        var cellRows = (int)Math.Round(1.5 * h);
        var lastRow = gb > bottom + 1 ? top + cellRows - 1 : Math.Min(bottom + 1, top + cellRows - 1);

        var inkPixels = new HashSet<int>(glyph.SelectMany(c => c.Pixels));
        var fore = inkPixels.Select(p => Luma(f, p % f.Width, p / f.Width)).Order().ToList();
        var back = new List<int>();
        for (var y = Math.Max(0, top); y < Math.Min(f.Height, top + cellRows); y++)
            for (var x = Math.Max(0, gl - 1); x < Math.Min(f.Width, gr + 2); x++)
                if (!inkPixels.Contains(y * f.Width + x)) back.Add(Luma(f, x, y));
        back.Sort();
        if (fore.Count == 0 || back.Count == 0) return null;
        var threshold = (fore[fore.Count / 2] + back[back.Count / 2] + 1) / 2;

        var cl = Math.Max(0, gl - 1);
        var cr = Math.Min(f.Width - 1, gr + 1);
        var cellCols = Math.Max(cr - cl + 1, (int)Math.Round(0.8 * h));
        var pad = (cellCols - (cr - cl + 1)) / 2;
        var cell = new bool[cellRows, cellCols];
        for (var y = Math.Max(0, top); y <= Math.Min(f.Height - 1, lastRow); y++)
            for (var x = cl; x <= cr; x++)
                cell[y - top, x - cl + pad] = Luma(f, x, y) >= threshold;
        return cell;
    }

    private static int Luma(Frame f, int x, int y)
    {
        var o = (y * f.Width + x) * 4;
        return (f.Bgra[o] + f.Bgra[o + 1] + f.Bgra[o + 2]) / 3;
    }
}
