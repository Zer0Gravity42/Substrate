using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;

namespace Mining.Reader.Refinery;

/// <summary>
/// Reads the refinery terminal's REFINEMENT CENTER off a frame (screen pixels only).
/// <para>
/// UNVALIDATED. No capture of a refinery terminal exists yet (see docs/refinery-terminal-captures.md). Everything here
/// is built from a written description of the screen, not measured on it: the colours, the bar's size, the panel's height
/// and the regions read are first guesses, and the tests only show the code does what it says on pictures drawn to that
/// description. Do not trust a reading from it until it has been run over real captures and its numbers set from them.
/// </para>
/// <para>
/// What it assumes: each work-order panel stands under a light grey header bar lettered in dark grey, about 0.31 of the
/// screen height wide and 0.0125 of it tall, on a dark ground; just under the bar a coloured band says the panel's state
/// (red while set up, amber while it runs, yellow-green once done). The panel's fields sit below the bar within about
/// 1.3 bar widths. The station's name stands over the bars; the "WORK ORDER DELIVERED" notice near the screen's middle.
/// Pyro's rest-stop terminals are said to dress the panels differently (a hatched coloured block in place of the bar):
/// not handled.
/// </para>
/// <para>
/// Two steps: <see cref="FindBars"/> samples every few pixels and needs no text recognition, so it can run about once a
/// second; <see cref="Read"/> runs text recognition over each panel and parses it by its labels
/// (<see cref="TerminalPanelText"/>). Fields are not yet read from fixed places measured in the bar's width: that is the
/// next step once captures say where they are.
/// </para>
/// </summary>
public sealed class RefineryTerminalReader : IRefineryScreenReader
{
    // All in fractions of the frame height (the game's UI scales with it). First guesses: see the class comment.
    internal const double MinBarWidth = 0.18, MaxBarWidth = 0.50;
    internal const double MinBarHeight = 0.006, MaxBarHeight = 0.03;
    internal const double BandDepth = 0.012;
    // Measured on the first real captures (Levski, 4K, 2026-12-07): the bar is 664 px wide (0.307 of the height, as guessed)
    // and the panel under it 1332 px tall; the station's name stands left of the first bar, a little above it.
    internal const double PanelHeightPerBarWidth = 2.0;
    internal const double StationLeft = 0.95, StationRight = 0.10, StationAbove = 0.20, StationBelow = 0.03;
    internal const double HeaderAbove = 0.12;
    internal const double PyroTitleLeft = 0.9, PyroTitleWidth = 1.8, PyroTitleAbove = 0.45, PyroTitleBelow = 0.2;

    private readonly ITextReader? _text;

    /// <param name="text">Text recognition for the fields; null or unavailable reads bars only (no panels, no notice).</param>
    public RefineryTerminalReader(ITextReader? text) => _text = text;

    public IReadOnlyList<RefineryBar> FindBars(Frame frame)
    {
        try
        {
            return FindBarsCore(frame);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return [];
        }
    }

    public RefineryScreenReading Read(Frame frame, IReadOnlyList<RefineryBar> bars, bool lookForNotice)
    {
        if (_text is not { Available: true } text) return RefineryScreenReading.Empty;
        try
        {
            var panels = new List<RefineryPanelReading>();
            foreach (var bar in bars.OrderBy(b => b.Bar.X))
            {
                var region = Clip(frame, new PixelRect(bar.Bar.X, bar.Bar.Y, bar.Bar.Width, (int)(bar.Bar.Width * PanelHeightPerBarWidth)));
                if (region.Width <= 0 || region.Height <= 0) continue;
                var lines = ReadTall(text, frame, region);
                var table = bar.Kind == RefineryPanelKind.Setup ? lines : RefineryTableReader.Refine(text, frame, bar.Bar, lines);
                var panel = TerminalPanelText.Parse(bar.Kind, table) with { Bar = bar.Bar };
                if (bar.Kind == RefineryPanelKind.Processing && panel.Seconds <= 0 && RefineryTableReader.ReadTime(text, frame, bar.Bar, lines) is > 0 and var seconds)
                    panel = panel with { Seconds = seconds };
                panels.Add(panel);
            }
            var station = bars.Count > 0 ? StationText(frame, bars, text) : "";
            var delivered = lookForNotice && DeliveredNotice(frame, text);
            return new RefineryScreenReading(panels, station, delivered);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return RefineryScreenReading.Empty;
        }
    }

