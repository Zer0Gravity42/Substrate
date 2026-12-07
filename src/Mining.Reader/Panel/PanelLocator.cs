using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel;

/// <summary>
/// One piece of panel text: usually a character, but kerned letters can touch (one piece holding
/// two) and a bold % can come apart (two pieces); the reader groups and splits pieces by template.
/// Bounds is its ink rectangle, Pixels its ink (frame coordinates), Cell its mask cut as
/// <see cref="PanelLocator.CellOf"/> does, SpaceBefore whether a word gap precedes it.
/// </summary>
public sealed record PanelGlyph(PixelRect Bounds, bool[,] Cell, bool SpaceBefore, IReadOnlyList<(int X, int Y)> Pixels);

/// <summary>A line of panel text, pieces left to right. Top and Height are the cap band; Bounds spans the
/// pieces across and the cell rows (the cap band padded above and below) down.</summary>
public sealed record PanelLine(PixelRect Bounds, int Top, int Height, IReadOnlyList<PanelGlyph> Glyphs)
{
    public int Bottom => Top + Height - 1;
}

/// <summary>
/// A scan panel found by its content: a "SCAN RESULTS"-shaped header line (two words, the first about
/// a third of the line, 4-10 cap heights wide) with a long thin rule just under it. <see cref="Lines"/> are the text lines of the
/// panel below the rule, top to bottom. <see cref="GlyphHeight"/> is the header's cap height; every
/// other distance is relative to it, so nothing depends on where the panel sits or how wide the
/// frame is. The reader confirms the header's letters with templates.
/// </summary>
public sealed record PanelLayout(PixelRect Bounds, int GlyphHeight, PanelLine Header, PixelRect Rule, IReadOnlyList<PanelLine> Lines);

/// <summary>
/// Finds the close-up scan panel in a frame already normalised to the 2160 px reference height.
/// The pixel constants are the header cap heights measured on native 4K panels (Argo MOLE and Gatac
/// Hyun about 10-13 px); everything else is a multiple of the header's own cap height.
/// </summary>
public static class PanelLocator
{
    /// <summary>Header cap height range at the reference height (ladder factor 1.0).</summary>
    public const int MinHeaderHeight = 7;
    public const int MaxHeaderHeight = 17;

    /// <summary>"SCAN RESULTS": the first word is 25-45 % of the header's width (measured 0.33-0.36).</summary>
    private const double HeaderFirstWordMin = 0.25;
    private const double HeaderFirstWordMax = 0.45;

    /// <summary>Ink level at which pixels join connected components (see <see cref="Ink"/>).</summary>
    public const int ComponentInk = 0x80;

    /// <summary>
    /// A background whose median ink is this high (sunlit sand, haze, pale sky) is itself above <see cref="ComponentInk"/>,
    /// so the level joining pixels into components is lifted to that median plus <see cref="BrightMargin"/>, up to
    /// <see cref="BrightCeiling"/>: the HUD text keeps its core at or near 255 while the ground stays near its median.
    /// A dark backdrop keeps <see cref="ComponentInk"/>.
    /// </summary>
    public const int BrightMedian = 110, BrightMargin = 70, BrightCeiling = 235;

    /// <summary>The level at which ink joins components for a frame whose ink is <paramref name="ink"/>.</summary>
    internal static int ComponentLevel(byte[] ink)
    {
        var histogram = new int[256];
        foreach (var v in ink) histogram[v]++;
        var half = ink.Length / 2;
        var seen = 0;
        var median = 0;
        for (; median < 255; median++)
        {
            seen += histogram[median];
            if (seen > half) break;
        }
        return median < BrightMedian ? ComponentInk : Math.Clamp(median + BrightMargin, ComponentInk, BrightCeiling);
    }

