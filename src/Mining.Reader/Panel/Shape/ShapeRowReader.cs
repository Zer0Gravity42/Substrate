using System.Globalization;
using System.Text;

namespace Mining.Reader.Panel.Shape;

/// <summary>A figure's format: whole (mass), per cent (resistance), two places (instability, volume).</summary>
public enum FigureFormat { Whole, Percent, TwoPlaces, PercentTwoPlaces }

/// <summary>One figure as the shape reader read it.</summary>
public sealed class ShapeRow
{
    public string Text { get; internal set; } = "";
    /// <summary>The least-matched glyph's placing score.</summary>
    public float Worst { get; internal set; } = -2;
    public float Mean { get; internal set; }
    /// <summary>The least lead of a numeral over the next likeliest.</summary>
    public float Lead { get; internal set; } = 2;
    /// <summary>Every glyph found and the text in the figure's format, sure or not.</summary>
    public bool Placed { get; internal set; }
    /// <summary>Placed, and every numeral clear of the next likeliest.</summary>
    public bool Read { get; internal set; }
    /// <summary>For each numeral, in order, its likeness to 0-9.</summary>
    public List<float[]> Likeness { get; } = [];
    /// <summary>glyph:score/lead for each glyph, for the harness.</summary>
    public string Trace { get; internal set; } = "";
    /// <summary>Why the figure ended where it did.</summary>
    public string Ended { get; internal set; } = "";
    public float Ground { get; internal set; }
    public float Lift { get; internal set; }
    /// <summary>The ink it was read in.</summary>
    public PanelInk Ink { get; internal set; }
    /// <summary>The figure's box in the plane's pixels.</summary>
    public (int X, int Y, int W, int H) Box { get; internal set; }

