using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>
/// One character of a tag: its rectangle and its cell (rows from the digit top down 1.5 digit heights;
/// its own columns, centred in at least 0.8 digit heights).
/// </summary>
/// <param name="IsComma">Placed and sized as a comma (small, hanging below the digits), whatever it reads as.</param>
public sealed record TagGlyph(PixelRect Bounds, bool[,] Cell, bool IsComma = false);

/// <summary>A row of light digit-height glyphs (commas included), left to right.</summary>
public sealed record TextLine(PixelRect Bounds, int DigitTop, int DigitHeight, IReadOnlyList<TagGlyph> Glyphs);

/// <summary>A ping tag: an icon with a line of light digits to its right. Bounds covers both.</summary>
/// <param name="ShipStrip">
/// A box of the targeted-ship signature strip (see <see cref="PingTagFinder.FindShipStripTags"/>): a small
/// violet icon (IR bars, EM lightning or CS diamond) beside light digits. Such a tag is never read on its
/// own and never harvested; it only counts as a member of a ship group, whose numbers are ignored.
/// </param>
/// <param name="Welded">
/// Some of the digits were cut out of other light text touching them (weld recovery, rock tags only): another
/// contact's label runs over the tag, and it may hide part of the icon (044156: only the pin's head shows).
/// </param>
public sealed record TagCandidate(PixelRect Bounds, TextLine Text, PixelRect IconBounds, bool[,] Icon, bool ShipStrip = false,
    bool Welded = false);

/// <summary>
/// Finds ping tags in a frame already normalised to the 2160 px reference height. Every pixel
/// constant here was measured on native 4K tags (digits about 12 px high). A tag is a line of
/// near-white digits (split into glyphs by connected components) with an icon just left of it, the
/// icon being the pixels that stand out from the tag box's own colour.
/// </summary>
public static class PingTagFinder
{
    /// <summary>Digit glyph height range at the reference height (measured: 11-13 px).</summary>
    public const int MinDigitHeight = 9;
    public const int MaxDigitHeight = 16;

    // Everything below is relative to the line's digit height H.
    private const double MaxGlyphWidth = 1.2;        // a digit is narrower than it is tall
    private const double MaxSingleGlyphWidth = 0.62; // measured digits are at most half as wide as high; wider = touching glyphs
    private const double MinPairWidth = 0.9;         // two touching digits are at least this wide
    private const double EdgeTolerance = 0.2;        // digits share their top and bottom rows
    private const double MaxGlyphGap = 0.9;          // gap between neighbouring digits (comma included)
    private const double CellHeight = 1.5;           // the comma hangs below the baseline
    private const double CellMinWidth = 0.8;         // narrow glyphs (1, comma) are centred in a cell this wide
    private const double MaxCommaHeight = 0.5;
    private const double MaxCommaWidth = 0.45;
    private const double CommaMinTop = 0.55;         // a comma starts in the lower half
    private const double IconWindowLeft = 2.8;       // icon search: from 2.8 H left of the text (measured pin: 2.3-2.4 H)
    private const double IconWindowAbove = 0.8;      // measured pin top: 0.4-0.5 H above the digits
    private const double IconWindowBelow = 0.6;      // measured pin bottom: about 0.3 H below the digits (Hyun: 0.42 H)
    private const double MinBoxBelow = 0.3;          // a tag box reaches at least the pin's bottom below the digits
    private const double BoxEdgeDepth = 0.35;        // rows just past a box's bottom edge (4 px at H 12) that must all be outside it
    private const double BoxSampleWidth = 0.4;       // the icon-to-text gap (measured 0.55 H) shows the box colour
    // Icon right edge to the text. Rock tags: measured 0.55 H; 0.8 H rejects a tag whose narrow leading "1"
    // was lost (it would read 13,200 as 3,200), which the uniqueness gate cannot see (it covers substitutions,
    // not deletions). Ship-strip icons sit further out (measured on the Argo strips up to 1.0 H) and keep 1.0 H.
    private const double MaxIconGap = 0.8;
    private const double MaxStripIconGap = 1.0;
    private const double MinOccludedIconHeight = 1.0; // pin head above a label covering its base (044156: 1.17 H)
    private const double MinOccludedIconAbove = 0.3;  // ...starting above the digits as a pin does (044156: 0.42 H)
    // The head is narrower than the pin's base, so its right edge lies further from the text (044156: 0.92 H);
    // a lost leading "1" would still put it about 1.4 H away.
    private const double MaxOccludedIconGap = 1.0;
    private const double MinIconHeight = 1.45;       // measured rock pin: 1.6-1.9 H high, 1.3-1.65 H wide; the
    private const double MaxIconHeight = 2.15;       // icon slot is a fixed size in the tag layout
    // Targeted-ship strip icons, measured on three 4K Argo frames: IR bars 1.15-1.25 H high and 1.15-1.5 H
    // wide, EM lightning about 1.4 H high and 0.6-0.7 H wide, CS diamond 0.75-0.85 H high and 1.75-1.85 H wide.
    private const double MinStripIconHeight = 0.6;
    private const double MinStripIconWidth = 0.45;
    private const int MinStripDigits = 3;            // a strip value has at least three digit glyphs (measured 4-5)
    private const double StripIconWindowLeft = 3.4;  // measured icon left edge: bars 2.0 H, lightning 1.6 H, diamond 2.85 H left of the text
    private const double MinIconWidth = 0.8;         // (narrower allowed for heat / EM icons, not yet seen natively)
    private const double MaxIconWidth = 1.9;
    private const double BoxInside = 0.4;            // box check strips, from the tag's left and right ends
    private const double BoxOutsideNear = 1.1;
    private const double BoxOutsideFar = 1.6;
    private const double BoxAboveNear = 0.2;         // above the icon top: outside the box
    private const double BoxAboveFar = 0.6;
    private const int BoxContrast = 45;              // measured box-to-surroundings difference: 86-114
    private const int IconSalience = 150;           // sum of |R|+|G|+|B| differences from the box colour
    private const int MinIconPart = 3;               // pixels; smaller specks are noise
    private const int MaxComponentSide = 48;         // larger light areas (lights, the sun) hold no glyph
    private const int WeldSlack = 1;                 // px: a digit cut out of welded text spans the line's digit rows
    private const double MinWeldBeyond = 0.5;        // welded other text runs at least this far past the digit rows