    // Relative to the header cap height H.
    private const double HeaderMaxGap = 1.0;       // between header components, the word gap included
    private const double HeaderMinSpan = 4.0;      // "SCAN RESULTS" measured 6.7 H (thin Argo glyphs) to 9.1 H (bold)
    private const double HeaderMaxSpan = 10.0;
    private const double SeedMaxAspect = 5.0;      // a seed may be several letters merged by their glow
    private const double EdgeTolerance = 0.3;      // caps share their top and bottom rows
    private const double RuleSearchFrom = 0.2;     // the rule lies 0.2-2.5 H under the header
    private const double RuleSearchTo = 2.5;
    private const double RuleMinLength = 1.4;      // the rule is at least 1.4 header widths long (measured ~2)
    private const int RuleContrast = 120;          // |dB|+|dG|+|dR| against 3 rows above and below
    private const int RuleRowOffset = 3;           // the rule is at most 2 px thick
    private const int RuleMaxBreak = 2;            // px of a run that may be missing
    private const double PanelLeft = 1.5;          // panel box: 1.5 H left of the rule ...
    private const double PanelRight = 2.5;         // ... to 2.5 H right of it ...
    private const double PanelDepth = 40;          // ... and 40 H under the header (measured 23-30 H to the last row)
    private const double SeedMin = 0.75;           // a full-height glyph (line seed) is 0.75-1.3 H high
    private const double SeedMax = 1.3;
    private const double MemberMaxHeight = 1.8;    // taller ink in a line band is HUD art, not a glyph
    private const double BandPad = 0.3;            // cell rows and band members: 0.3 H above and below the cap band
    private const double CellMinWidth = 0.8;       // narrow glyphs are centred in a cell this wide
    private const double MaxPieceWidth = 1.6;      // a piece wider than this many median pieces is two letters touching (an M is up to 1.5)
    private static readonly double[] SplitLevels = [0.8, 0.9]; // the higher levels such a piece is looked at again
    private const double MaxFragment = 0.6;        // a part this short (in H) joins whatever it overlaps (a % ring)
    private const double GlyphLevel = 0.65;        // glyph ink: 65 % of the way from the background to the text (glow between letters stays below)
    private const double DimGlyphMaxWidth = 1.6;   // a component this wide (in H) or narrower can be a dim glyph with its own level (a % is about 1 H)
    private const int DimGlyphMargin = 12;         // ... when its own level is this far (ink units) under the line's
    private const double WordGap = 0.3;            // a gap wider than this is a space (measured letters <= 0.2 H, spaces >= 0.33 H)
    private const int MinComponentPixels = 2;      // smaller specks are noise
    private const int MinGlyphPartPixels = 2;      // a lone pixel at the mid level is noise (a dot is 2x2 or more)
    private const int MaxComponentSide = 120;      // larger ink areas (lights, badge fills, the sun) hold no glyph

    /// <summary>
    /// Panel ink: the lesser of red and green. Every HUD text colour keeps both high in its core (orange
    /// ff a0 70, white, green-white 9a ff d1 on the Argo; white and lavender a2 a1 ff on the Hyun) while
    /// the blue of space keeps red low (bright sky measured 13 95 d6) and the red or orange glow round
    /// the letters keeps green low (measured f0 41 24 between two touching letters), so letters
    /// separate. The badge fills (red, green) are not ink either.
    /// </summary>
    public static int Ink(byte r, byte g, byte b) => Math.Min(r, g);

    internal sealed record Component(int Id, int Left, int Top, int Right, int Bottom, int[] Pixels)
    {
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
    }

    /// <summary>The ink of a frame split into connected components. Reused across ladder factors.</summary>
    public sealed class Analysis
    {
        internal Analysis(Frame frame, byte[] ink, int[] labels, List<Component> components)
        {
            Frame = frame;
            InkMap = ink;
            Labels = labels;
            Components = components;
        }

        public Frame Frame { get; }
        internal byte[] InkMap { get; }

        /// <summary>Component id + 1 per pixel (0 = no kept component).</summary>
        internal int[] Labels { get; }
        internal List<Component> Components { get; }

        public int ComponentCount => Components.Count;

        /// <summary>Debug: the rectangles of components wholly inside a region.</summary>
        public IEnumerable<PixelRect> ComponentsIn(int x, int y, int w, int h) => Components
            .Where(c => c.Left >= x && c.Right < x + w && c.Top >= y && c.Bottom < y + h)
            .OrderBy(c => c.Top).ThenBy(c => c.Left)
            .Select(c => new PixelRect(c.Left, c.Top, c.Width, c.Height));
    }

