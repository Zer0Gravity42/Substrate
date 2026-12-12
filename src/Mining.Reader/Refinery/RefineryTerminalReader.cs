using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;
using Mining.Reader.Ping;

namespace Mining.Reader.Refinery;

/// <summary>
/// Reads the refinery terminal's REFINEMENT CENTER off a frame (screen pixels only).
/// <para>
/// <see cref="FindBars"/> finds each work-order panel by its header: Levski's light grey bar, the state's colour in the
/// band under it, or the rest stops' hatched block at the panel's top left (red set up, orange running, yellow-green done),
/// found by its leaning stripes. Both are looked for in the light of the recordings: the screen's white is measured and the
/// picture scaled so it stands at 248. Every field then sits at a fixed place measured on a 446-px bar (5120x1440) and
/// scaled by the bar's width.
/// </para>
/// <para>
/// <see cref="Read"/> reads with the line model, one line at a time. A panel counts only when its title reads SETUP,
/// PROCESSING or COMPLETED; the material rows are the lines of lettering in the names' column, and a row whose name is no
/// material, or whose quality its ore does not come in, is left out. Figures in loose places (cost, time, yield, capacity)
/// are looked for among the nearest lines of lettering.
/// </para>
/// </summary>
public sealed class RefineryTerminalReader : IRefineryScreenReader
{
    private readonly LinePingReader.LineRead? _read;

    /// <param name="read">The line model's reading of one line; without it <see cref="Read"/> reads nothing.</param>
    public RefineryTerminalReader(LinePingReader.LineRead? read = null) => _read = read;