    /// <summary>The light-text pixels of a frame, split into connected components. Reused across ladder factors.</summary>
    public sealed class Analysis
    {
        internal Analysis(Frame frame, List<Component> components)
        {
            Frame = frame;
            Components = components;
        }

        public Frame Frame { get; }
        internal List<Component> Components { get; }
    }

    internal sealed record Component(int Left, int Top, int Right, int Bottom, List<int> Pixels)
    {
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
    }

    /// <summary>
    /// Tag text is light and only faintly tinted, whatever the HUD colour: cyan-white on the orange
    /// MOLE HUD (measured bcffff), white to lavender on the indigo Hyun HUD. Bright on average, and no
    /// channel dark (saturated HUD colours such as orange labels or an indigo pin fail that).
    /// </summary>
    public static bool IsText(byte r, byte g, byte b) => r + g + b >= 3 * 0xc8 && Math.Min(r, Math.Min(g, b)) >= 0xa0;

    public static Analysis Analyse(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var w = f.Width;
        var h = f.Height;
        var px = f.Bgra;
        var mask = new bool[w * h];
        for (var i = 0; i < w * h; i++)
            mask[i] = IsText(px[i * 4 + 2], px[i * 4 + 1], px[i * 4]);
        return AnalyseMask(f, mask);
    }

    /// <summary>
    /// Like <see cref="Analyse"/>, but the text is whatever stands out as small bright shapes in this frame (a top-hat of the
    /// pixels' whiteness cut at a level learnt from the frame, see <see cref="MarkerMask"/>), not what passes a fixed light
    /// colour: it finds tags in any HUD colour.
    /// </summary>
    public static Analysis AnalyseLearned(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var mask = MarkerMask.Build(f.Bgra, f.Width, f.Height, out var tophat);
        var welded = new List<List<int>>();
        var analysis = AnalyseMask(f, mask, welded);

        // A tag's plate can come out as bright as its digits against a dark sky, and weld them into one lump too big for a
        // glyph. The cut is learnt a second time inside such lumps alone, which falls between plate and digits.
        if (welded.Count > 0)
        {
            var histogram = new long[256];
            foreach (var lump in welded)
                foreach (var p in lump) histogram[tophat[p]]++;
            var level = MarkerMask.OtsuLevel(histogram);
            var peeled = new bool[f.Width * f.Height];
            foreach (var lump in welded)
                foreach (var p in lump) peeled[p] = tophat[p] > level;
            analysis.Components.AddRange(AnalyseMask(f, peeled, null).Components);
        }
        return analysis;
    }

    /// <summary>The widest and tallest lump that may be a tag's plate welded to its digits (see <see cref="AnalyseLearned"/>).</summary>
    private const int MaxWeldedWidth = 400, MaxWeldedHeight = 64;