    // ------------------------------------------------------------------ bars

    private static IReadOnlyList<RefineryBar> FindBarsCore(Frame frame)
    {
        var h = frame.Height;
        var w = frame.Width;
        if (h < 200 || w < 200 || frame.Bgra.Length < w * h * 4) return [];
        var step = Math.Max(1, h / 720);
        var found = Candidates(frame, LightGrey, (int)(MinBarWidth * h), (int)(MaxBarWidth * h));

        var bars = new List<RefineryBar>();
        foreach (var c in found)
        {
            var barHeight = c.LastY - c.FirstY + step;
            if (barHeight < MinBarHeight * h || barHeight > MaxBarHeight * h) continue;
            var rect = new PixelRect(c.X0, c.FirstY, c.X1 - c.X0, barHeight);
            if (!DarkAbove(frame, rect, step)) continue;
            var kind = BandKind(frame, rect);
            if (kind == RefineryPanelKind.None) continue;
            bars.Add(new RefineryBar(rect, kind));
        }
        foreach (var pyro in FindPyroPanels(frame, step))
            if (!bars.Any(b => Math.Abs(b.Bar.X - pyro.Bar.X) < pyro.Bar.Width / 2))
                bars.Add(pyro);
        return bars.OrderBy(b => b.Bar.X).ToList();
    }

    // Pyro's terminal (measured on Pyro Gateway at 4K, 2026-12-09): a panel's header is a hatched block in the state's colour
    // (red for setup, amber while it runs, yellow-green once done) over "WORK ORDER n", and its sections stand under dim
    // blue-grey bars about 0.318 of the height wide (setup has three, the others two). The station-profile column's bars are
    // 0.24 wide. Where the player stands tilts and shifts the screen a degree or two, so the bars are found as runs that may
    // drift, and the hatch is read as a mean colour over a generous patch, never from fixed pixels.
    internal const double PyroMinBarWidth = 0.28, PyroMaxBarWidth = 0.36;
    internal const double PyroHatchLeft = 0.0, PyroHatchWidth = 0.16, PyroHatchAbove = 0.07, PyroHatchDepth = 0.055;

    private static IReadOnlyList<RefineryBar> FindPyroPanels(Frame frame, int step)
    {
        var h = frame.Height;
        var tolerance = Math.Max(2, (int)(0.02 * h));
        var bars = new List<PixelRect>();
        foreach (var c in Candidates(frame, DimBlueGrey, (int)(PyroMinBarWidth * h), (int)(PyroMaxBarWidth * h), tolerance))
        {
            var barHeight = c.LastY - c.FirstY + step;
            if (barHeight >= MinBarHeight * h && barHeight <= 0.04 * h)
                bars.Add(new PixelRect(c.X0, c.FirstY, c.X1 - c.X0, barHeight));
        }
        var panels = new List<RefineryBar>();
        // a panel is a stack of two or more such bars in one column; its top bar says where the header is
        foreach (var stack in bars.GroupBy(b => b.X / (2 * tolerance)).Select(g => g.OrderBy(b => b.Y).ToList()))
        {
            var top = stack[0];
            var column = bars.Where(b => Math.Abs(b.X - top.X) <= 2 * tolerance && Math.Abs(b.Width - top.Width) <= 2 * tolerance).OrderBy(b => b.Y).ToList();
            if (column.Count < 2 || column[0] != top || panels.Any(p => Math.Abs(p.Bar.X - top.X) <= 2 * tolerance)) continue;
            var kind = HatchKind(frame, top);
            if (kind != RefineryPanelKind.None) panels.Add(new RefineryBar(top, kind));
        }
        return panels;
    }

