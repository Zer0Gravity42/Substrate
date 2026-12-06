using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Reader.Panel.Shape;

namespace Mining.ReaderEval;

/// <summary>
/// <c>panel-numeralboot &lt;font&gt; &lt;expect folder&gt; &lt;out folder&gt; &lt;frames...&gt; [--columns &lt;folder&gt;] [--skip &lt;stem,stem&gt;]</c>:
/// grows a font's numeral shapes (0-9, '%') from the owner's transcribed frames. Each frame's label column is found
/// (stage 9), its layout (if it writes in <paramref name="font"/>) places each figure (stage 11), and each character of
/// the transcribed mass, resistance, instability and volume is cut at the font's advances, in the darkest channel,
/// brought to size 1 and standardised. Pass 1 averages them per character; pass 2 re-finds each glyph within two units
/// of its place against its own average and averages again. --skip leaves frames out (to test on unseen rocks).
/// </summary>
internal static class PanelNumeralBoot
{
    /// <summary>A glyph whose correlation with its character's average stays under this at its best place is left out.</summary>
    private const double MinLikeness = 0.80;

    public static int Run(string[] args)
    {
        var rest = args.Skip(1).ToList();
        string? Opt(string name)
        {
            var i = rest.IndexOf(name);
            if (i < 0 || i + 1 >= rest.Count) return null;
            var v = rest[i + 1];
            rest.RemoveRange(i, 2);
            return v;
        }
        var columnsFolder = Opt("--columns") ?? Path.Combine(AppContext.BaseDirectory, "models", "panel-columns");
        var skip = (Opt("--skip") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (rest.Count < 4)
        {
            Console.Error.WriteLine("usage: ReaderEval panel-numeralboot <font> <expect folder> <out folder> <frames...> [--columns <folder>] [--skip <stem,stem>]");
            return 2;
        }
        var font = rest[0];
        var expectFolder = rest[1];
        var outFolder = rest[2];
        var files = rest.Skip(3).SelectMany(PanelLabelBoot.Expand).ToList();
        var layouts = PanelLayouts.Default;
        var finder = new LabelColumnFinder(LabelColumnShape.LoadFolder(columnsFolder), layouts);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Every glyph: its frame's darkest ink, its first-guess cell corner, the scale, and the character.
        var glyphs = new List<(GreyPlane Plane, double X, double Y, double S, int K)>();
        foreach (var file in files)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (skip.Contains(stem)) continue;
            if (PanelStages.FindExpect(file, stem, expectFolder, map) is not { } ef) continue;
            var expect = PanelStages.Expected.Parse(File.ReadAllText(ef));
            var frame = PanelLabelBoot.Load(file);
            var c = finder.Search(frame).FirstOrDefault();
            if (c is null) continue;
            var layout = layouts.ByLetter[c.Letter];
            if (c.Score < layout.Bar - layouts.Trial) continue;
            var fontRecord = FontOf(layouts, font);
            if (layout.Font != fontRecord) continue;
            var s = c.Scale;
            var f = layout.Font;
            var x0 = (int)Math.Round(c.X - 40 * s);
            var y0 = (int)Math.Round(c.Y - 60 * s);
            var plane = GreyPlane.FromFrame(frame, PanelInk.Darkest, x0, y0, (int)Math.Round(320 * s), (int)Math.Round(390 * s));
            var (ax, ay) = (c.X - x0, c.Y - y0);
            var before = glyphs.Count;

            void Figure(string? text, double leftUnits, double bottomUnits, bool rightAligned)
            {
                if (string.IsNullOrEmpty(text)) return;
                // centres in units from the figure's first glyph centre
                var centres = new List<(char Ch, double C)>();
                var at = 0.0;
                for (var i = 0; i < text.Length; i++)
                {
                    var ch = text[i];
                    if (ch == '.') continue;
                    if (centres.Count > 0)
                        at += ch == '%' ? f.PctAdvance : i > 0 && text[i - 1] == '.' ? f.StopAdvance : f.Advance;
                    centres.Add((ch, at));
                }
                var origin = rightAligned ? leftUnits - centres[^1].C : leftUnits + f.FirstCentre;
                foreach (var (ch, cu) in centres)
                {
                    var k = NumeralShapes.Glyphs.IndexOf(ch);
                    var w = ch == '%' ? NumeralShapes.PctW : NumeralShapes.CellW;
                    var x = ax + (origin + cu - w / 2.0) * s;
                    var y = ay + (bottomUnits - f.DigitH - f.Above) * s;
                    // centred on its own ink: the brightness-weighted centre of what stands above the ground within
                    // half an advance of the expected centre
                    var cxp = ax + (origin + cu) * s;
                    var half = f.Advance / 2 * s;
                    var (iy0, iy1) = ((int)Math.Round(y + f.Above * s), (int)Math.Round(y + (f.Above + f.DigitH) * s));
                    var (ix0, ix1) = ((int)Math.Round(cxp - half), (int)Math.Round(cxp + half));
                    var values = new List<float>();
                    for (var yy = Math.Max(0, iy0); yy < Math.Min(plane.Height, iy1); yy++)
                        for (var xx = Math.Max(0, ix0); xx < Math.Min(plane.Width, ix1); xx++) values.Add(plane[xx, yy]);
                    if (values.Count > 0 && ch != '%')
                    {
                        values.Sort();
                        var ground = values[values.Count / 4];
                        double sum = 0, mx = 0;
                        for (var yy = Math.Max(0, iy0); yy < Math.Min(plane.Height, iy1); yy++)
                            for (var xx = Math.Max(0, ix0); xx < Math.Min(plane.Width, ix1); xx++)
                            {
                                var v = Math.Max(0, plane[xx, yy] - ground);
                                sum += v;
                                mx += v * (xx + 0.5);
                            }
                        if (sum > 0) x += mx / sum - cxp;
                    }
                    glyphs.Add((plane, x, y, s, k));
                }
            }

            string? Fmt(double? v, string format) => v?.ToString(format, CultureInfo.InvariantCulture);
            var (mx, mb) = layout.Figure(0);
            var (rx, rb) = layout.Figure(1);
            var (ix, ib) = layout.Figure(2);
            Figure(Fmt(expect.Mass, "0"), mx, mb, false);
            Figure(expect.Res is { } res ? Fmt(res, "0") + "%" : null, rx, rb, false);
            Figure(Fmt(expect.Inst, "0.00"), ix, ib, false);
            if (layout.Volume is { } vol && expect.Scu is { } scu && scu > 0) Figure(Fmt(scu, "0.00"), vol.X, vol.Y, true);
            Console.WriteLine($"{Path.GetFileName(file)}: {c.Letter} {c.Score:0.00} x{s:0.000}, {glyphs.Count - before} glyphs");
        }
        if (glyphs.Count == 0)
        {
            Console.Error.WriteLine("no glyphs");
            return 1;
        }

        GreyPlane Cut((GreyPlane Plane, double X, double Y, double S, int K) g, double dx = 0, double dy = 0) =>
            g.Plane.Resample(g.X + dx, g.Y + dy, g.S, g.K == 10 ? NumeralShapes.PctW : NumeralShapes.CellW, NumeralShapes.CellH).Standardised();

        var kept = Enumerable.Repeat(true, glyphs.Count).ToArray();
        GreyPlane?[] Average(Func<int, GreyPlane> cutOf)
        {
            var sums = new float[11][];
            var counts = new int[11];
            for (var i = 0; i < glyphs.Count; i++)
            {
                if (!kept[i]) continue;
                var g = glyphs[i];
                var cut = cutOf(i);
                sums[g.K] ??= new float[cut.Data.Length];
                for (var j = 0; j < cut.Data.Length; j++) sums[g.K][j] += cut.Data[j];
                counts[g.K]++;
            }
            return Enumerable.Range(0, 11).Select(k => counts[k] == 0 ? null
                : new GreyPlane(k == 10 ? NumeralShapes.PctW : NumeralShapes.CellW, NumeralShapes.CellH, sums[k].Select(v => v / counts[k]).ToArray())).ToArray();
        }

        var means = Average(i => Cut(glyphs[i]));
        for (var pass = 2; pass <= 3; pass++)
        {
            var shifts = new (double, double)[glyphs.Count];
            var moved = 0.0;
            for (var i = 0; i < glyphs.Count; i++)
            {
                var g = glyphs[i];
                if (means[g.K] is not { } mean) continue;
                // best offset within two units, quarter-unit steps, by correlation with the character's average
                var best = (-2.0, 0.0, 0.0);
                for (var dy = -2.0; dy <= 2.0; dy += 0.25)
                    for (var dx = -2.0; dx <= 2.0; dx += 0.25)
                    {
                        var cut = Cut(g, dx * g.S, dy * g.S);
                        double dot = 0;
                        for (var j = 0; j < cut.Data.Length; j++) dot += cut.Data[j] * mean.Data[j];
                        dot /= Math.Sqrt(cut.Data.Sum(v => (double)v * v) * mean.Data.Sum(v => (double)v * v)) + 1e-9;
                        if (dot > best.Item1) best = (dot, dx, dy);
                    }
                shifts[i] = (best.Item2 * g.S, best.Item3 * g.S);
                moved += Math.Abs(best.Item2) + Math.Abs(best.Item3);
                // a glyph unlike its own character's average even at its best place was cut at the wrong place (or
                // the transcription is wrong there): left out
                kept[i] = best.Item1 >= MinLikeness;
            }
            means = Average(i => Cut(glyphs[i], shifts[i].Item1, shifts[i].Item2));
            Console.WriteLine($"pass {pass}: mean shift {moved / glyphs.Count:0.00} units, {kept.Count(k => !k)} glyphs left out");
        }
        var counts = Enumerable.Range(0, 11).Select(k => glyphs.Where((g, i) => kept[i] && g.K == k).Count()).ToList();
        var shapes = new NumeralShapes(font, means.Select(m => m is null ? null : Stretch(m)).ToList(), counts);
        Directory.CreateDirectory(outFolder);
        var path = Path.Combine(outFolder, font + ".num");
        shapes.Save(path);
        Console.WriteLine($"saved {path}: " + string.Join(" ", Enumerable.Range(0, 11).Select(k => $"{NumeralShapes.Glyphs[k]}:{counts[k]}")));
        return shapes.Complete ? 0 : 1;
    }

    internal static PanelFont FontOf(PanelLayouts layouts, string font) => font switch
    {
        "prospector" => layouts.ByLetter['Q'].Font,
        "turret" => layouts.ByLetter['W'].Font,
        "golem" => layouts.ByLetter['G'].Font,
        _ => throw new ArgumentException($"unknown font {font}"),
    };

    private static GreyPlane Stretch(GreyPlane p)
    {
        var lo = p.Data.Min();
        var hi = p.Data.Max();
        return new GreyPlane(p.Width, p.Height, p.Data.Select(v => hi - lo < 1e-9 ? 127f : 12 + 230 * (v - lo) / (hi - lo)).ToArray());
    }
}