    public static Analysis Analyse(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var w = f.Width;
        var h = f.Height;
        var px = f.Bgra;
        var ink = new byte[w * h];
        var mask = new bool[w * h];
        for (var i = 0; i < w * h; i++)
            ink[i] = (byte)Math.Min(255, Ink(px[i * 4 + 2], px[i * 4 + 1], px[i * 4]));
        var level = ComponentLevel(ink);
        for (var i = 0; i < w * h; i++) mask[i] = ink[i] >= level;

        var labels = new int[w * h];
        var components = new List<Component>();
        var stack = new Stack<int>();
        var pixels = new List<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start]) continue;
            mask[start] = false;
            stack.Push(start);
            pixels.Clear();
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                pixels.Add(p);
                var x = p % w;
                var y = p / w;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                for (var dy = -1; dy <= 1; dy++)
                {
                    var ny = y + dy;
                    if (ny < 0 || ny >= h) continue;
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = x + dx;
                        if (nx < 0 || nx >= w) continue;
                        var n = ny * w + nx;
                        if (!mask[n]) continue;
                        mask[n] = false;
                        stack.Push(n);
                    }
                }
            }
            if (pixels.Count < MinComponentPixels || right - left >= MaxComponentSide || bottom - top >= MaxComponentSide) continue;
            var c = new Component(components.Count, left, top, right, bottom, pixels.ToArray());
            components.Add(c);
            foreach (var p in c.Pixels) labels[p] = c.Id + 1;
        }
        return new Analysis(f, ink, labels, components);
    }

    /// <summary>
    /// Every panel whose header and rule are found. <paramref name="factor"/> is the HUD-scale
    /// ladder step: the header height range is divided by it.
    /// </summary>
    public static IReadOnlyList<PanelLayout> Find(Analysis a, double factor = 1.0) =>
        Find(a, MinHeaderHeight / factor, MaxHeaderHeight / factor);

    /// <summary>Every panel whose header (cap height from <paramref name="minHeaderHeight"/> to <paramref name="maxHeaderHeight"/> px) and rule are found.</summary>
    public static IReadOnlyList<PanelLayout> Find(Analysis a, double minHeaderHeight, double maxHeaderHeight)
    {
        ArgumentNullException.ThrowIfNull(a);
        var result = new List<PanelLayout>();
        foreach (var header in HeaderCandidates(a, minHeaderHeight, maxHeaderHeight))
        {
            var h = header.Height;
            var hb = header.Bounds;
            if (FindRule(a.Frame, new PixelRect(hb.X, header.Top, hb.Width, header.Height), h) is not { } rule) continue;

            var x0 = Math.Max(0, Math.Min(rule.X, hb.X) - (int)Math.Round(PanelLeft * h));
            var x1 = Math.Min(a.Frame.Width, rule.X + rule.Width + (int)Math.Round(PanelRight * h));
            var y0 = Math.Max(0, hb.Y - h / 2);
            var y1 = Math.Min(a.Frame.Height, header.Bottom + (int)Math.Round(PanelDepth * h));
            var box = new PixelRect(x0, y0, x1 - x0, y1 - y0);
            result.Add(new PanelLayout(box, h, header, rule, Lines(a, box, h, rule.Y + 1)));
        }
        return result;
    }

    /// <summary>Lines of one cap height, 4-10 H wide, of two words, the first 25-45 % of the line.</summary>
    private static IEnumerable<PanelLine> HeaderCandidates(Analysis a, double minH, double maxH)
    {
        var seeds = a.Components
            .Where(c => c.Height >= minH && c.Height <= maxH && c.Width <= SeedMaxAspect * c.Height)
            .OrderBy(c => c.Left)
            .ToList();
        var used = new HashSet<Component>();
        foreach (var seed in seeds)
        {
            if (used.Contains(seed)) continue;
            var chain = new List<Component> { seed };
            var tol = EdgeTolerance * seed.Height;
            var right = seed.Right;
            foreach (var c in seeds)
            {
                if (c.Left <= right || used.Contains(c)) continue;
                if (c.Left - right - 1 > HeaderMaxGap * seed.Height) break;
                if (Math.Abs(c.Top - seed.Top) > tol || Math.Abs(c.Bottom - seed.Bottom) > tol) continue;
                chain.Add(c);
                right = c.Right;
            }
            foreach (var c in chain) used.Add(c);

            var top = Median(chain.Select(c => c.Top));
            var bottom = Median(chain.Select(c => c.Bottom));
            var h = bottom - top + 1;
            var span = chain[^1].Right - chain[0].Left + 1;
            if (span < HeaderMinSpan * h || span > HeaderMaxSpan * h) continue;

            var line = BuildLine(a, chain, top, h);
            // Two words, the first about a third of the line ("SCAN" of "SCAN RESULTS"). Glyph counts are not
            // checked here: kerned letters can touch; the reader confirms the letters with templates.
            var spaces = line.Glyphs.Select((g, i) => (g, i)).Where(p => p.g.SpaceBefore).Select(p => p.i).ToList();
            if (spaces.Count != 1) continue;
            var firstWord = line.Glyphs[spaces[0] - 1].Bounds.X + line.Glyphs[spaces[0] - 1].Bounds.Width - line.Glyphs[0].Bounds.X;
            if (firstWord < HeaderFirstWordMin * span || firstWord > HeaderFirstWordMax * span) continue;
            yield return line;
        }
    }

    /// <summary>
    /// A long thin line just under the header: the longest run of pixels on one row that differ
    /// sharply from the pixels a few rows above and below, starting near the header's left edge and
    /// reaching past its right edge.
    /// </summary>
    private static PixelRect? FindRule(Frame f, PixelRect header, int h)
    {
        var bottom = header.Y + header.Height - 1;
        var yFrom = Math.Max(RuleRowOffset, bottom + Math.Max(1, (int)Math.Round(RuleSearchFrom * h)));
        var yTo = Math.Min(f.Height - 1 - RuleRowOffset, bottom + (int)Math.Round(RuleSearchTo * h));
        var xFrom = Math.Max(0, header.X - 3 * h);
        var xTo = Math.Min(f.Width - 1, header.X + header.Width * 4);
        PixelRect? best = null;
        for (var y = yFrom; y <= yTo; y++)
        {
            int runStart = -1, lastHit = -1;
            for (var x = xFrom; x <= xTo + RuleMaxBreak + 1; x++)
            {
                var hit = x <= xTo && Distance(f, x, y, x, y - RuleRowOffset) >= RuleContrast && Distance(f, x, y, x, y + RuleRowOffset) >= RuleContrast;
                if (hit)
                {
                    if (runStart < 0) runStart = x;
                    lastHit = x;
                    continue;
                }
                if (runStart < 0 || x - lastHit <= RuleMaxBreak) continue;
                var len = lastHit - runStart + 1;
                if ((best is null || len > best.Value.Width)
                    && len >= RuleMinLength * header.Width
                    && runStart <= header.X + h
                    && lastHit >= header.X + header.Width - 1)
                    best = new PixelRect(runStart, y, len, 1);
                runStart = -1;
            }
        }
        return best;
    }

    private static int Distance(Frame f, int x0, int y0, int x1, int y1)
    {
        var a = (y0 * f.Width + x0) * 4;
        var b = (y1 * f.Width + x1) * 4;
        return Math.Abs(f.Bgra[a] - f.Bgra[b]) + Math.Abs(f.Bgra[a + 1] - f.Bgra[b + 1]) + Math.Abs(f.Bgra[a + 2] - f.Bgra[b + 2]);
    }

    /// <summary>
    /// The text lines wholly inside a box, top to bottom, for a cap height: as the panel's own lines are built (seed glyphs
    /// sharing top and bottom, members, re-threshold, grouping). The shape reader asks for its fields with this.
    /// </summary>
    public static IReadOnlyList<PanelLine> LinesIn(Analysis a, PixelRect box, int capHeight)
    {
        ArgumentNullException.ThrowIfNull(a);
        return Lines(a, box, Math.Max(4, capHeight), box.Y);
    }

    /// <summary>Text lines inside the panel box from row <paramref name="fromY"/> down, top to bottom.</summary>
    private static List<PanelLine> Lines(Analysis a, PixelRect box, int h, int fromY)
    {
        var inside = a.Components
            .Where(c => c.Left >= box.X && c.Right < box.X + box.Width && c.Top >= fromY && c.Bottom < box.Y + box.Height
                        && c.Height <= MemberMaxHeight * h)
            .ToList();
        var seeds = inside
            .Where(c => c.Height >= SeedMin * h && c.Height <= SeedMax * h)
            .OrderBy(c => c.Top)
            .ToList();

        // Seeds of one line share their top and bottom rows.
        var bands = new List<List<Component>>();
        foreach (var s in seeds)
        {
            var band = bands.FirstOrDefault(b =>
                Math.Abs(Median(b.Select(c => c.Top)) - s.Top) <= EdgeTolerance * h
                && Math.Abs(Median(b.Select(c => c.Bottom)) - s.Bottom) <= EdgeTolerance * h);
            if (band is null) bands.Add([s]);
            else band.Add(s);
        }

        var lines = new List<PanelLine>();
        var taken = new HashSet<Component>();
        foreach (var band in bands.OrderBy(b => Median(b.Select(c => c.Top))))
        {
            var top = Median(band.Select(c => c.Top));
            var bottom = Median(band.Select(c => c.Bottom));
            var lh = bottom - top + 1;
            var pad = BandPad * lh;
            // Everything in the band: seeds, dots, colon halves, parentheses.
            var members = inside
                .Where(c => !taken.Contains(c) && c.Top >= top - pad && c.Bottom <= bottom + pad)
                .ToList();
            foreach (var m in members) taken.Add(m);
            if (members.Count > 0) lines.Add(BuildLine(a, members, top, lh));
        }
        return lines;
    }

    private static int Median(IEnumerable<int> values)
    {
        var list = values.Order().ToList();
        return list[list.Count / 2];
    }

    /// <summary>
    /// Re-thresholds the line's own component pixels at <see cref="GlyphLevel"/> of the way from the
    /// background to the text (so glow that joins letters at the component level falls away), splits
    /// the ink into pieces (8-connected parts, grouped by <see cref="Group"/>), cuts a piece much wider
    /// than the line's median piece where it falls apart at a higher level, and cuts each piece's cell.
    /// </summary>
    private static PanelLine BuildLine(Analysis a, List<Component> members, int top, int h)
    {
        var f = a.Frame;
        var pad = (int)Math.Round(BandPad * h);
        var y0 = Math.Max(0, top - pad);
        var y1 = Math.Min(f.Height - 1, top + h - 1 + pad);
        var x0 = Math.Max(0, members.Min(c => c.Left) - 1);
        var x1 = Math.Min(f.Width - 1, members.Max(c => c.Right) + 1);
        var ids = members.Select(c => c.Id + 1).ToHashSet();

        var fore = new List<int>();
        var back = new List<int>();
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var i = y * f.Width + x;
                (ids.Contains(a.Labels[i]) ? fore : back).Add(a.InkMap[i]);
            }
        fore.Sort();
        back.Sort();
        var threshold = fore.Count == 0 ? 255 : back.Count == 0 ? ComponentInk
            : Math.Max(ComponentInk, (int)Math.Round(back[back.Count / 2] + GlyphLevel * (fore[fore.Count / 2] - back[back.Count / 2])));

        // A dim glyph keeps its own level. The line's level is set by its bold letters; the Gatac's purple figures (low
        // green, so low in this ink measure) sit well below it and would drop out of the composition rows. Only a
        // full-height, glyph-wide component clearly dimmer than its line gets one: bars, glow and bright letters keep
        // the line's level.
        Dictionary<int, int>? own = null;
        var lowest = threshold;
        if (back.Count > 0)
        {
            var backMedian = back[back.Count / 2];
            foreach (var c in members)
            {
                if (c.Height < SeedMin * h || c.Height > SeedMax * h || c.Width > DimGlyphMaxWidth * h) continue;
                var peak = 0;
                foreach (var p in c.Pixels) peak = Math.Max(peak, a.InkMap[p]);
                var dimLevel = Math.Max(ComponentInk, (int)Math.Round(backMedian + GlyphLevel * (peak - backMedian)));
                if (dimLevel > threshold - DimGlyphMargin) continue;
                (own ??= [])[c.Id + 1] = dimLevel;
                lowest = Math.Min(lowest, dimLevel);
            }
        }

        // Hot path (every pixel of the line box): a dim glyph's own level is looked up only for ink between the two levels.
        bool IsInk(int x, int y)
        {
            var i = y * f.Width + x;
            var v = a.InkMap[i];
            if (v >= threshold) return ids.Contains(a.Labels[i]);
            return v >= lowest && own is not null && own.TryGetValue(a.Labels[i], out var ownLevel) && v >= ownLevel;
        }

        // Glyph parts: 8-connected pieces of the re-thresholded ink, grouped (see Group).
        var rows = y1 - y0 + 1;
        var ink = new HashSet<(int X, int Y)>();
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                if (IsInk(x, y)) ink.Add((x, y));
        var groups = Group(ConnectedParts(ink), h);

        // Bold letters can touch at the mid level (measured on the Argo: glow between two letters at
        // 0x41-0x6d against cores of 0xa0-0xb6). A piece much wider than the line's median piece is looked
        // at again at higher levels; if it falls apart into full-height pieces there, it is cut between them
        // (its ink at the mid level kept, each cut column dropped).
        var full = groups.Where(g => Height(g.Pixels) > MaxFragment * h).Select(g => g.R - g.L + 1).Order().ToList();
        var median = full.Count > 0 ? full[full.Count / 2] : h;
        var level = fore.Count == 0 || back.Count == 0 ? 0 : fore[fore.Count / 2] - back[back.Count / 2];
        for (var k = groups.Count - 1; k >= 0; k--)
        {
            var g = groups[k];
            if (g.R - g.L + 1 <= MaxPieceWidth * median) continue;
            foreach (var splitLevel in SplitLevels)
            {
                var high = back.Count == 0 ? 255 : (int)Math.Round(back[back.Count / 2] + splitLevel * level);
                var cores = Group(ConnectedParts(g.Pixels.Where(p => a.InkMap[p.Y * f.Width + p.X] >= high).ToHashSet()), h);
                if (cores.Count < 2 || cores.Any(c => Height(c.Pixels) <= MaxFragment * h)) continue;
                var pieces = new List<(int L, int R, List<(int X, int Y)> Pixels)>();
                var from = g.L;
                for (var c = 0; c < cores.Count; c++)
                {
                    var to = g.R;
                    if (c + 1 < cores.Count)
                    {
                        var (lo, hi) = (Math.Min(cores[c].R, cores[c + 1].L), Math.Max(cores[c].R, cores[c + 1].L));
                        var cut = Enumerable.Range(lo, hi - lo + 1).OrderBy(x => g.Pixels.Count(p => p.X == x)).ThenBy(x => Math.Abs(x - (lo + hi) / 2.0)).First();
                        to = cut - 1;
                        var px = g.Pixels.Where(p => p.X >= from && p.X <= to).ToList();
                        if (px.Count > 0) pieces.Add((px.Min(p => p.X), px.Max(p => p.X), px));
                        from = cut + 1;
                        continue;
                    }
                    var last = g.Pixels.Where(p => p.X >= from && p.X <= to).ToList();
                    if (last.Count > 0) pieces.Add((last.Min(p => p.X), last.Max(p => p.X), last));
                }
                if (pieces.Count < 2) continue;
                groups.RemoveAt(k);
                groups.InsertRange(k, pieces);
                break;
            }
        }

        var glyphs = new List<PanelGlyph>();
        for (var k = 0; k < groups.Count; k++)
        {
            var (gl, gr, pixels) = groups[k];
            var cell = CellOf(pixels, y0, rows, h);
            var gt = pixels.Min(q => q.Y);
            var gb = pixels.Max(q => q.Y);
            var space = k > 0 && gl - groups[k - 1].R - 1 > WordGap * h;
            glyphs.Add(new PanelGlyph(new PixelRect(gl, gt, gr - gl + 1, gb - gt + 1), cell, space, pixels));
        }

        var bx0 = groups.Count > 0 ? groups[0].L : x0;
        var bx1 = groups.Count > 0 ? groups[^1].R : x1;
        return new PanelLine(new PixelRect(bx0, y0, bx1 - bx0 + 1, y1 - y0 + 1), top, h, glyphs);
    }

    /// <summary>8-connected pieces of some ink, each of at least <see cref="MinGlyphPartPixels"/> pixels.</summary>
    private static List<List<(int X, int Y)>> ConnectedParts(HashSet<(int X, int Y)> ink)
    {
        var parts = new List<List<(int X, int Y)>>();
        var seen = new HashSet<(int X, int Y)>();
        var stack = new Stack<(int X, int Y)>();
        foreach (var start in ink.OrderBy(p => p.Y).ThenBy(p => p.X))
        {
            if (!seen.Add(start)) continue;
            var part = new List<(int X, int Y)>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var (px, py) = stack.Pop();
                part.Add((px, py));
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var n = (px + dx, py + dy);
                        if (ink.Contains(n) && seen.Add(n)) stack.Push(n);
                    }
            }
            if (part.Count >= MinGlyphPartPixels) parts.Add(part);
        }
        return parts;
    }

    /// <summary>
    /// Groups parts into glyphs, left to right: parts that share most of their columns (a colon's dots)
    /// are one glyph, and so is a short fragment (at most 0.6 H high: a ring of a bold %) with anything
    /// it overlaps; kerned letters (T beside A) are full height and share only an edge.
    /// </summary>
    private static List<(int L, int R, List<(int X, int Y)> Pixels)> Group(List<List<(int X, int Y)>> parts, int h)
    {
        var groups = new List<(int L, int R, List<(int X, int Y)> Pixels)>();
        foreach (var part in parts.OrderBy(p => p.Min(q => q.X)))
        {
            var pl = part.Min(q => q.X);
            var pr = part.Max(q => q.X);
            var merged = false;
            for (var k = groups.Count - 1; k >= 0 && !merged; k--)
            {
                var g = groups[k];
                var overlap = Math.Min(g.R, pr) - Math.Max(g.L, pl) + 1;
                var fragment = Height(part) <= MaxFragment * h || Height(g.Pixels) <= MaxFragment * h;
                if (overlap < 1 || (!fragment && overlap * 2 < Math.Min(g.R - g.L + 1, pr - pl + 1))) continue;
                g.Pixels.AddRange(part);
                groups[k] = (Math.Min(g.L, pl), Math.Max(g.R, pr), g.Pixels);
                merged = true;
            }
            if (!merged) groups.Add((pl, pr, [.. part]));
        }
        groups.Sort((p, q) => p.L.CompareTo(q.L));
        return groups;
    }
    private static int Height(List<(int X, int Y)> pixels) => pixels.Max(q => q.Y) - pixels.Min(q => q.Y) + 1;

    /// <summary>
    /// Font synthesis (<see cref="Templates.FontGlyphSynth.Panel"/>): a frame holding one line of panel ink, a glyph
    /// between two reference glyphs of full cap height. The line is built as a real panel line is (<see cref="Lines"/>:
    /// band from the reference glyphs, members, re-threshold, grouping) and the cell of everything between the two
    /// reference glyphs is cut with <see cref="CellOf(PanelLine, IEnumerable{ValueTuple{int, int}})"/>. Null when the
    /// line does not come out as the two references with ink between them.
    /// </summary>
    internal static bool[,]? MiddleCell(Frame f)
    {
        var a = Analyse(f);
        var comps = a.Components.OrderBy(c => c.Left).ToList();
        if (comps.Count < 3) return null;
        var first = comps[0];
        var last = comps[^1];
        var h = first.Height;
        if (h < 4 || Math.Abs(last.Height - h) > 1) return null;
        var lines = Lines(a, new PixelRect(0, 0, f.Width, f.Height), h, 0);
        if (lines.Count != 1) return null;
        var g = lines[0].Glyphs;
        if (g.Count < 3 || g[0].Bounds.X > first.Right || g[^1].Bounds.X < last.Left
            || Math.Abs(g[0].Bounds.Width - g[^1].Bounds.Width) > 1) return null;
        var middle = g.Skip(1).Take(g.Count - 2).SelectMany(p => p.Pixels).ToList();
        return middle.Count == 0 ? null : CellOf(lines[0], middle);
    }

    /// <summary>The cell of some of a line's ink: the line's cell rows, the ink's columns plus one each side, centred in at least 0.8 cap heights.</summary>
    public static bool[,] CellOf(PanelLine line, IEnumerable<(int X, int Y)> pixels) =>
        CellOf(pixels.ToList(), line.Bounds.Y, line.Bounds.Height, line.Height);

    private static bool[,] CellOf(IReadOnlyList<(int X, int Y)> pixels, int y0, int rows, int h)
    {
        var gl = pixels.Min(q => q.X);
        var gr = pixels.Max(q => q.X);
        var cellCols = Math.Max(gr - gl + 3, (int)Math.Round(CellMinWidth * h));
        var off = (cellCols - (gr - gl + 3)) / 2;
        var cell = new bool[rows, cellCols];
        foreach (var (px, py) in pixels)
            cell[py - y0, px - gl + 1 + off] = true;
        return cell;
    }
}