    /// <summary>The state in the hatched block over a Pyro panel's top bar: the mean colour of its bright saturated pixels.</summary>
    internal static RefineryPanelKind HatchKind(Frame f, PixelRect topBar)
    {
        var h = f.Height;
        var patch = Clip(f, new PixelRect(topBar.X + (int)(PyroHatchLeft * h), topBar.Y - (int)(PyroHatchAbove * h), (int)(PyroHatchWidth * h), (int)(PyroHatchDepth * h)));
        if (patch.Width <= 0 || patch.Height <= 0) return RefineryPanelKind.None;
        long r = 0, g = 0, b = 0, n = 0, seen = 0;
        for (var y = patch.Y; y < patch.Y + patch.Height; y += 2)
            for (var x = patch.X; x < patch.X + patch.Width; x += 2)
            {
                seen++;
                var i = (y * f.Width + x) * 4;
                int pb = f.Bgra[i], pg = f.Bgra[i + 1], pr = f.Bgra[i + 2];
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                if (max < 110 || max - min < 0.4 * max) continue;
                r += pr; g += pg; b += pb; n++;
            }
        // stripes cover roughly a fifth of the patch; a few stray pixels are not a hatched block
        if (n < 0.05 * seen) return RefineryPanelKind.None;
        return KindOfColour((double)r / n, (double)g / n, (double)b / n);
    }

    /// <summary>Dim blue-grey bar fill (Pyro): measured about (90, 90, 100).</summary>
    internal static bool DimBlueGrey(Frame f, int x, int y)
    {
        var i = (y * f.Width + x) * 4;
        int b = f.Bgra[i], g = f.Bgra[i + 1], r = f.Bgra[i + 2];
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        return max is >= 65 and <= 140 && max - min <= 36 && b >= r - 6;
    }

    /// <summary>Runs of <paramref name="isBar"/> pixels that stand in about the same columns on consecutive sampled rows, as candidates for a bar.</summary>
    private static List<Candidate> Candidates(Frame frame, Func<Frame, int, int, bool> isBar, int minWidth, int maxWidth, int? driftTolerance = null)
    {
        var h = frame.Height;
        var step = Math.Max(1, h / 720);
        var maxGap = Math.Max(2, (int)(0.012 * h)); // the lettering's gaps along the bar
        var tolerance = driftTolerance ?? Math.Max(2, (int)(0.01 * h));

        // Runs along sampled rows.
        var open = new List<Candidate>();
        var found = new List<Candidate>();
        for (var y = 0; y < h; y += step)
        {
            var runs = LightRuns(frame, y, step, maxGap, minWidth, maxWidth, isBar);
            var next = new List<Candidate>();
            foreach (var (x0, x1) in runs)
            {
                var c = open.FirstOrDefault(o => Math.Abs(o.X0 - x0) <= tolerance && Math.Abs(o.X1 - x1) <= tolerance);
                if (c is null) c = new Candidate(x0, x1, y);
                c.LastY = y;
                c.X0 = Math.Min(c.X0, x0);
                c.X1 = Math.Max(c.X1, x1);
                next.Add(c);
            }
            foreach (var gone in open.Where(o => !next.Contains(o) && y - o.LastY > step))
                found.Add(gone);
            open = next.Concat(open.Where(o => !next.Contains(o) && y - o.LastY <= step)).ToList();
        }
        found.AddRange(open);
        return found;
    }

    private sealed class Candidate(int x0, int x1, int firstY)
    {
        public int X0 = x0, X1 = x1;
        public readonly int FirstY = firstY;
        public int LastY = firstY;
    }