    /// <summary>Each step's reading, for the tools (null in the app).</summary>
    public Action<string>? Trace { get; set; }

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
        if (_read is null) return RefineryScreenReading.Empty;
        try
        {
            return ReadCore(frame, bars, lookForNotice);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException)
        {
            return RefineryScreenReading.Empty;
        }
    }

    // ------------------------------------------------------------------ light

    private const double RecordedWhite = 248;

    /// <summary>
    /// The table that puts a picture in the light of the recordings: the screen's white (the middle of the brightest
    /// hundredth of what has little colour) scaled to 248, by a gain kept within 0.85-1.8; none when the gain is within
    /// 0.05 of 1 or the white is under 100.
    /// </summary>
    internal static byte[]? LightTable(RefineryImage img, int step)
    {
        var top = new long[256];
        long neutrals = 0;
        for (var y = 0; y < img.H; y += step)
            for (var x = 0; x < img.W; x += step)
            {
                var i = img.Index(x, y);
                int b = img.P[i], g = img.P[i + 1], r = img.P[i + 2];
                int hi = Math.Max(b, Math.Max(g, r)), lo = Math.Min(b, Math.Min(g, r));
                if (hi < 60 || (hi - lo) * 10 > hi * 3) continue;
                top[hi]++;
                neutrals++;
            }
        var gain = 1.0;
        if (neutrals >= 100)
        {
            double white = 248;
            long seen = 0;
            for (var v = 255; v > 0; v--)
            {
                seen += top[v];
                if (seen * 200 >= neutrals)
                {
                    white = v;
                    break;
                }
            }
            if (white >= 100) gain = Math.Clamp(RecordedWhite / white, 0.85, 1.8);
        }
        if (Math.Abs(gain - 1.0) < 0.05) return null;
        var table = new byte[256];
        for (var v = 0; v < 256; v++) table[v] = (byte)Math.Clamp((int)Math.Round(v * gain, MidpointRounding.ToEven), 0, 255);
        return table;
    }

    // ------------------------------------------------------------------ bars

    private static IReadOnlyList<RefineryBar> FindBarsCore(Frame frame)
    {
        var raw = RefineryImage.Of(frame);
        var s = raw.H > 900 ? 0.5 : 1.0;
        var rawSmall = s < 1.0 ? raw.Half() : raw;
        var table = LightTable(rawSmall, 2);
        var full = raw.Map(table);
        var small = rawSmall.Map(table);
        var found = new List<RefineryBar>();
        GreyBars(small, s, found);
        HatchedBlocks(full, small, s, found);
        return found.OrderBy(b => b.Bar.X).ToList();
    }

    /// <summary>The state a band's mean colour says (measured at Levski): dark red set up, amber running, yellow-green done.</summary>
    internal static RefineryPanelKind BandOf(double b, double g, double r)
    {
        if (r >= 50 && r >= g * 1.45 && r >= b * 1.45) return RefineryPanelKind.Setup;
        if (r >= 60 && r >= b * 1.6 && g >= b * 1.5 && r <= g * 1.4) return RefineryPanelKind.Processing;
        if (g >= 60 && g >= r * 0.95 && g >= b * 1.4) return RefineryPanelKind.Completed;
        return RefineryPanelKind.None;
    }

    private struct Open
    {
        public int First0, First1; // where it began (widened by a longer row)
        public int X0, X1;         // the widest of its rows
        public int Y0, Rows;
        public double Cover;
        public bool Matched;
    }

    /// <summary>
    /// Levski's bars: light grey over each work order, lettered in dark grey, the state's band under it (446x18 in 1440
    /// lines). Looked for row by row: a bar is rows on end light over the same long stretch, the lettering's rows light
    /// over most of it.
    /// </summary>
    private static void GreyBars(RefineryImage small, double s, List<RefineryBar> found)
    {
        int w = small.W, h = small.H;
        double H = h;
        var light = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = small.Index(x, y);
                int b = small.P[i], g = small.P[i + 1], r = small.P[i + 2];
                int hi = Math.Max(b, Math.Max(g, r)), lo = Math.Min(b, Math.Min(g, r));
                light[y * w + x] = (byte)(lo > 120 && hi - lo < Math.Max(40, hi / 4) ? 1 : 0);
            }
        var shortest = Math.Max(8, RefineryImage.Round(H * 0.12));
        var open = new List<Open>();
        var prefix = new int[w + 1];
        var stretches = new List<(int X0, int X1)>();

        void Close(Open o)
        {
            int bw = o.X1 - o.X0 + 1, bh = o.Rows;
            if (bh < 2 || bh > H * 0.04 || bw > H * 0.9) return;
            if (bw < bh * 12 || bw > bh * 40) return;
            if (o.Cover / bh < 0.7) return;
            var by0 = o.Y0 + bh + RefineryImage.Round(bh * 0.6);
            var by1 = o.Y0 + bh + RefineryImage.Round(bh * 2.0);
            var bx0 = o.X0 + RefineryImage.Round(bw * 0.38);
            var bx1 = o.X0 + RefineryImage.Round(bw * 0.56);
            if (by1 >= small.H || bx1 <= bx0 || by1 <= by0) return;
            var (mb, mg, mr) = small.Mean(new PixelRect(bx0, by0, bx1 - bx0, by1 - by0));
            var kind = BandOf(mb, mg, mr);
            if (kind == RefineryPanelKind.None) return;
            var bar = new PixelRect(RefineryImage.Round(o.X0 / s), RefineryImage.Round(o.Y0 / s), RefineryImage.Round(bw / s), RefineryImage.Round(bh / s));
            found.Add(new RefineryBar(bar, kind, RefineryTheme.Levski));
        }

        static int Overlap(int a0, int a1, int b0, int b1) => Math.Min(a1, b1) - Math.Max(a0, b0) + 1;

        for (var y = 0; y <= h; y++)
        {
            stretches.Clear();
            if (y < h)
            {
                for (var x = 0; x < w; x++) prefix[x + 1] = prefix[x] + light[y * w + x];
                int start = -1, lastLit = -10;
                for (var x = 0; x <= w; x++)
                {
                    var lit = x < w && light[y * w + x] != 0;
                    if (!lit) continue;
                    if (start < 0 || x - lastLit > 3)
                    {
                        if (start >= 0 && lastLit - start + 1 >= shortest) stretches.Add((start, lastLit));
                        start = x;
                    }
                    lastLit = x;
                }
                if (start >= 0 && lastLit - start + 1 >= shortest) stretches.Add((start, lastLit));
            }
            var used = new bool[stretches.Count];
            var still = new List<Open>();
            foreach (var current in open)
            {
                var o = current;
                o.Matched = false;
                if (y < h)
                {
                    var length = o.First1 - o.First0 + 1;
                    for (var i = 0; i < stretches.Count; i++)
                    {
                        var other = stretches[i].X1 - stretches[i].X0 + 1;
                        var common = Overlap(o.First0, o.First1, stretches[i].X0, stretches[i].X1);
                        var same = Math.Abs(other - length) * 100 <= length * 15 && common * 100 >= Math.Min(length, other) * 80;
                        var longer = other > length && other * 10 <= length * 16 && common * 100 >= length * 80;
                        if (!same && !longer) continue;
                        used[i] = true;
                        o.Matched = true;
                        o.X0 = Math.Min(o.X0, stretches[i].X0);
                        o.X1 = Math.Max(o.X1, stretches[i].X1);
                        if (other > length) (o.First0, o.First1) = stretches[i];
                        break;
                    }
                    var cover = (prefix[o.First1 + 1] - prefix[o.First0]) / (double)(o.First1 - o.First0 + 1);
                    if (o.Matched || cover >= 0.6)
                    {
                        o.Rows++;
                        o.Cover += o.Matched ? Math.Max(cover, 0.9) : cover;
                        still.Add(o);
                        continue;
                    }
                }
                Close(o);
            }
            open = still;
            for (var i = 0; i < stretches.Count; i++)
            {
                if (used[i]) continue;
                var inside = false;
                foreach (var o in open)
                    if (Overlap(o.X0, o.X1, stretches[i].X0, stretches[i].X1) * 2 > stretches[i].X1 - stretches[i].X0 + 1) inside = true;
                if (inside) continue;
                open.Add(new Open { First0 = stretches[i].X0, First1 = stretches[i].X1, X0 = stretches[i].X0, X1 = stretches[i].X1, Y0 = y, Rows = 1, Cover = 1.0, Matched = true });
            }
        }
    }

    /// <summary>How a block is hatched: stripes a row, the dark under the light, the stripes' lean, the light's colour.</summary>
    internal readonly record struct Hatch(double Crossings, double Depth, double Lean, double B, double G, double R);

    internal static Hatch HatchOf(RefineryImage img, PixelRect r)
    {
        if (r.Width < 8 || r.Height < 3) return default;
        var n = r.Width;
        var reach = Math.Max(1, n / 56);
        var v = new int[n];
        var sum = new int[n + 1];
        var off = new double[n];
        var swings = new double[n];
        var above = new bool[n];
        var before = new bool[n];
        double rises = 0, depths = 0, sumB = 0, sumG = 0, sumR = 0, leaning = 0;
        long lit = 0;
        int rows = 0, pairs = 0;
        var havePrevious = false;
        for (var y = 0; y < r.Height; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var i = img.Index(r.X + x, r.Y + y);
                v[x] = Math.Max(img.P[i], Math.Max(img.P[i + 1], img.P[i + 2]));
                sum[x + 1] = sum[x] + v[x];
            }
            var sorted = (int[])v.Clone();
            Array.Sort(sorted);
            int low = sorted[n / 10], high = sorted[n * 9 / 10];
            rows++;
            if (high <= 0) continue;
            depths += (high - low) / (double)high;
            for (var x = 0; x < n; x++)
            {
                int from = Math.Max(0, x - reach), to = Math.Min(n, x + reach + 1);
                off[x] = v[x] - (sum[to] - sum[from]) / (double)(to - from);
                swings[x] = Math.Abs(off[x]);
            }
            Array.Sort(swings);
            var swing = swings[n * 9 / 10];
            if (swing < 4)
            {
                havePrevious = false;
                continue;
            }
            var band = swing / 3;
            var on = off[0] > band;
            for (var x = 0; x < n; x++)
            {
                if (!on && off[x] > band)
                {
                    on = true;
                    if (x > 0) rises++;
                }
                else if (on && off[x] < -band)
                {
                    on = false;
                }
                above[x] = on;
                if (off[x] > band)
                {
                    var i = img.Index(r.X + x, r.Y + y);
                    sumB += img.P[i];
                    sumG += img.P[i + 1];
                    sumR += img.P[i + 2];
                    lit++;
                }
            }
            if (havePrevious)
            {
                int same = 0, moved = 0;
                for (var x = 1; x + 1 < n; x++)
                {
                    if (above[x] == before[x]) same++;
                    if (above[x] == before[x + 1]) moved++;
                }
                leaning += (moved - same) / (double)(n - 2);
                pairs++;
            }
            Array.Copy(above, before, n);
            havePrevious = true;
        }
        if (rows == 0) return default;
        var lean = pairs > 0 ? leaning / pairs : 0;
        return lit > 0
            ? new Hatch(rises / rows, depths / rows, lean, sumB / lit, sumG / lit, sumR / lit)
            : new Hatch(rises / rows, depths / rows, lean, 0, 0, 0);
    }

    /// <summary>A block's colour: 0 red (set up), 1 orange (running), 2 yellow-green (done), -1 none of them.</summary>
    internal static int BlockKind(double b, double g, double r)
    {
        double hi = Math.Max(b, Math.Max(g, r)), lo = Math.Min(b, Math.Min(g, r));
        if (hi < 40 || hi - lo < hi * 0.3) return -1;
        if (b > Math.Max(g, r) * 0.75) return -1;
        if (g >= r * 0.88) return 2;
        if (g >= r * 0.4) return 1;
        return 0;
    }

    /// <summary>A block's edges: where the change across its stripes, over the change along them, falls to half.</summary>
    internal static PixelRect BlockEdges(RefineryImage img, PixelRect rough)
    {
        int mx = Math.Max(4, rough.Width / 2), my = Math.Max(3, rough.Height / 2);
        var window = RefineryImage.Clip(new PixelRect(rough.X - mx, rough.Y - my, rough.Width + 2 * mx, rough.Height + 2 * my), img.W, img.H);
        if (window.Width < 8 || window.Height < 4) return rough;
        var ww = window.Width;
        var v = new int[ww * window.Height];
        for (var y = 0; y < window.Height; y++)
            for (var x = 0; x < ww; x++)
            {
                var i = img.Index(window.X + x, window.Y + y);
                v[y * ww + x] = Math.Max(img.P[i], Math.Max(img.P[i + 1], img.P[i + 2]));
            }
        int r0 = rough.Y - window.Y, r1 = r0 + rough.Height, c0 = rough.X - window.X, c1 = c0 + rough.Width;
        var columns = new double[ww];
        var rowsP = new double[window.Height];
        for (var y = 1; y + 1 < window.Height; y++)
            for (var x = 1; x + 1 < ww; x++)
            {
                var across = Math.Abs(v[(y + 1) * ww + x + 1] - v[(y - 1) * ww + x - 1]);
                var along = Math.Abs(v[(y - 1) * ww + x + 1] - v[(y + 1) * ww + x - 1]);
                double change = Math.Max(0, across - along);
                if (y >= r0 && y < r1) columns[x] += change;
                if (x >= c0 && x < c1) rowsP[y] += change;
            }
        static double[] Evened(double[] profile, int reach)
        {
            var o = new double[profile.Length];
            double sum = 0;
            var count = 0;
            for (var i = 0; i < profile.Length + reach; i++)
            {
                if (i < profile.Length)
                {
                    sum += profile[i];
                    count++;
                }
                if (i - 2 * reach - 1 >= 0)
                {
                    sum -= profile[i - 2 * reach - 1];
                    count--;
                }
                if (i - reach >= 0 && i - reach < o.Length) o[i - reach] = sum / count;
            }
            return o;
        }
        columns = Evened(columns, Math.Max(1, rough.Width / 28));
        rowsP = Evened(rowsP, 1);
        static double Level(double[] profile, int from, int to)
        {
            if (to <= from) return 0;
            var part = profile[from..to];
            Array.Sort(part);
            return part[part.Length / 2];
        }
        var acrossLevel = Level(columns, c0 + rough.Width / 4, c1 - rough.Width / 4);
        var down = Level(rowsP, r0 + rough.Height / 4, r1 - rough.Height / 4);
        if (acrossLevel <= 0 || down <= 0) return rough;
        int left = (c0 + c1) / 2, right = left, topY = (r0 + r1) / 2, bottom = topY;
        while (left > 1 && columns[left - 1] >= acrossLevel / 2) left--;
        while (right < ww - 2 && columns[right + 1] >= acrossLevel / 2) right++;
        while (topY > 0 && rowsP[topY - 1] >= down / 2) topY--;
        while (bottom < window.Height - 1 && rowsP[bottom + 1] >= down / 2) bottom++;
        return new PixelRect(window.X + left, window.Y + topY, right - left + 1, bottom - topY + 1);
    }

    /// <summary>
    /// The rest stops' panels: a hatched block at each one's top left (181x31 in 1440 lines), red, orange or yellow-green
    /// stripes leaning right on near black. Found by its stripes in full size, marked at half size, closed into a block.
    /// </summary>
    private static void HatchedBlocks(RefineryImage full, RefineryImage small, double s, List<RefineryBar> found)
    {
        int sw = small.W, sh = small.H;
        double H = sh;
        var warm = new byte[sw * sh];
        var brightest = new byte[sw * sh];
        for (var y = 0; y < sh; y++)
            for (var x = 0; x < sw; x++)
            {
                var i = small.Index(x, y);
                int b = small.P[i], g = small.P[i + 1], r = small.P[i + 2];
                var rg = Math.Max(r, g);
                var limit = Math.Clamp((int)Math.Round(rg * 0.85, MidpointRounding.ToEven), 0, 255);
                warm[y * sw + x] = (byte)(rg > 50 && b < limit ? 255 : 0);
                brightest[y * sw + x] = (byte)Math.Max(b, rg);
            }
        warm = RefineryImage.Spread(warm, sw, sh, 3, 3, dilate: true);
        var around = RefineryImage.Blur5(brightest, sw, sh);
        var step = RefineryImage.Round(1.0 / s);
        var ink = new byte[full.W * full.H];
        for (var y = 0; y < sh; y++)
        {
            var fy1 = Math.Min(full.H, (y + 1) * step);
            for (var x = 0; x < sw; x++)
            {
                if (warm[y * sw + x] == 0) continue;
                var fx1 = Math.Min(full.W, (x + 1) * step);
                var surround = around[y * sw + x];
                for (var fy = y * step; fy < fy1; fy++)
                    for (var fx = x * step; fx < fx1; fx++)
                    {
                        var i = full.Index(fx, fy);
                        int B = full.P[i], G = full.P[i + 1], R = full.P[i + 2];
                        if (Math.Max(B, Math.Max(G, R)) * 100 < surround * 112) continue;
                        var redGreen = Math.Max(R, G);
                        if (R > 60 && R > 2 * G && 5 * R > 8 * B) ink[fy * full.W + fx] = 1;
                        else if (redGreen > 70 && 100 * G > 42 * R && 10 * R >= 7 * G && 100 * B < 72 * redGreen) ink[fy * full.W + fx] = 2;
                    }
            }
        }
        // A stripe's pixel is one the stripe goes on through, up to the right and down to the left.
        var marks = new[] { new byte[sw * sh], new byte[sw * sh] };
        for (var y = 0; y < sh; y++)
        {
            var fy1 = Math.Min(full.H - 1, (y + 1) * step);
            for (var x = 0; x < sw; x++)
            {
                if (warm[y * sw + x] == 0) continue;
                var fx1 = Math.Min(full.W - 1, (x + 1) * step);
                for (var fy = Math.Max(1, y * step); fy < fy1; fy++)
                    for (var fx = Math.Max(1, x * step); fx < fx1; fx++)
                    {
                        var here = ink[fy * full.W + fx];
                        if (here != 0 && ink[(fy - 1) * full.W + fx + 1] != 0 && ink[(fy + 1) * full.W + fx - 1] != 0)
                            marks[here - 1][y * sw + x] = 255;
                    }
            }
        }
        var brush = Math.Max(5, RefineryImage.Round(H * 0.009)) | 1;
        var closed = new byte[sw * sh];
        foreach (var m in marks)
        {
            if (Array.IndexOf(m, (byte)255) < 0) continue;
            var c = RefineryImage.Close(m, sw, sh, brush, brush);
            for (var i = 0; i < c.Length; i++) closed[i] |= c[i];
        }
        bool BlockShaped(double bw, double bh) =>
            bw >= H * 0.05 && bw <= H * 0.30 && bh >= H * 0.008 && bh <= H * 0.055 && bw >= bh * 4 && bw <= bh * 9;
        foreach (var (x, y, w, h, area) in RefineryImage.Pieces(closed, sw, sh))
        {
            if (w < H * 0.04 || w > H * 0.36 || h < H * 0.006 || h > H * 0.07) continue;
            if (w < h * 2.5 || w > h * 12) continue;
            if (area < 0.4 * w * h) continue;
            var whole = RefineryImage.Clip(new PixelRect(RefineryImage.Round(x / s), RefineryImage.Round(y / s), RefineryImage.Round(w / s), RefineryImage.Round(h / s)), full.W, full.H);
            if (whole.Width * whole.Height <= 0) continue;
            var edges = BlockEdges(full, whole);
            var hatch = HatchOf(full, edges);
            var kind = BlockKind(hatch.B, hatch.G, hatch.R);
            if (!BlockShaped(edges.Width * s, edges.Height * s) && !BlockShaped(edges.Width * s, h)) continue;
            if (hatch.Crossings < 14 || hatch.Crossings > 60 || hatch.Depth < 0.15 || hatch.Lean < 0.02 || kind < 0) continue;
            var marksRight = BlockShaped(w, h) && area >= 0.6 * w * h && Math.Abs(edges.Width - whole.Width) * 10 <= edges.Width;
            var across = marksRight ? whole : edges;
            var tall = RefineryImage.Round(across.Width * 31.0 / 181.0);
            var block = new PixelRect(across.X, edges.Y + edges.Height / 2 - tall / 2, across.Width, tall);
            var k = block.Width / 181.0;
            var bar = new PixelRect(RefineryImage.Round(block.X - 8 * k), block.Y, RefineryImage.Round(446 * k), block.Height);
            var state = kind == 0 ? RefineryPanelKind.Setup : kind == 1 ? RefineryPanelKind.Processing : RefineryPanelKind.Completed;
            found.Add(new RefineryBar(bar, state, RefineryTheme.Pyro));
        }
    }

    // ------------------------------------------------------------------ fields

    // Where everything stands under a work order's bar, in the pixels of a 446-px bar (5120x1440), from its top left.
    private const double RefBarWidth = 446.0;

    private readonly record struct Box(double X0, double Y0, double X1, double Y1);

    private static readonly Box SetupOrder = new(352, 26, 440, 52);
    private static readonly Box SetupManifest = new(40, 134, 200, 164);
    private static readonly Box SetupToRefine = new(258, 134, 420, 164);
    private static readonly Box SetupMethod = new(4, 232, 300, 266);
    private static readonly Box SetupRows = new(28, 340, 210, 686);
    private const double SetupNameX0 = 28, SetupNameX1 = 200;
    private const double SetupQualityX0 = 192, SetupQualityX1 = 252;
    private const double SetupQtyX0 = 256, SetupQtyX1 = 314;
    private const double SetupYieldX0 = 318, SetupYieldX1 = 378;
    private static readonly Box SetupCost = new(170, 686, 398, 728);
    private static readonly Box SetupTime = new(190, 758, 446, 806);
    private static readonly Box PyroOrder = new(104, 36, 176, 62);
    private static readonly Box LevskiTitle = new(8, 24, 230, 54);
    private static readonly Box PyroTitle = new(200, -6, 450, 38);
    private static readonly Box PyroCost = new(170, 664, 398, 704);
    private static readonly Box PyroTime = new(190, 736, 446, 778);
    private static readonly Box ProcOrder = new(352, 26, 440, 52);
    private static readonly Box ProcRows = new(38, 126, 210, 520);
    private const double ProcNameX0 = 38, ProcNameX1 = 200;
    private const double ProcQualityX0 = 214, ProcQualityX1 = 272;
    private const double ProcYieldX0 = 274, ProcYieldX1 = 330;
    private const double ProcTodoX0 = 332, ProcTodoX1 = 388;
    private const double ProcDoneX0 = 390, ProcDoneX1 = 446;
    private static readonly Box ProcYield = new(190, 526, 386, 572);
    private const double DoneQualityX0 = 262, DoneQualityX1 = 318;
    private const double DoneYieldX0 = 346, DoneYieldX1 = 404;
    private static readonly Box ProcTime = new(190, 628, 446, 680);
    private static readonly Box StationName = new(-372, -80, 262, -34);
    private static readonly Box LevskiWorkload = new(-380, 325, -150, 380);
    private static readonly Box LevskiCapacity = new(-335, 438, -165, 476);
    private static readonly Box PyroWorkload = new(-375, 300, -50, 362);
    private static readonly Box PyroCapacity = new(-240, 372, -30, 405);

    private sealed class Look(RefineryImage img, Frame lit, LinePingReader.LineRead read, Action<string>? trace)
    {
        public RefineryImage Img { get; } = img;

        public string Text(PixelRect where, string what)
        {
            if (where.Width < 4 || where.Height < 4) return "";
            var text = read(lit, where).Text;
            trace?.Invoke($"{what} at {where.X},{where.Y} {where.Width}x{where.Height}: '{text}'");
            return text;
        }

        public PixelRect Place(RefineryBar bar, Box b)
        {
            var k = bar.Bar.Width / RefBarWidth;
            return RefineryImage.Clip(new PixelRect(RefineryImage.Round(bar.Bar.X + b.X0 * k), RefineryImage.Round(bar.Bar.Y + b.Y0 * k),
                RefineryImage.Round((b.X1 - b.X0) * k), RefineryImage.Round((b.Y1 - b.Y0) * k)), Img.W, Img.H);
        }

        /// <summary>
        /// Where lettering stands out of a patch: its middle is the ground, its brightest few pixels (0.3%, 6 to 30) the
        /// letters, and ink what stands more than nine twentieths of the way up; 256 for a patch with no lettering.
        /// </summary>
        public static int InkLevel(byte[] grey)
        {
            var hist = new long[256];
            foreach (var v in grey) hist[v]++;
            long total = grey.Length;
            var ground = 0;
            long seen = 0;
            for (var v = 0; v < 256; v++)
            {
                seen += hist[v];
                if (seen * 2 <= total) ground = v + 1;
            }
            var few = Math.Clamp(total * 3 / 1000, 6L, 30L);
            var letters = 255;
            for (long brighter = 0; letters > 0; letters--)
            {
                brighter += hist[letters];
                if (brighter >= few) break;
            }
            return letters - ground < 40 ? 256 : ground + (letters - ground) * 9 / 20;
        }

        /// <summary>The lines of lettering in a column: runs of rows with ink in them.</summary>
        public List<(int Top, int Bottom)> TextRows(PixelRect column, double k)
        {
            var rows = new List<(int, int)>();
            if (column.Width < 4 || column.Height < 4) return rows;
            var grey = Img.Grey(column);
            var level = InkLevel(grey);
            var minRun = Math.Max(3, RefineryImage.Round(6 * k));
            var minInk = Math.Max(2, RefineryImage.Round(column.Width * 0.02));
            var start = -1;
            for (var y = 0; y <= column.Height; y++)
            {
                var lit = false;
                if (y < column.Height)
                {
                    var n = 0;
                    for (var x = 0; x < column.Width; x++)
                        if (grey[y * column.Width + x] >= level) n++;
                    lit = n >= minInk;
                }
                if (lit && start < 0) start = y;
                if (!lit && start >= 0)
                {
                    if (y - start >= minRun) rows.Add((column.Y + start, column.Y + y));
                    start = -1;
                }
            }
            return rows;
        }

        /// <summary>A cell narrowed to its lettering, with a little room round it; empty when there is none.</summary>
        public PixelRect InkBox(PixelRect where)
        {
            if (where.Width < 4 || where.Height < 4) return new PixelRect(0, 0, 0, 0);
            var grey = Img.Grey(where);
            var level = InkLevel(grey);
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, n = 0;
            for (var y = 0; y < where.Height; y++)
                for (var x = 0; x < where.Width; x++)
                    if (grey[y * where.Width + x] >= level)
                    {
                        n++;
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y);
                        y1 = Math.Max(y1, y);
                    }
            if (n < 3) return new PixelRect(0, 0, 0, 0);
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
            int mx = Math.Max(3, bh / 2), my = Math.Max(2, bh / 4);
            return RefineryImage.Clip(new PixelRect(where.X + x0 - mx, where.Y + y0 - my, bw + 2 * mx, bh + 2 * my), Img.W, Img.H);
        }

        public PixelRect Cell(RefineryBar bar, double x0, double x1, int top, int bottom, double k)
        {
            var pad = RefineryImage.Round(5 * k);
            return RefineryImage.Clip(new PixelRect(RefineryImage.Round(bar.Bar.X + x0 * k), top - pad, RefineryImage.Round((x1 - x0) * k), bottom - top + 2 * pad), Img.W, Img.H);
        }

        /// <summary>A figure on a line of its own near where the layout puts it: up to three lines tried, nearest first.</summary>
        public double FigureNear(RefineryBar bar, Box expected, string what, Func<string, double> parse)
        {
            var k = bar.Bar.Width / RefBarWidth;
            const double slack = 34;
            var area = Place(bar, new Box(expected.X0, expected.Y0 - slack, expected.X1, expected.Y1 + slack));
            var centre = bar.Bar.Y + (expected.Y0 + expected.Y1) / 2 * k;
            var tries = 0;
            foreach (var (top, bottom) in TextRows(area, k).OrderBy(r => Math.Abs((r.Top + r.Bottom) / 2.0 - centre)))
            {
                if (bottom - top > 50 * k) continue;
                if (++tries > 3) break;
                var pad = RefineryImage.Round(4 * k);
                var line = RefineryImage.Clip(new PixelRect(area.X, top - pad, area.Width, bottom - top + 2 * pad), Img.W, Img.H);
                var value = parse(Text(InkBox(line), what));
                if (value >= 0) return value;
            }
            return -1;
        }

        /// <summary>The workload's sentence: its lines read from the top until one names the workload.</summary>
        public int WorkloadNear(RefineryBar bar, Box expected)
        {
            var k = bar.Bar.Width / RefBarWidth;
            var area = Place(bar, new Box(expected.X0, expected.Y0 - 20, expected.X1, expected.Y1 + 20));
            var all = "";
            var lines = 0;
            foreach (var (top, bottom) in TextRows(area, k))
            {
                if (bottom - top > 40 * k) continue;
                if (++lines > 5) break;
                var pad = RefineryImage.Round(3 * k);
                var line = RefineryImage.Clip(new PixelRect(area.X, top - pad, area.Width, bottom - top + 2 * pad), Img.W, Img.H);
                var ink = InkBox(line);
                if (ink.Width < 4 || ink.Height < 4) continue;
                all += Text(ink, "workload") + " ";
                var found = TerminalParse.WorkloadIn(all);
                if (found >= 0) return found;
            }
            return -1;
        }
    }

    private static double AmountWithCents(string text) => text.Contains('.') ? TerminalParse.ParseAmount(text) : -1;

    private RefineryScreenReading ReadCore(Frame frame, IReadOnlyList<RefineryBar> bars, bool lookForNotice)
    {
        var raw = RefineryImage.Of(frame);
        var img = raw.Map(LightTable(raw, raw.H > 900 ? 4 : 2));
        var look = new Look(img, img.AsFrame(), _read!, Trace);
        var panels = new List<RefineryPanelReading>();
        RefineryBar? first = null;
        foreach (var bar in bars)
        {
            var k = bar.Bar.Width / RefBarWidth;
            var pyro = bar.Theme == RefineryTheme.Pyro;
            // The title, not the colour, says what the panel is; a bar with none is no work order.
            var title = TerminalParse.Letters(look.Text(look.Place(bar, pyro ? PyroTitle : LevskiTitle), "title"));
            RefineryPanelKind kind;
            if (title.Contains("SETUP", StringComparison.Ordinal) || TerminalParse.EditDistance(title, "SETUP") <= 1) kind = RefineryPanelKind.Setup;
            else if (title.Contains("PROCESSING", StringComparison.Ordinal) || TerminalParse.EditDistance(title, "PROCESSING") <= 2) kind = RefineryPanelKind.Processing;
            else if (title.Contains("COMPLETE", StringComparison.Ordinal) || TerminalParse.EditDistance(title, "COMPLETED") <= 2) kind = RefineryPanelKind.Completed;
            else continue;
            var setup = kind == RefineryPanelKind.Setup;
            var done = kind == RefineryPanelKind.Completed;
            var order = TerminalParse.ParseCount(look.Text(look.InkBox(look.Place(bar, pyro ? PyroOrder : setup ? SetupOrder : ProcOrder)), "order"));
            int manifest = -1, toRefine = -1, seconds = -1;
            double cost = -1, yieldSoFar = -1;
            string method = "", methodText = "";
            if (setup)
            {
                manifest = TerminalParse.ParseCount(look.Text(look.Place(bar, SetupManifest), "manifest"));
                toRefine = TerminalParse.ParseCount(look.Text(look.Place(bar, SetupToRefine), "to refine"));
                methodText = look.Text(look.Place(bar, SetupMethod), "method");
                method = TerminalParse.MethodIn(methodText);
                cost = look.FigureNear(bar, pyro ? PyroCost : SetupCost, "cost", AmountWithCents);
                seconds = (int)look.FigureNear(bar, pyro ? PyroTime : SetupTime, "time", t => TerminalParse.ParseTime(t));
            }
            else if (done)
            {
                yieldSoFar = TerminalParse.ParseAmount(look.Text(look.Place(bar, ProcYield), "yield"));
            }
            else
            {
                yieldSoFar = look.FigureNear(bar, ProcYield, "yield so far", AmountWithCents);
                seconds = (int)look.FigureNear(bar, ProcTime, "remaining", t => TerminalParse.ParseTime(t));
            }
            var rows = new List<RefineryRowReading>();
            foreach (var (top, bottom) in look.TextRows(look.Place(bar, setup ? SetupRows : ProcRows), k))
            {
                PixelRect At(double x0, double x1) => look.Cell(bar, x0, x1, top, bottom, k);
                int Figure(double x0, double x1, string what) => TerminalParse.ParseCount(look.Text(look.InkBox(At(x0, x1)), what));
                var text = look.Text(setup ? At(SetupNameX0, SetupNameX1) : At(ProcNameX0, ProcNameX1), "name");
                var material = TerminalParse.MaterialIn(text, out var inert);
                // A line that names no material is none of the table's (a warning or notice laid over the list).
                if (material.Length == 0) continue;
                var quality = setup ? Figure(SetupQualityX0, SetupQualityX1, "quality")
                    : done ? Figure(DoneQualityX0, DoneQualityX1, "quality")
                    : Figure(ProcQualityX0, ProcQualityX1, "quality");
                // Salvage has no quality: SETUP prints 0, PROCESSING leaves the column empty.
                if (!inert && quality < 0 && TerminalParse.IsSalvage(material)) quality = 0;
                // A quality its ore does not come in is a misreading.
                if (!inert && quality >= 0 && !TerminalParse.QualityFits(material, quality)) continue;
                RefineryRowReading row;
                if (setup)
                    row = new RefineryRowReading(material, quality, Figure(SetupQtyX0, SetupQtyX1, "qty"), Figure(SetupYieldX0, SetupYieldX1, "yield"));
                else if (done)
                    row = new RefineryRowReading(material, quality, -1, Figure(DoneYieldX0, DoneYieldX1, "yield"));
                else
                    row = new RefineryRowReading(material, quality, -1, Figure(ProcYieldX0, ProcYieldX1, "yield"),
                        Figure(ProcTodoX0, ProcTodoX1, "todo"), Figure(ProcDoneX0, ProcDoneX1, "done"));
                rows.Add(row with { Text = text });
            }
            panels.Add(new RefineryPanelReading(kind, order, method, cost, seconds, yieldSoFar, rows)
            {
                Bar = bar.Bar,
                Manifest = manifest,
                ToRefine = toRefine,
                MethodText = methodText,
            });
            if (first is null || bar.Bar.X < first.Bar.X) first = bar;
        }
        var station = "";
        int capacity = -1, workload = -1;
        // The station's name and workload, measured from the first panel read: a bar no title was read under may be anything.
        if (first is not null)
        {
            station = look.Text(look.InkBox(look.Place(first, StationName)), "station");
            var pyroFirst = first.Theme == RefineryTheme.Pyro;
            capacity = (int)look.FigureNear(first, pyroFirst ? PyroCapacity : LevskiCapacity, "capacity", t => TerminalParse.ParsePercent(t));
            workload = look.WorkloadNear(first, pyroFirst ? PyroWorkload : LevskiWorkload);
        }
        var delivered = lookForNotice && DeliveredNotice(raw);
        return new RefineryScreenReading(panels, station, delivered) { Capacity = capacity, Workload = workload };
    }

    /// <summary>
    /// "WORK ORDER DELIVERED", the notice after COLLECT: green lettering anywhere on the screen. At half size the letters
    /// run together into lines about a quarter of the picture's height long; the two largest are read.
    /// </summary>
    private bool DeliveredNotice(RefineryImage raw)
    {
        var s = raw.H > 900 ? 0.5 : 1.0;
        var rawSmall = s < 1.0 ? raw.Half() : raw;
        var table = LightTable(rawSmall, 2);
        var full = raw.Map(table);
        var small = rawSmall.Map(table);
        int w = small.W, h = small.H;
        double H = h;
        var mask = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = small.Index(x, y);
                int b = small.P[i], g = small.P[i + 1], r = small.P[i + 2];
                mask[y * w + x] = (byte)(g > 120 && g > r * 1.2 && g > b * 1.7 ? 255 : 0);
            }
        var join = Math.Max(3, RefineryImage.Round(H * 0.012));
        var heights = RefineryImage.Pieces(mask, w, h).Where(p => p.H >= 3 && p.W <= p.H * 2).Select(p => p.H).ToList();
        if (heights.Count >= 5)
        {
            heights.Sort();
            join = Math.Clamp(RefineryImage.Round(heights[heights.Count / 2] * 1.2), 3, 60);
        }
        mask = RefineryImage.Close(mask, w, h, join, 3);
        var lines = RefineryImage.Pieces(mask, w, h)
            .Where(p => !(p.W < H * 0.09 || p.W > H * 0.8 || p.H < H * 0.005 || p.H > H * 0.08 || p.W < p.H * 7))
            .OrderByDescending(p => p.W * p.H)
            .Take(2);
        var frame = full.AsFrame();
        foreach (var r in lines)
        {
            var pad = RefineryImage.Round(r.H * 0.5);
            var where = RefineryImage.Clip(new PixelRect(RefineryImage.Round(r.X / s) - pad, RefineryImage.Round(r.Y / s) - pad,
                RefineryImage.Round(r.W / s) + 2 * pad, RefineryImage.Round(r.H / s) + 2 * pad), full.W, full.H);
            if (where.Width < 4 || where.Height < 4) continue;
            var said = _read!(frame, where).Text;
            Trace?.Invoke($"notice? {where.X},{where.Y} {where.Width}x{where.Height} '{said}'");
            if (IsDeliveredText(said)) return true;
        }
        return false;
    }

    /// <summary>Whether the text read is the "WORK ORDER DELIVERED" notice.</summary>
    internal static bool IsDeliveredText(string? text)
    {
        var said = TerminalParse.Letters(text);
        return said.Contains("DELIVERED", StringComparison.Ordinal) || TerminalParse.EditDistance(said, "WORKORDERDELIVERED") <= 3;
    }
}
