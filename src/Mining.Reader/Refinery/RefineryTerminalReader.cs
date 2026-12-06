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
    internal const double PanelHeightPerBarWidth = 1.3;
    internal const double HeaderAbove = 0.12;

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
                var lines = text.ReadLines(frame, region, OcrPrep.Panel);
                panels.Add(TerminalPanelText.Parse(bar.Kind, lines) with { Bar = bar.Bar });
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
        var minWidth = (int)(MinBarWidth * h);
        var maxWidth = (int)(MaxBarWidth * h);
        var maxGap = Math.Max(2, (int)(0.012 * h)); // the lettering's gaps along the bar
        var tolerance = Math.Max(2, (int)(0.01 * h));

        // Runs of light grey along sampled rows.
        var open = new List<Candidate>();
        var found = new List<Candidate>();
        for (var y = 0; y < h; y += step)
        {
            var runs = LightRuns(frame, y, step, maxGap, minWidth, maxWidth);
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
        return bars.OrderBy(b => b.Bar.X).ToList();
    }

    private sealed class Candidate(int x0, int x1, int firstY)
    {
        public int X0 = x0, X1 = x1;
        public readonly int FirstY = firstY;
        public int LastY = firstY;
    }

    /// <summary>Stretches of light grey along row <paramref name="y"/>, gaps up to <paramref name="maxGap"/> bridged, mostly light.</summary>
    private static List<(int X0, int X1)> LightRuns(Frame f, int y, int step, int maxGap, int minWidth, int maxWidth)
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
            var isLight = LightGrey(f, x, y);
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
    private static string StationText(Frame f, IReadOnlyList<RefineryBar> bars, ITextReader text)
    {
        var x0 = bars.Min(b => b.Bar.X);
        var x1 = bars.Max(b => b.Bar.X + b.Bar.Width);
        var top = bars.Min(b => b.Bar.Y);
        var above = (int)(HeaderAbove * f.Height);
        var region = Clip(f, new PixelRect(x0, top - above, x1 - x0, above - (int)(0.005 * f.Height)));
        if (region.Width <= 0 || region.Height <= 0) return "";
        var lines = text.ReadLines(f, region, OcrPrep.Panel).Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
        return lines.FirstOrDefault(l => RefineryStations.FromHeader(l).Length > 0)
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