    /// <summary>Stretches of light grey along row <paramref name="y"/>, gaps up to <paramref name="maxGap"/> bridged, mostly light.</summary>
    private static List<(int X0, int X1)> LightRuns(Frame f, int y, int step, int maxGap, int minWidth, int maxWidth, Func<Frame, int, int, bool> isBar)
    {
        var runs = new List<(int, int)>();
        int start = -1, lastLight = -1, light = 0, seen = 0;
        void Close()
        {
            if (start < 0) return;
            var width = lastLight - start + 1;
            if (width >= minWidth && width <= maxWidth && light >= 0.55 * seen) runs.Add((start, lastLight + 1));
            start = -1;
            light = seen = 0;
        }
        for (var x = 0; x < f.Width; x += step)
        {
            var isLight = isBar(f, x, y);
            if (isLight)
            {
                if (start >= 0 && x - lastLight > maxGap) Close();
                if (start < 0) start = x;
                lastLight = x;
                light++;
                seen++;
            }
            else if (start >= 0)
            {
                if (x - lastLight > maxGap) Close();
                else seen++;
            }
        }
        Close();
        return runs;
    }

    internal static bool LightGrey(Frame f, int x, int y)
    {
        var i = (y * f.Width + x) * 4;
        int b = f.Bgra[i], g = f.Bgra[i + 1], r = f.Bgra[i + 2];
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        return max is >= 150 and <= 245 && max - min <= 24;
    }

    /// <summary>The ground just over the bar is dark (a bar, not a lit wall).</summary>
    private static bool DarkAbove(Frame f, PixelRect bar, int step)
    {
        var y = bar.Y - 2 * step;
        if (y < 0) return false;
        var (r, g, b) = Mean(f, new PixelRect(bar.X + bar.Width / 5, y, bar.Width * 3 / 5, 1));
        return Math.Max(r, Math.Max(g, b)) < 110;
    }

    /// <summary>What the band under the bar says, by its mean colour's hue. None for grey, dark or blue.</summary>
    internal static RefineryPanelKind BandKind(Frame f, PixelRect bar)
    {
        var depth = Math.Max(3, (int)(BandDepth * f.Height));
        var y = bar.Y + bar.Height + 1;
        if (y + depth > f.Height) return RefineryPanelKind.None;
        var (r, g, b) = Mean(f, new PixelRect(bar.X + bar.Width / 5, y, bar.Width * 3 / 5, depth));
        return KindOfColour(r, g, b);
    }