    private static Analysis AnalyseMask(Frame f, bool[] mask, List<List<int>>? welded = null)
    {
        var w = f.Width;
        var h = f.Height;

        var components = new List<Component>();
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start]) continue;
            mask[start] = false;
            stack.Push(start);
            var pixels = new List<int>();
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
            if (right - left < MaxComponentSide && bottom - top < MaxComponentSide)
                components.Add(new Component(left, top, right, bottom, pixels));
            else if (welded is not null && right - left < MaxWeldedWidth && bottom - top < MaxWeldedHeight)
                welded.Add(pixels);
        }
        return new Analysis(f, components);
    }

    /// <summary>
    /// Lines of digit-height glyphs. <paramref name="factor"/> is the HUD-scale ladder step: the
    /// result is as if the frame had been resized by it first (the reference glyph heights are
    /// divided by it), but rectangles stay in this frame's pixels.
    /// </summary>
    public static IReadOnlyList<TextLine> FindLines(Analysis a, double factor = 1.0) =>
        FindLines(a, factor, unweld: false).Select(l => l.Line).ToList();

    /// <param name="unweld">Also take digits welded to other light text touching the line (see <see cref="Unweld"/>);
    /// rock tags only, where another contact's label can run under the tag. Welded is true for such a line.</param>
    private static List<(TextLine Line, bool Welded)> FindLines(Analysis a, double factor, bool unweld)
    {
        ArgumentNullException.ThrowIfNull(a);
        var minH = MinDigitHeight / factor;
        var maxH = MaxDigitHeight / factor;

        // Touching glyphs (in bright scenes a comma can touch the next digit) are split first.
        var pool = new List<Component>(a.Components.Count);
        foreach (var c in a.Components)
        {
            if (c.Height >= minH && c.Height <= maxH && c.Width > MaxSingleGlyphWidth * c.Height && c.Width <= 2 * MaxGlyphWidth * c.Height)
                pool.AddRange(Split(c, a.Frame.Width, (int)Math.Floor(MaxSingleGlyphWidth * c.Height)));
            else
                pool.Add(c);
        }

        var nearby = new Pool(pool);
        var digits = pool
            .Where(c => c.Height >= minH && c.Height <= maxH && c.Width <= MaxGlyphWidth * c.Height)
            .OrderBy(c => c.Left)
            .ToList();
        // Light components taller than a digit: possibly digits welded to other HUD text touching them (see Unweld).
        var tall = unweld ? pool.Where(c => c.Height > maxH).OrderBy(c => c.Left).ToList() : [];
        var tallLefts = tall.Select(c => c.Left).ToArray();
        var welded = new HashSet<Component>();
        var used = new HashSet<Component>();
        var lines = new List<(TextLine, bool)>();

        foreach (var seed in digits)
        {
            if (used.Contains(seed)) continue;
            var members = new List<Component> { seed };
            int top = seed.Top, bottom = seed.Bottom, right = seed.Right;
            var tolerance = EdgeTolerance * seed.Height;
            foreach (var c in digits)
            {
                if (c.Left <= right || used.Contains(c)) continue;
                if (c.Left - right - 1 > MaxGlyphGap * seed.Height) break;
                if (Math.Abs(c.Top - top) > tolerance || Math.Abs(c.Bottom - bottom) > tolerance) continue;
                members.Add(c);
                right = c.Right;
            }
            foreach (var m in members) used.Add(m);
            if (CutShort(nearby, members, maxH)) continue;

            // Digits welded to other text are taken only when the whole line then reads as a thousands-grouped
            // number (the HUD always draws the comma): light shapes touching other lines (tag pins, in-world
            // labels, HUD readouts) cut out the same way give no such pattern.
            if (tall.Count > 0)
            {
                var grown = new List<Component>(members);
                if (Unweld(a.Frame.Width, grown, tall, tallLefts, welded) is { Pieces.Count: > 0 } weld
                    && BuildLine(a.Frame, nearby, weld.Pieces, grown) is var line && IsGroupedNumber(line))
                {
                    foreach (var s in weld.Sources) welded.Add(s);
                    lines.Add((line, true));
                    continue;
                }
            }
            lines.Add((BuildLine(a.Frame, nearby, [], members), false));
        }
        return lines;
    }

    /// <summary>
    /// Whether the line is missing glyphs that the ladder step's height range alone left out: a light component on the
    /// line's own rows (top and bottom within <see cref="EdgeTolerance"/>), digit-shaped (at most two digits wide),
    /// within the glyph gap of the line or between its digits (not under one of them), and taller than <paramref name="maxH"/>.
    /// The game draws a tag's digits a pixel apart in height (sub-pixel placement): on the Argo FOV-85 frames some are
    /// 17 px high and some 18, and at x0.9 (up to 17.8 px) "14,400" was found as "14,4" and read as 144 by both readers;
    /// a lost digit before the comma would have made "1,400" of it. Such a line is no line at this step; the step whose
    /// range holds every digit finds it whole. The tag's icon, a comma and welded text do not share both edges.
    /// <para>
    /// Lines of one glyph are kept as before (a lone glyph beside a taller letter of an in-world label, on 040011, 044409
    /// and 045058): cut from a tag, one digit keeps the comma after it and never reads as a number. Glyphs too short for
    /// the step are not looked for: no step's range has been seen to cut a tag from below.
    /// </para>
    /// </summary>
    private static bool CutShort(Pool pool, List<Component> members, double maxH)
    {
        if (members.Count < 2) return false;
        var top = members.Min(m => m.Top);
        var bottom = members.Max(m => m.Bottom);
        var h = bottom - top + 1;
        var tolerance = EdgeTolerance * h;
        var reach = MaxGlyphGap * h;
        var left = members.Min(m => m.Left);
        var right = members.Max(m => m.Right);
        foreach (var c in pool.Near((int)Math.Floor(left - reach - 1), right + reach + 1))
        {
            if (c.Height <= maxH) continue; // in range: a digit of this step (or not digit-shaped)
            if (c.Right < left - reach - 1 || c.Left > right + reach + 1) continue;
            if (Math.Abs(c.Top - top) > tolerance || Math.Abs(c.Bottom - bottom) > tolerance) continue;
            if (c.Width > 2 * MaxGlyphWidth * c.Height) continue;
            if (members.Any(m => Overlap(m, c) > 0)) continue; // a fragment of one of the line's own digits
            return true;
        }
        return false;
    }

    /// <summary>Glyphs shaped like d{1,3}(,ddd)+: digits with commas grouping them in threes.</summary>
    private static bool IsGroupedNumber(TextLine line)
    {
        var groups = string.Concat(line.Glyphs.Select(g => g.IsComma ? ',' : 'd')).Split(',');
        return groups.Length >= 2 && groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3);
    }

    /// <summary>
    /// Digits welded to other light HUD text: on 044156 another contact's "31.0km" label runs just under the
    /// Hyun 14,000 tag, its top row touching the digits' bottom row, so 1, 4, the comma and the first 0 are one
    /// component 25 px high with the label and never pass as digits. A taller component next to the line is cut
    /// to the line's digit rows and split into connected pieces there; a piece as high as the line's digits
    /// that the component continues on one side only (below or above, where the other text is) joins the line
    /// as a digit when it chains on within the digit gap. A light bar crossing the digit rows continues on both
    /// sides and never joins. <paramref name="members"/> grows in place; returns every piece of the components
    /// used (digits, the comma and fragments, for the line's glyph groups) and those components (none if nothing
    /// joined). Components in <paramref name="welded"/> (taken by an earlier line) are skipped.
    /// </summary>
    private static (List<Component> Pieces, HashSet<Component> Sources) Unweld(int frameWidth, List<Component> members,
        List<Component> tall, int[] tallLefts, HashSet<Component> welded)
    {
        var top = members.Min(m => m.Top);
        var bottom = members.Max(m => m.Bottom);
        var h = bottom - top + 1;
        var tolerance = EdgeTolerance * h;
        var reach = MaxGlyphGap * h;
        var left = members.Min(m => m.Left);
        var right = members.Max(m => m.Right);

        var candidates = new List<(Component Piece, Component Source)>();
        var pieces = new Dictionary<Component, List<Component>>();
        var sources = new HashSet<Component>();
        while (true)
        {
            // Candidate digits from every taller component not yet looked at that crosses the digit rows near the
            // line's current ends (a component further out comes within reach once a nearer digit has joined).
            // Sorted by Left: start where a component (at most MaxComponentSide wide) can first reach the line.
            for (var ti = LowerBound(tallLefts, (int)Math.Floor(left - reach - 1) - MaxComponentSide); ti < tall.Count; ti++)
            {
                var t = tall[ti];
                if (t.Left > right + reach + 1) break;
                if (welded.Contains(t) || pieces.ContainsKey(t) || t.Right < left - reach - 1) continue;
                if (t.Top > top + tolerance || t.Bottom < bottom - tolerance) continue;
                // The other text lies on one side, as a line of its own: the component starts at the line's top row
                // and runs on at least MinWeldBeyond below, or the mirror image above (044156: "km" runs 1.1 H below).
                // A tag pin left of the digits reaches past both sides; a taller glyph cut down to this line (an
                // in-world label on 040203, 0.3 H above) does not run far enough.
                var below = t.Top >= top - WeldSlack && t.Bottom - bottom >= MinWeldBeyond * h;
                var above = t.Bottom <= bottom + WeldSlack && top - t.Top >= MinWeldBeyond * h;
                if (!below && !above) continue;
                var cut = Clip(t, frameWidth, top, bottom);
                pieces[t] = cut;
                var all = new HashSet<int>(t.Pixels);
                foreach (var p in cut)
                {
                    // Cut out of the other text exactly along the line's digit rows (1 px slack).
                    if (p.Top - top > WeldSlack || bottom - p.Bottom > WeldSlack) continue;
                    if (ContinuesPast(p, all, frameWidth, top, -1) && ContinuesPast(p, all, frameWidth, bottom, +1)) continue;
                    foreach (var part in p.Width > MaxSingleGlyphWidth * h && p.Width <= 2 * MaxGlyphWidth * h
                                 ? Split(p, frameWidth, (int)Math.Floor(MaxSingleGlyphWidth * h)) : [p])
                        if (part.Width <= MaxGlyphWidth * h && part.Top - top <= WeldSlack && bottom - part.Bottom <= WeldSlack)
                            candidates.Add((part, t));
                }
            }

            // Chain one on, nearest end first.
            var next = candidates
                .Where(c => !members.Contains(c.Piece)
                            && ((c.Piece.Left > right && c.Piece.Left - right - 1 <= reach) || (c.Piece.Right < left && left - c.Piece.Right - 1 <= reach)))
                .OrderBy(c => Math.Min(Math.Abs(c.Piece.Left - right), Math.Abs(left - c.Piece.Right)))
                .FirstOrDefault();
            if (next.Piece is null) break;
            members.Add(next.Piece);
            sources.Add(next.Source);
            left = Math.Min(left, next.Piece.Left);
            right = Math.Max(right, next.Piece.Right);
        }
        return (sources.SelectMany(s => pieces[s]).ToList(), sources);
    }

    /// <summary>The component's pixels in rows [top, bottom], split into 8-connected pieces.</summary>
    private static List<Component> Clip(Component c, int frameWidth, int top, int bottom)
    {
        var left = new HashSet<int>(c.Pixels.Where(p => p / frameWidth >= top && p / frameWidth <= bottom));
        var result = new List<Component>();
        var stack = new Stack<int>();
        while (left.Count > 0)
        {
            var start = left.First();
            left.Remove(start);
            stack.Push(start);
            var pixels = new List<int>();
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                pixels.Add(p);
                var x = p % frameWidth;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (x + dx < 0 || x + dx >= frameWidth) continue;
                        var n = p + dy * frameWidth + dx;
                        if (left.Remove(n)) stack.Push(n);
                    }
            }
            result.Add(new Component(pixels.Min(p => p % frameWidth), pixels.Min(p => p / frameWidth),
                pixels.Max(p => p % frameWidth), pixels.Max(p => p / frameWidth), pixels));
        }
        return result;
    }

    /// <summary>Whether the clipped piece touches the source component's pixels in the row just past <paramref name="edge"/>.</summary>
    private static bool ContinuesPast(Component piece, HashSet<int> source, int frameWidth, int edge, int step)
    {
        foreach (var p in piece.Pixels)
        {
            if (p / frameWidth != edge) continue;
            var x = p % frameWidth;
            for (var dx = -1; dx <= 1; dx++)
                if (x + dx >= 0 && x + dx < frameWidth && source.Contains((edge + step) * frameWidth + x + dx))
                    return true;
        }
        return false;
    }

    /// <summary>Lines that have a tag icon just left of them.</summary>
    public static IReadOnlyList<TagCandidate> FindTags(Analysis a, double factor = 1.0)
    {
        var tags = new List<TagCandidate>();
        foreach (var (line, welded) in FindLines(a, factor, unweld: true))
        {
            if (FindIcon(a.Frame, line, welded: welded) is not { } icon) continue;
            var b = line.Bounds;
            var x0 = Math.Min(b.X, icon.Bounds.X);
            var y0 = Math.Min(b.Y, icon.Bounds.Y);
            var x1 = Math.Max(b.X + b.Width, icon.Bounds.X + icon.Bounds.Width);
            var y1 = Math.Max(b.Y + b.Height, icon.Bounds.Y + icon.Bounds.Height);
            if (!HasBox(a.Frame, line, x0, x1, icon.Bounds.Y)) continue;
            tags.Add(new TagCandidate(new PixelRect(x0, y0, x1 - x0, y1 - y0), line, icon.Bounds, icon.Mask, Welded: welded));
        }
        return tags;
    }

    /// <summary>
    /// Violet signature icons: blue well above green and red. The targeted-ship strip's icons measure
    /// RGB 147,108,243 to 193,175,254 (dark and bright scenes); white or cyan text and orange HUD fail.
    /// </summary>
    public static bool IsViolet(byte r, byte g, byte b) => b >= 150 && b - g >= 45 && b - r >= 35;

    /// <summary>
    /// Boxes of the targeted-ship signature strip (top centre of the HUD: IR bars, EM lightning, CS diamond,
    /// each beside a value): a line of at least three light digit glyphs inside a box, with a violet icon
    /// 0.6-2.15 digit heights high just left of it. An icon light enough to pass as text (the lightning over a
    /// bright scene) joins the line as its first glyph and is taken off it again. The values are not read:
    /// these candidates only make up ship groups.
    /// </summary>
    public static IReadOnlyList<TagCandidate> FindShipStripTags(Analysis a, double factor = 1.0)
    {
        ArgumentNullException.ThrowIfNull(a);
        var f = a.Frame;
        var tags = new List<TagCandidate>();
        foreach (var found in FindLines(a, factor))
        {
            var glyphs = found.Glyphs.SkipWhile(g => IsVioletGlyph(f, g)).ToList();
            var digits = glyphs.Where(g => !g.IsComma).ToList();
            if (digits.Count < MinStripDigits) continue;
            var line = glyphs.Count == found.Glyphs.Count ? found : Reline(glyphs, digits);
            if (FindIcon(f, line, strip: true) is not { } icon) continue;
            var b = line.Bounds;
            var x0 = Math.Min(b.X, icon.Bounds.X);
            var y0 = Math.Min(b.Y, icon.Bounds.Y);
            var x1 = Math.Max(b.X + b.Width, icon.Bounds.X + icon.Bounds.Width);
            var y1 = Math.Max(b.Y + b.Height, icon.Bounds.Y + icon.Bounds.Height);
            if (!HasBox(f, line, x0, x1, icon.Bounds.Y)) continue;
            tags.Add(new TagCandidate(new PixelRect(x0, y0, x1 - x0, y1 - y0), line, icon.Bounds, icon.Mask, ShipStrip: true));
        }
        return tags;
    }

    /// <summary>The glyph's light pixels are violet on average (an icon part, not a white digit).</summary>
    private static bool IsVioletGlyph(Frame f, TagGlyph g)
    {
        long r = 0, gr = 0, b = 0;
        var n = 0;
        for (var y = g.Bounds.Y; y < g.Bounds.Y + g.Bounds.Height; y++)
            for (var x = g.Bounds.X; x < g.Bounds.X + g.Bounds.Width; x++)
            {
                var o = (y * f.Width + x) * 4;
                if (!IsText(f.Bgra[o + 2], f.Bgra[o + 1], f.Bgra[o])) continue;
                b += f.Bgra[o]; gr += f.Bgra[o + 1]; r += f.Bgra[o + 2];
                n++;
            }
        return n > 0 && IsViolet((byte)(r / n), (byte)(gr / n), (byte)(b / n));
    }

    /// <summary>A line made of the given glyphs, its digit top and height taken from its digits.</summary>
    private static TextLine Reline(List<TagGlyph> glyphs, List<TagGlyph> digits)
    {
        var x0 = glyphs.Min(g => g.Bounds.X);
        var y0 = glyphs.Min(g => g.Bounds.Y);
        var x1 = glyphs.Max(g => g.Bounds.X + g.Bounds.Width);
        var y1 = glyphs.Max(g => g.Bounds.Y + g.Bounds.Height);
        var top = digits.Min(d => d.Bounds.Y);
        var height = digits.Max(d => d.Bounds.Y + d.Bounds.Height) - top;
        return new TextLine(new PixelRect(x0, y0, x1 - x0, y1 - y0), top, height, glyphs);
    }

    /// <summary>
    /// Splits a too-wide component: a comma touching a digit is cut off at the column that leaves a
    /// comma-shaped piece with the least ink; two touching digits (together nearly as wide as high)
    /// are cut at the column with the least ink. The cut column is dropped (never one of the outer
    /// two). A bold digit stays whole.
    /// <para>
    /// A comma cut keeps the component's bottom row in one of its pieces (the comma hangs there, or the
    /// digit ends there); a cut whose dropped column held the only bottom-row ink is no comma cut. Without
    /// that, a bold Hyun 4 (044338: 9 px wide at H 12, crossbar running two columns past a stem that is one
    /// light column wide below it) was cut at the stem into a short digit and a "comma" made of the
    /// crossbar's end, and the tag lost its 4.
    /// </para>
    /// </summary>
    private static IEnumerable<Component> Split(Component c, int frameWidth, int maxWidth)
    {
        if (c.Width <= maxWidth || c.Width < 5)
        {
            yield return c;
            yield break;
        }
        var ink = new int[c.Width];
        foreach (var p in c.Pixels) ink[p % frameWidth - c.Left]++;

        List<Component>? best = null;
        var bestInk = int.MaxValue;
        var bestIsComma = false;
        for (var cut = 2; cut < c.Width - 2; cut++)
        {
            var pieces = Cut(c, frameWidth, cut);
            if (pieces.Count < 2) continue;
            var isComma = pieces.Any(p => p.Height <= MaxCommaHeight * c.Height && p.Top - c.Top >= (1 - MaxCommaHeight) * c.Height)
                          && pieces.Max(p => p.Bottom) == c.Bottom;
            if (!isComma && c.Width < MinPairWidth * c.Height) continue;
            if ((isComma && !bestIsComma) || (isComma == bestIsComma && ink[cut] < bestInk))
            {
                best = pieces;
                bestInk = ink[cut];
                bestIsComma = isComma;
            }
        }
        if (best is null)
        {
            yield return c;
            yield break;
        }
        foreach (var piece in best)
            foreach (var part in Split(piece, frameWidth, maxWidth)) yield return part;
    }

    private static List<Component> Cut(Component c, int frameWidth, int cut)
    {
        var pieces = new List<Component>(2);
        foreach (var side in new[] { c.Pixels.Where(p => p % frameWidth < c.Left + cut), c.Pixels.Where(p => p % frameWidth > c.Left + cut) })
        {
            var pixels = side.ToList();
            if (pixels.Count == 0) continue;
            pieces.Add(new Component(pixels.Min(p => p % frameWidth), pixels.Min(p => p / frameWidth),
                pixels.Max(p => p % frameWidth), pixels.Max(p => p / frameWidth), pixels));
        }
        return pieces;
    }

    /// <summary>
    /// A frame's light components (after splitting), indexed by left edge, so a line looks only at the components
    /// near it instead of the whole frame. <see cref="Near"/> gives them in the pool's own order.
    /// </summary>
    private sealed class Pool
    {
        private readonly List<Component> _items;
        private readonly int[] _lefts;   // ascending
        private readonly int[] _indices; // pool index of each entry of _lefts

        public Pool(List<Component> items)
        {
            _items = items;
            _indices = Enumerable.Range(0, items.Count).ToArray();
            _lefts = items.Select(c => c.Left).ToArray();
            Array.Sort(_lefts, _indices);
        }

        /// <summary>
        /// Every component that can reach columns [<paramref name="left"/>, <paramref name="maxLeft"/>]: its left edge
        /// at most <paramref name="maxLeft"/>, and starting close enough to <paramref name="left"/> to reach it (no
        /// component is wider than <see cref="MaxComponentSide"/>). A superset of what a caller keeps, in pool order.
        /// </summary>
        public IEnumerable<Component> Near(int left, double maxLeft)
        {
            var from = LowerBound(_lefts, left - MaxComponentSide);
            var picked = new List<int>();
            for (var j = from; j < _lefts.Length && _lefts[j] <= maxLeft; j++) picked.Add(_indices[j]);
            picked.Sort();
            foreach (var i in picked) yield return _items[i];
        }
    }

    /// <summary>The first index whose value is at least <paramref name="value"/> (values ascending).</summary>
    private static int LowerBound(int[] values, int value)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (values[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <param name="extra">Components outside the pool (pieces cut from welded text), taken after the pool's.</param>
    private static TextLine BuildLine(Frame f, Pool pool, List<Component> extra, List<Component> digits)
    {
        var top = digits.Min(d => d.Top);
        var bottom = digits.Max(d => d.Bottom);
        var h = bottom - top + 1;
        var left = digits.Min(d => d.Left);
        var right = digits.Max(d => d.Right);

        // Glyph groups: each digit, plus fragments under it and commas between or after the digits.
        var groups = digits.Select(d => new List<Component> { d }).ToList();
        foreach (var c in pool.Near(left, right + MaxGlyphGap * h).Concat(extra))
        {
            if (digits.Contains(c) || c.Top < top - EdgeTolerance * h || c.Bottom > top + CellHeight * h - 1) continue;
            if (c.Right < left || c.Left > right + MaxGlyphGap * h) continue;

            var host = groups.FirstOrDefault(g => Overlap(g[0], c) * 2 >= c.Width);
            if (host is not null && c.Bottom <= bottom + EdgeTolerance * h)
            {
                host.Add(c); // a fragment of a digit
            }
            else if (c.Height <= MaxCommaHeight * h && c.Width <= MaxCommaWidth * h && c.Top >= top + CommaMinTop * h
                     && c.Left > left)
            {
                groups.Add([c]);
            }
        }
        groups.Sort((p, q) => p.Min(c => c.Left).CompareTo(q.Min(c => c.Left)));

        var cellRows = (int)Math.Round(CellHeight * h);
        var ranges = groups.Select(g => (Left: g.Min(c => c.Left), Right: g.Max(c => c.Right))).ToList();
        var threshold = InkThreshold(f, groups.SelectMany(g => g).ToList(), ranges[0].Left - 1, top, ranges[^1].Right + 2, top + cellRows);

        var glyphs = new List<TagGlyph>();
        int x0 = int.MaxValue, y0 = top, x1 = -1, y1 = bottom;
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var (gl, gr) = ranges[i];
            var gt = g.Min(c => c.Top);
            var gb = g.Max(c => c.Bottom);

            // The cell is re-thresholded at the line's own mid level (halfway from the box to the text), so
            // a stroke covers the same share of its pixels on a bright or a dark background. It takes one
            // column more on each side, unless that column belongs to a neighbouring glyph.
            var cl = gl - 1;
            var cr = gr + 1;
            if (i > 0 && ranges[i - 1].Right >= cl) cl = gl;
            if (i + 1 < groups.Count && ranges[i + 1].Left <= cr) cr = gr;
            cl = Math.Max(0, cl);
            cr = Math.Min(f.Width - 1, cr);
            var cellCols = Math.Max(cr - cl + 1, (int)Math.Round(CellMinWidth * h));
            var pad = (cellCols - (cr - cl + 1)) / 2;
            var cell = new bool[cellRows, cellCols];
            // Digits end at the baseline; only a comma reaches below it.
            var isDigit = g.Any(digits.Contains);
            var lastRow = isDigit ? Math.Min(bottom + 1, top + cellRows - 1) : top + cellRows - 1;
            for (var y = top; y <= Math.Min(f.Height - 1, lastRow); y++)
                for (var x = cl; x <= cr; x++)
                    cell[y - top, x - cl + pad] = Luma(f, x, y) >= threshold;
            glyphs.Add(new TagGlyph(new PixelRect(gl, gt, gr - gl + 1, gb - gt + 1), cell, !isDigit));
            x0 = Math.Min(x0, gl); x1 = Math.Max(x1, gr);
            y0 = Math.Min(y0, gt); y1 = Math.Max(y1, gb);
        }
        return new TextLine(new PixelRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1), top, h, glyphs);
    }

    /// <summary>
    /// The tag sits in a translucent box that ends a little beyond the icon (measured: 0.8 H) and the
    /// text (0.5 H). The box shows when the colour just inside an end differs from the colour a little
    /// further out, on at least one side (the other side may touch a neighbouring tag's box).
    /// </summary>
    private static bool HasBox(Frame f, TextLine line, int left, int right, int iconTop)
    {
        var h = line.DigitHeight;
        int R(double k) => (int)Math.Round(k * h);
        var y0 = line.DigitTop;
        var y1 = line.DigitTop + h;
        bool Side(int inX0, int inX1, int outX0, int outX1) =>
            MedianColour(f, inX0, y0, inX1, y1) is { } inside
            && MedianColour(f, outX0, y0, outX1, y1) is { } outside
            && Distance(inside, outside) >= BoxContrast;
        if (Side(left - R(BoxInside), left, left - R(BoxOutsideFar), left - R(BoxOutsideNear))
            || Side(right, right + R(BoxInside), right + R(BoxOutsideNear), right + R(BoxOutsideFar)))
            return true;

        // A tag in the middle of a row of tags has neighbouring boxes on both sides: look above the text
        // instead (the box ends just above the icon, measured 0.4-0.5 H above the digits).
        var tx0 = line.Bounds.X;
        var tx1 = line.Bounds.X + line.Bounds.Width;
        return MedianColour(f, tx0, line.DigitTop - R(BoxInside) + 1, tx1, line.DigitTop) is { } under
            && MedianColour(f, tx0, iconTop - R(BoxAboveFar), tx1, iconTop - R(BoxAboveNear)) is { } over
            && Distance(under, over) >= BoxContrast;
    }

    private static int Luma(Frame f, int x, int y)
    {
        var o = (y * f.Width + x) * 4;
        return (f.Bgra[o] + f.Bgra[o + 1] + f.Bgra[o + 2]) / 3;
    }

    /// <summary>Halfway between the median brightness of the text pixels and of everything else in the region.</summary>
    private static int InkThreshold(Frame f, List<Component> text, int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
        x1 = Math.Min(f.Width, x1); y1 = Math.Min(f.Height, y1);
        var ink = new HashSet<int>(text.SelectMany(c => c.Pixels));
        var fore = ink.Select(p => Luma(f, p % f.Width, p / f.Width)).Order().ToList();
        var back = new List<int>();
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
                if (!ink.Contains(y * f.Width + x))
                    back.Add(Luma(f, x, y));
        back.Sort();
        if (fore.Count == 0 || back.Count == 0) return 0;
        return (fore[fore.Count / 2] + back[back.Count / 2] + 1) / 2;
    }

    private static int Overlap(Component a, Component b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) + 1);

    /// <summary>Per-channel (B, G, R) median over [x0, x1) x [y0, y1) clipped to the frame; null when empty.</summary>
    private static int[]? MedianColour(Frame f, int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
        x1 = Math.Min(f.Width, x1); y1 = Math.Min(f.Height, y1);
        if (x1 <= x0 || y1 <= y0) return null;
        var result = new int[3];
        var values = new List<byte>((x1 - x0) * (y1 - y0));
        for (var ch = 0; ch < 3; ch++)
        {
            values.Clear();
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                    values.Add(f.Bgra[(y * f.Width + x) * 4 + ch]);
            values.Sort();
            result[ch] = values[values.Count / 2];
        }
        return result;
    }

    private static int Distance(int[] a, int[] b) => Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1]) + Math.Abs(a[2] - b[2]);

    /// <summary>
    /// The tag icon left of the line. When none is found, the window is tried once more ending where the tag box
    /// ends below the digits, if that is inside it: the Hyun box ends at the pin's bottom row (044338: 0.42 H
    /// below the digits; the window reaches 0.6 H), and the sky just below it touches the pin, so the pin was
    /// dropped as background touching the window's bottom edge.
    /// <para>
    /// A line with digits welded to other text below it (<paramref name="welded"/>) is tried a third time with the
    /// window ending at the digits' bottom row: the other contact's label also covers the pin's lower part
    /// (044156: the pin's base merges with the white "31.0" under it), so only the pin's head is seen. It must
    /// start above the digits like a pin head and be at least <see cref="MinOccludedIconHeight"/> high.
    /// </para>
    /// </summary>
    private static (PixelRect Bounds, bool[,] Mask)? FindIcon(Frame f, TextLine line, bool strip = false, bool welded = false) =>
        FindIcon(f, line, strip, boxEnd: null)
        ?? (BoxEnd(f, line) is { } end ? FindIcon(f, line, strip, end) : null)
        ?? (welded ? FindIcon(f, line, strip, boxEnd: null, occluded: true) : null);

    /// <summary>
    /// The first row below the digits, within the icon window, where the icon-to-text gap leaves the box colour
    /// (as different as an icon pixel). It must be the box's bottom edge running under the whole tag: under the
    /// text the row above it is still box-coloured and the row itself is not. Null when the box goes on past the
    /// window, ends within <see cref="MinBoxBelow"/> of the digits (tag boxes reach past the pin's bottom), or
    /// the edge does not run under the text.
    /// </summary>
    private static int? BoxEnd(Frame f, TextLine line)
    {
        var h = line.DigitHeight;
        var gap = Math.Max(2, (int)Math.Round(BoxSampleWidth * h));
        var x0 = Math.Max(0, line.Bounds.X - gap);
        if (MedianColour(f, x0, line.DigitTop, line.Bounds.X - 1, line.DigitTop + h) is not { } box) return null;
        var wy1 = Math.Min(f.Height, line.DigitTop + h + (int)Math.Round(IconWindowBelow * h));
        var tx0 = line.Bounds.X;
        var tx1 = line.Bounds.X + line.Bounds.Width;
        for (var y = line.DigitTop + h; y < wy1; y++)
        {
            if (MedianColour(f, x0, y, line.Bounds.X - 1, y + 1) is { } c && Distance(c, box) < IconSalience) continue;
            if (y - (line.DigitTop + h) < MinBoxBelow * h) return null;
            if (MedianColour(f, tx0, y - 1, tx1, y) is not { } above || Distance(above, box) >= IconSalience) return null;
            // Outside the box from here on, under the gap and the text alike: not a thin frame line inside a
            // same-coloured area (an "ESP" HUD button's border on 045729).
            for (var k = 0; k < Math.Max(3, (int)Math.Round(BoxEdgeDepth * h)); k++)
            {
                if (MedianColour(f, x0, y + k, line.Bounds.X - 1, y + k + 1) is not { } g || Distance(g, box) < IconSalience
                    || MedianColour(f, tx0, y + k, tx1, y + k + 1) is not { } t || Distance(t, box) < IconSalience)
                    return null;
            }
            return y;
        }
        return null;
    }

    /// <param name="boxEnd">Where the tag box ends (exclusive), inside the window: the window ends there, and a part
    /// reaching that edge is inside the box, not background.</param>
    /// <param name="occluded">The window ends at the digits' bottom row (other text runs below them and over the
    /// pin's lower part); the icon may be as short as <see cref="MinOccludedIconHeight"/> but must start at least
    /// <see cref="MinOccludedIconAbove"/> above the digits.</param>
    private static (PixelRect Bounds, bool[,] Mask)? FindIcon(Frame f, TextLine line, bool strip, int? boxEnd, bool occluded = false)
    {
        var h = line.DigitHeight;
        var wx0 = Math.Max(0, line.Bounds.X - (int)Math.Round((strip ? StripIconWindowLeft : IconWindowLeft) * h));
        var wx1 = line.Bounds.X - 1; // exclusive
        var wy0 = Math.Max(0, line.DigitTop - (int)Math.Round(IconWindowAbove * h));
        var wy1 = occluded ? Math.Min(f.Height, line.DigitTop + h)
            : boxEnd ?? Math.Min(f.Height, line.DigitTop + h + (int)Math.Round(IconWindowBelow * h));
        var ww = wx1 - wx0;
        var wh = wy1 - wy0;
        if (ww < MinStripIconWidth * h || wh < MinStripIconHeight * h) return null;
        var boxBottom = boxEnd is not null;

        // The tag box's colour, from the gap between the icon and the text (always inside the box).
        var gap = Math.Max(2, (int)Math.Round(BoxSampleWidth * h));
        var box = MedianColour(f, Math.Max(0, line.Bounds.X - gap), line.DigitTop, line.Bounds.X - 1, line.DigitTop + h);
        if (box is null) return null;

        var salient = new bool[wh, ww];
        for (var y = 0; y < wh; y++)
            for (var x = 0; x < ww; x++)
            {
                var o = ((wy0 + y) * f.Width + wx0 + x) * 4;
                var d = Math.Abs(f.Bgra[o] - box[0]) + Math.Abs(f.Bgra[o + 1] - box[1]) + Math.Abs(f.Bgra[o + 2] - box[2]);
                salient[y, x] = d >= IconSalience && (!strip || IsViolet(f.Bgra[o + 2], f.Bgra[o + 1], f.Bgra[o]));
            }

        // Drop specks, then take the bounding box of what is left.
        int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
        var seen = new bool[wh, ww];
        var stack = new Stack<(int X, int Y)>();
        for (var y = 0; y < wh; y++)
            for (var x = 0; x < ww; x++)
            {
                if (!salient[y, x] || seen[y, x]) continue;
                var part = new List<(int X, int Y)>();
                seen[y, x] = true;
                stack.Push((x, y));
                while (stack.Count > 0)
                {
                    var (px, py) = stack.Pop();
                    part.Add((px, py));
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var nx = px + dx;
                            var ny = py + dy;
                            if (nx < 0 || ny < 0 || nx >= ww || ny >= wh || seen[ny, nx] || !salient[ny, nx]) continue;
                            seen[ny, nx] = true;
                            stack.Push((nx, ny));
                        }
                }
                // Specks are noise; a part touching the window's left, top or bottom edge is background outside
                // the tag box (the icon lies wholly inside the window), e.g. a sky that contrasts with the box.
                // A bottom edge set where the box ends is inside the box.
                if (part.Count < MinIconPart || part.Any(q => q.X == 0 || q.Y == 0 || (!boxBottom && q.Y == wh - 1)))
                {
                    foreach (var (px, py) in part) salient[py, px] = false;
                    continue;
                }
                foreach (var (px, py) in part)
                {
                    l = Math.Min(l, px); r = Math.Max(r, px);
                    t = Math.Min(t, py); b = Math.Max(b, py);
                }
            }
        if (r < 0) return null;
        // Retried with the box's own bottom edge only because the icon touched the background below: it sits on that edge.
        if (boxBottom && b != wh - 1) return null;

        var iw = r - l + 1;
        var ih = b - t + 1;
        var (minH, minW) = strip ? (MinStripIconHeight, MinStripIconWidth) : (MinIconHeight, MinIconWidth);
        if (occluded)
        {
            minH = MinOccludedIconHeight;
            if (line.DigitTop - (wy0 + t) < MinOccludedIconAbove * h) return null;
        }
        if (ih < minH * h || ih > MaxIconHeight * h || iw < minW * h || iw > MaxIconWidth * h) return null;
        if (ww - 1 - r > (strip ? MaxStripIconGap : occluded ? MaxOccludedIconGap : MaxIconGap) * h) return null;

        var mask = new bool[ih, iw];
        for (var y = 0; y < ih; y++)
            for (var x = 0; x < iw; x++)
                mask[y, x] = salient[t + y, l + x];
        return (new PixelRect(wx0 + l, wy0 + t, iw, ih), mask);
    }
}