    public double? Value(FigureFormat format)
    {
        if (!Placed) return null;
        return double.TryParse(Text.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}

/// <summary>
/// Stage 12 (a figure read by shape): a figure read from its left edge and bottom without cutting glyphs
/// apart. Each numeral shape is matched along a band at the panel's size; the first numeral is looked for at the
/// font's first centre, each next one an advance further (a stop advance across a full stop, a per-cent advance to
/// '%'), the best-matching option taken. The shapes place a glyph; its likeness to each of 0-9 names it. The figure
/// ends at '%', after two places, at a glyph much fainter than the others, or at a place nothing matches (a '?').
/// Placed when every glyph matches at least 0.70 and the text has the figure's format; read when also every numeral
/// leads its runner-up by 0.005.
/// </summary>
public sealed class ShapeRowReader
{
    public const float GlyphFloor = 0.45f;
    public const float LeastPlaced = 0.70f;
    public const float LeastLead = 0.005f;

    private readonly NumeralShapes _numerals;
    private readonly NumeralShapes _likeness;
    private readonly PanelFont _font;
    private readonly double _scale;
    private readonly GreyPlane?[] _sized = new GreyPlane?[11];

    /// <param name="softness">How much softer than the numerals' own capture this frame is (<see cref="NumeralShapes.SoftnessFor"/>).</param>
    public ShapeRowReader(NumeralShapes numerals, PanelFont font, double scale, double softness = 0)
    {
        _numerals = numerals;
        _likeness = numerals.Blurred(softness);
        _font = font;
        _scale = scale;
        for (var k = 0; k < 11; k++)
            if (numerals.Shapes[k] is { } s)
                _sized[k] = s.Sized((int)Math.Round(s.Width * scale), (int)Math.Round(s.Height * scale));
    }

    /// <summary>The figure whose left edge is x and whose numerals' bottom is y, in the plane's pixels.</summary>
    public ShapeRow Read(GreyPlane grey, double left, double bottom, FigureFormat format, PanelInk ink)
    {
        var row = new ShapeRow { Ink = ink };
        var s = _scale;
        var f = _font;
        if (_sized[0] is not { } zero || _sized.Take(10).Any(z => z is null)) return row;
        var th = zero.Height;
        var digitH = (int)Math.Round(f.DigitH * s);
        var expectTop = (int)Math.Round(bottom) - digitH - (int)Math.Round(f.Above * s);
        var slackY = Math.Max(2, (int)Math.Round(2 * s));
        var bx = (int)Math.Round(left - 10 * s);
        var by = expectTop - slackY;
        var bw = (int)Math.Round((f.Advance * 9 + 34) * s);
        var bh = th + 2 * slackY;
        // clip the band to the plane
        var bx1 = Math.Min(grey.Width, bx + bw);
        var by1 = Math.Min(grey.Height, by + bh);
        bx = Math.Max(0, bx);
        by = Math.Max(0, by);
        bw = bx1 - bx;
        bh = by1 - by;
        if (bh < th + 1 || bw < zero.Width * 3) return row;

        // For each glyph, its best match over the band's rows at each left edge.
        var columns = new float[11][];
        var tops = new int[11][];
        var maps = new (float[] Map, int Cols, int Rows)[11];
        for (var k = 0; k < 11; k++)
        {
            if (_sized[k] is not { } shape || Ncc.Map(grey, shape, bx, by, bw, bh) is not { } m)
            {
                columns[k] = [];
                tops[k] = [];
                continue;
            }
            maps[k] = (m.Map, m.Cols, m.Rows);
            columns[k] = new float[m.Cols];
            tops[k] = new int[m.Cols];
            Array.Fill(columns[k], -2f);
            for (var y = 0; y < m.Rows; y++)
                for (var x = 0; x < m.Cols; x++)
                    if (m.Map[y * m.Cols + x] > columns[k][x])
                    {
                        columns[k][x] = m.Map[y * m.Cols + x];
                        tops[k][x] = y;
                    }
        }
        var slackX = Math.Max(2, (int)Math.Round(2 * s));

        // glyph k centred near cx (band coordinates): its best score, centre and top-left
        float Match(int k, double cx, int slack, out double centre, out (int X, int Y) at)
        {
            centre = cx;
            at = default;
            if (_sized[k] is not { } shape) return -2f;
            var w = shape.Width;
            var l = (int)Math.Round(cx - w / 2.0);
            var best = -2f;
            for (var dx = -slack; dx <= slack; dx++)
            {
                var x = l + dx;
                if (x < 0 || x >= columns[k].Length) continue;
                if (columns[k][x] > best)
                {
                    best = columns[k][x];
                    centre = x + w / 2.0;
                    at = (x, tops[k][x]);
                }
            }
            return best;
        }

        Option Numeral(double cx, int slack)
        {
            var o = new Option();
            for (var k = 0; k < 10; k++)
            {
                var sc = Match(k, cx, slack, out var c, out var at);
                if (sc > o.Score)
                {
                    o.RunnerUp = o.Score;
                    o.Score = sc;
                    o.Glyph = (char)('0' + k);
                    o.Centre = c;
                    o.At = at;
                    o.Shape = k;
                }
                else if (sc > o.RunnerUp)
                {
                    o.RunnerUp = sc;
                }
            }
            return o;
        }

        // the peak of a shape's map at a place, to a fraction of a pixel (band coordinates)
        (double X, double Y) Finer(Option o)
        {
            var (map, cols, rows) = maps[o.Shape];
            var (x, y) = o.At;
            static double Offset(double before, double peak, double after)
            {
                var curve = before - 2 * peak + after;
                return Math.Abs(curve) < 1e-9 ? 0 : Math.Clamp((before - after) / (2 * curve), -0.5, 0.5);
            }
            double dx = 0, dy = 0;
            if (x > 0 && x + 1 < cols && y >= 0 && y < rows) dx = Offset(map[y * cols + x - 1], map[y * cols + x], map[y * cols + x + 1]);
            if (y > 0 && y + 1 < rows && x >= 0 && x < cols) dy = Offset(map[(y - 1) * cols + x], map[y * cols + x], map[(y + 1) * cols + x]);
            return (x + dx, y + dy);
        }

        var first = left + f.FirstCentre * s - bx;
        var last = first;
        bool stop = false, ended = false;
        int decimals = 0, count = 0;
        float worst = 2f, total = 0f;
        var ground = Median(grey, bx, by, bw, bh);
        var lifts = new List<float>();
        var text = new StringBuilder();
        var trace = new StringBuilder();
        (int X, int Y, int W, int H)? box = null;
        for (var n = 0; n < 9 && !ended; n++)
        {
            var options = new List<Option>();
            if (n == 0)
            {
                options.Add(Numeral(first, slackX + 1));
            }
            else
            {
                // a two-place per cent (a rock-list share) has only its '%' after the second place
                var pctOnly = format == FigureFormat.PercentTwoPlaces && decimals == 2;
                if (!pctOnly) options.Add(Numeral(last + f.Advance * s, slackX));
                if (format is FigureFormat.TwoPlaces or FigureFormat.PercentTwoPlaces && !stop)
                {
                    var o = Numeral(last + f.StopAdvance * s, slackX);
                    o.AfterStop = true;
                    options.Add(o);
                }
                if ((format == FigureFormat.Percent || pctOnly) && _sized[10] is not null)
                {
                    var o = new Option { Glyph = '%', Shape = 10 };
                    o.Score = Match(10, last + f.PctAdvance * s, slackX, out o.Centre, out o.At);
                    options.Add(o);
                }
            }
            var pick = 0;
            for (var i = 1; i < options.Count; i++) if (options[i].Score > options[pick].Score) pick = i;
            var opt = options[pick];
            var wCell = opt.Glyph == '%' ? _sized[10]!.Width : zero.Width;
            var cellX = bx + (int)Math.Round(opt.Centre - wCell / 2.0);
            var cellY = expectTop + (int)Math.Round(f.Above * s);
            var lift = Percentile90(grey, cellX, cellY, wCell, digitH) - ground;
            if (lifts.Count > 0)
            {
                var sorted = lifts.Order().ToList();
                if (lift < sorted[sorted.Count / 2] * 0.55f)
                {
                    row.Ended = "faint";
                    break;
                }
            }
            if (opt.Score < GlyphFloor || (count > 0 && opt.Score < total / count - 0.20f))
            {
                row.Ended = lifts.Count == 0 ? "floor" : "unread";
                if (lifts.Count > 0) text.Append('?');
                break;
            }
            lifts.Add(lift);

            // The shapes placed the glyph; its likeness to the numerals names it.
            var digitLead = 2f;
            var fine = Finer(opt);
            if (opt.Glyph != '%')
            {
                var likeness = new float[10];
                var cell = grey.Resample(bx + fine.X, by + fine.Y, s, NumeralShapes.CellW, NumeralShapes.CellH);
                var d = _likeness.Nearest(cell, likeness, out digitLead);
                if (d >= 0) opt.Glyph = (char)('0' + d);
                row.Likeness.Add(likeness);
                row.Lead = Math.Min(row.Lead, digitLead);
            }
            var rival = opt.RunnerUp;
            for (var i = 0; i < options.Count; i++) if (i != pick) rival = Math.Max(rival, options[i].Score);
            trace.Append(trace.Length == 0 ? "" : " ").Append(opt.AfterStop ? "." : "").Append(opt.Glyph)
                .Append(CultureInfo.InvariantCulture, $"{opt.Score:0.00}/{(opt.Glyph == '%' ? opt.Score - rival : digitLead):0.000}");
            if (opt.AfterStop)
            {
                text.Append('.');
                stop = true;
            }
            text.Append(opt.Glyph);
            worst = Math.Min(worst, opt.Score);
            total += opt.Score;
            count++;
            var gx = bx + (int)Math.Round(opt.Centre - wCell / 2.0);
            box = box is { } b0
                ? (Math.Min(b0.X, gx), b0.Y, Math.Max(b0.X + b0.W, gx + wCell) - Math.Min(b0.X, gx), b0.H)
                : (gx, expectTop, wCell, th);
            last = opt.Centre;
            if (stop && opt.Glyph != '%') decimals++;
            if (opt.Glyph == '%') ended = true;
            if (format == FigureFormat.TwoPlaces && decimals == 2) ended = true;
        }
        row.Text = text.ToString();
        row.Trace = trace.ToString();
        row.Ground = ground;
        if (lifts.Count > 0) row.Lift = lifts.Order().ElementAt(lifts.Count / 2);
        if (box is { } bb) row.Box = bb;
        if (count == 0) return row;
        row.Worst = worst;
        row.Mean = total / count;
        if (worst < LeastPlaced) return row;
        row.Placed = format switch
        {
            FigureFormat.Whole => WholeFormat(row.Text),
            FigureFormat.Percent => PercentFormat(row.Text),
            FigureFormat.PercentTwoPlaces => row.Text.EndsWith('%') && TwoPlacesFormat(row.Text[..^1]),
            _ => TwoPlacesFormat(row.Text),
        };
        row.Read = row.Placed && row.Lead >= LeastLead;
        return row;
    }

    public static bool WholeFormat(string t) => t.Length is > 0 and <= 7 && t.All(char.IsAsciiDigit) && (t.Length == 1 || t[0] != '0');
    public static bool PercentFormat(string t) => t.Length is >= 2 and <= 4 && t[^1] == '%' && t[..^1].All(char.IsAsciiDigit) && (t.Length == 2 || t[0] != '0');
    public static bool TwoPlacesFormat(string t)
    {
        var dot = t.IndexOf('.');
        return dot is >= 1 and <= 4 && t.Length == dot + 3 && t.Remove(dot, 1).All(char.IsAsciiDigit) && (dot == 1 || t[0] != '0');
    }

    private sealed class Option
    {
        public char Glyph;
        public float Score = -2f, RunnerUp = -2f;
        public double Centre;
        public bool AfterStop;
        public (int X, int Y) At;
        public int Shape;
    }

    private static float Median(GreyPlane g, int x, int y, int w, int h)
    {
        var v = Values(g, x, y, w, h);
        if (v.Count == 0) return 0;
        v.Sort();
        return v[v.Count / 2];
    }

    private static float Percentile90(GreyPlane g, int x, int y, int w, int h)
    {
        var v = Values(g, x, y, w, h);
        if (v.Count == 0) return 0;
        v.Sort();
        return v[v.Count * 9 / 10];
    }

    private static List<float> Values(GreyPlane g, int x, int y, int w, int h)
    {
        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(g.Width, x + w);
        var y1 = Math.Min(g.Height, y + h);
        var v = new List<float>(Math.Max(0, (x1 - x0) * (y1 - y0)));
        for (var yy = y0; yy < y1; yy++)
            for (var xx = x0; xx < x1; xx++)
                v.Add(g.Data[yy * g.Width + xx]);
        return v;
    }
}