    internal static RefineryPanelKind KindOfColour(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        if (max < 60 || max - min < 40) return RefineryPanelKind.None;
        var hue = Hue(r, g, b, max, min);
        return hue switch
        {
            < 15 or >= 340 => RefineryPanelKind.Setup,
            < 50 => RefineryPanelKind.Processing,
            >= 55 and < 150 => RefineryPanelKind.Completed,
            _ => RefineryPanelKind.None,
        };
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        var d = max - min;
        double h;
        if (max == r) h = (g - b) / d % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    private static (double R, double G, double B) Mean(Frame f, PixelRect rect)
    {
        long r = 0, g = 0, b = 0, n = 0;
        var c = Clip(f, rect);
        for (var y = c.Y; y < c.Y + c.Height; y++)
            for (var x = c.X; x < c.X + c.Width; x++)
            {
                var i = (y * f.Width + x) * 4;
                b += f.Bgra[i];
                g += f.Bgra[i + 1];
                r += f.Bgra[i + 2];
                n++;
            }
        return n == 0 ? (0, 0, 0) : ((double)r / n, (double)g / n, (double)b / n);
    }

    // ------------------------------------------------------------------ text

    /// <summary>The station's name over the panels: the line that names a known station, else the longest line read there.</summary>
    // The Windows recogniser enlarges what it reads 3 times only while the piece stays under its size limit (about 2600 px). A whole
    // panel (664 x 1332 px at 4K) is over it and was read at 1x: the small table numbers came out wrong (first real captures,
    // 2026-12-07). So a panel is read in slices of this height, overlapping by more than the tallest lettering (the time).
    internal const double SliceHeightPerBarWidth = 0.6, SliceOverlapPerBarWidth = 0.14;

    /// <summary>
    /// The lines of a tall region, read in overlapping slices. A line cut by a slice's inner edge is left to the slice that has
    /// it whole; one seen whole by two slices is taken once.
    /// </summary>
    internal static IReadOnlyList<OcrLine> ReadTall(ITextReader text, Frame frame, PixelRect region)
    {
        var slice = Math.Max(1, (int)(SliceHeightPerBarWidth * region.Width));
        var overlap = Math.Min(slice / 2, (int)(SliceOverlapPerBarWidth * region.Width));
        var bottom = region.Y + region.Height;
        var kept = new List<OcrLine>();
        for (var top = region.Y; ; top += slice - overlap)
        {
            var height = Math.Min(slice, bottom - top);
            var last = top + height >= bottom;
            foreach (var line in text.ReadLines(frame, new PixelRect(region.X, top, region.Width, height), OcrPrep.Panel))
            {
                var b = line.Bounds;
                if (top > region.Y && b.Y <= top) continue; // cut by this slice's top edge: the slice above has it whole
                if (!last && b.Y + b.Height >= top + height) continue; // cut by its bottom edge: the next has it whole
                if (kept.Any(k => Overlaps(k.Bounds, b))) continue; // seen whole in both slices
                kept.Add(line);
            }
            if (last) break;
        }
        return kept;
    }

    private static bool Overlaps(PixelRect a, PixelRect b)
    {
        var w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        var h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return w > 0 && h > 0 && (double)w * h >= 0.5 * Math.Min((double)a.Width * a.Height, (double)b.Width * b.Height);
    }

    private static string StationText(Frame f, IReadOnlyList<RefineryBar> bars, ITextReader text)
    {
        var first = bars.OrderBy(b => b.Bar.X).First().Bar;
        var unit = first.Width;
        var region = Clip(f, new PixelRect(first.X - (int)(StationLeft * unit), first.Y - (int)(StationAbove * unit),
            (int)((StationLeft - StationRight) * unit), (int)((StationAbove - StationBelow) * unit)));
        var lines = region.Width <= 0 || region.Height <= 0
            ? []
            : text.ReadLines(f, region, OcrPrep.Panel).Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
        // Pyro's terminals put the station's name as the big title at the screen's top left, 0.28 to 0.34 of a bar's width over
        // the panel (measured at Pyro Gateway), well above where Levski's header stands; the column beside the panel carries
        // "STATION PROFILE" and "// MATERIAL SPECIALIZATIONS", which are not stations. So that band is read too, wide enough
        // for the longest names, and a line that names a known station wins from either place.
        var title = Clip(f, new PixelRect(first.X - (int)(PyroTitleLeft * unit), first.Y - (int)(PyroTitleAbove * unit),
            (int)(PyroTitleWidth * unit), (int)((PyroTitleAbove - PyroTitleBelow) * unit)));
        var titles = title.Width <= 0 || title.Height <= 0
            ? []
            : text.ReadLines(f, title, OcrPrep.Panel).Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
        return titles.Concat(lines).FirstOrDefault(l => RefineryStations.FromHeader(l).Length > 0)
               ?? lines.OrderByDescending(l => l.Length).FirstOrDefault() ?? "";
    }

    /// <summary>Whether "WORK ORDER DELIVERED" is read near the middle of the screen.</summary>
    private static bool DeliveredNotice(Frame f, ITextReader text)
    {
        var region = Clip(f, new PixelRect(f.Width * 3 / 10, f.Height * 3 / 10, f.Width * 4 / 10, f.Height * 35 / 100));
        return text.ReadLines(f, region, OcrPrep.Panel).Any(l => IsDeliveredText(l.Text));
    }

    internal static bool IsDeliveredText(string? text)
    {
        var key = TerminalText.Key(text);
        var at = key.IndexOf("DELIVERED", StringComparison.Ordinal);
        if (at < 0) return TerminalText.Snap(text, ["WORK ORDER DELIVERED"], 0.2).Length > 0;
        return at >= 5 && TerminalText.Distance(key[(at - 5)..at], "ORDER") <= 1;
    }

    private static PixelRect Clip(Frame f, PixelRect r)
    {
        var x0 = Math.Clamp(r.X, 0, f.Width);
        var y0 = Math.Clamp(r.Y, 0, f.Height);
        var x1 = Math.Clamp(r.X + r.Width, 0, f.Width);
        var y1 = Math.Clamp(r.Y + r.Height, 0, f.Height);
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }
}
