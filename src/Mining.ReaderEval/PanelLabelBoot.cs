using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Reader;
using Mining.Reader.Frames;
using Mining.Reader.Panel.Shape;

namespace Mining.ReaderEval;

/// <summary>
/// <c>panel-labelboot &lt;letter&gt; &lt;seed.png&gt; &lt;x&gt; &lt;y&gt; &lt;scale&gt; &lt;w&gt; &lt;h&gt; &lt;out folder&gt; &lt;frames...&gt; [--min 0.80] [--passes 2]</c>:
/// grows a label-column shape from the owner's frames: the seed is cut from one frame at
/// the anchor (x, y: the labels' left edge and the MASS label's top, frame pixels) and scale (pixels per unit), w x h
/// units, starting the inset before the anchor; then, per pass, the shape is searched in every frame at its layout's
/// sizes, each frame scoring at least --min is cut at the size and place found, brought to size 1, standardised and
/// averaged, and the average (stretched to 12-242) seeds the next pass. Frames are normalised to 2160 lines first.
/// </summary>
internal static class PanelLabelBoot
{
    public static int Run(string[] args)
    {
        if (args.Length < 10)
        {
            Console.Error.WriteLine("usage: ReaderEval panel-labelboot <letter> <seed.png> <x> <y> <scale> <w> <h> <out folder> <frames...> [--min 0.80] [--passes 2]");
            return 2;
        }
        var letter = args[1][0];
        var inv = CultureInfo.InvariantCulture;
        double D(string s) => double.Parse(s, inv);
        var (ax, ay, s0) = (D(args[3]), D(args[4]), D(args[5]));
        var (w, h) = (int.Parse(args[6], inv), int.Parse(args[7], inv));
        var outFolder = args[8];
        var rest = args.Skip(9).ToList();
        var min = Option(rest, "--min", 0.80);
        var passes = (int)Option(rest, "--passes", 2);
        var files = rest.SelectMany(Expand).ToList();

        var layouts = PanelLayouts.Default;
        var layout = layouts.ByLetter[letter];
        var inset = layouts.Inset;

        var seedFrame = Load(args[2]);
        var seedPlane = GreyPlane.FromFrame(seedFrame, layout.Ink, 0, 0, seedFrame.Width, seedFrame.Height);
        var shape = new LabelColumnShape(letter, Stretch(seedPlane.Resample(ax - inset * s0, ay - inset * s0, s0, w, h).Standardised()), 1);

        var frames = files.Select(f => (Name: Path.GetFileName(f), Frame: Load(f))).ToList();
        for (var pass = 1; pass <= passes; pass++)
        {
            var finder = new LabelColumnFinder([shape], layouts);
            var sum = new float[w * h];
            var used = 0;
            foreach (var (name, frame) in frames)
            {
                var c = finder.Search(frame).FirstOrDefault();
                if (c is null) continue;
                var keep = c.Score >= min;
                Console.WriteLine($"pass {pass} {name}: {c.Score:0.000} at {c.X:0.0},{c.Y:0.0} x{c.Scale:0.000}{(keep ? "" : "  (left out)")}");
                if (!keep) continue;
                var plane = GreyPlane.FromFrame(frame, layout.Ink, 0, 0, frame.Width, frame.Height);
                var cut = plane.Resample(c.X - inset * c.Scale, c.Y - inset * c.Scale, c.Scale, w, h).Standardised();
                for (var i = 0; i < sum.Length; i++) sum[i] += cut.Data[i];
                used++;
            }
            if (used == 0)
            {
                Console.Error.WriteLine("no frame matched the seed");
                return 1;
            }
            for (var i = 0; i < sum.Length; i++) sum[i] /= used;
            shape = new LabelColumnShape(letter, Stretch(new GreyPlane(w, h, sum)), used);
            Console.WriteLine($"pass {pass}: {used} frames averaged");
        }
        Directory.CreateDirectory(outFolder);
        var path = Path.Combine(outFolder, $"{letter}.col");
        shape.Save(path);
        Console.WriteLine($"saved {path} ({w} x {h} units, {shape.Frames} frames)");
        return 0;
    }

    /// <summary>
    /// <c>panel-wordboot &lt;layout letter&gt; &lt;C|U&gt; &lt;seed.png&gt; &lt;out folder&gt; &lt;frames...&gt; [--min 0.70] [--passes 2]</c>: grows the shape
    /// of a pinning word (C: COMP. / COMPOSITION, U: SCU) for a layout, cut around its centre (panel-layouts.json) at
    /// each frame's label column, re-found within the pin's own window against the average, averaged. Saved as
    /// &lt;layout&gt;-&lt;word&gt;.col beside the label columns.
    /// </summary>
    public static int RunWord(string[] args)
    {
        if (args.Length < 6)
        {
            Console.Error.WriteLine("usage: ReaderEval panel-wordboot <layout letter> <C|U> <seed.png> <out folder> <frames...> [--min 0.70] [--passes 2]");
            return 2;
        }
        var letter = args[1][0];
        var word = args[2][0];
        var outFolder = args[4];
        var rest = args.Skip(5).ToList();
        var min = Option(rest, "--min", 0.70);
        var passes = (int)Option(rest, "--passes", 2);
        var layouts = PanelLayouts.Default;
        var layout = layouts.ByLetter[letter];
        if ((word == 'C' ? layout.Comp : layout.Scu) is not { } centre)
        {
            Console.Error.WriteLine($"layout {letter} has no place for word {word}");
            return 2;
        }
        var (w, h) = word == 'C' ? ((int)Math.Round(PinWords.CompWidth(letter)), 18) : (34, 18);
        var ink = PinWords.InkOf(layout, word);
        var finder = new LabelColumnFinder(LabelColumnShape.LoadFolder(outFolder).Where(c => c.Letter == letter).ToList(), layouts);
        var frames = new[] { args[3] }.Concat(rest.SelectMany(Expand)).Distinct().Select(f => (Name: Path.GetFileName(f), Frame: Load(f))).ToList();

        // each frame: its column, its ink plane, and the word's first-guess corner
        var cuts = new List<(string Name, GreyPlane Plane, double X, double Y, double S)>();
        foreach (var (name, frame) in frames)
        {
            var c = finder.Search(frame).FirstOrDefault();
            if (c is null || c.Score < layout.Bar - layouts.Trial) continue;
            var plane = GreyPlane.FromFrame(frame, ink, 0, 0, frame.Width, frame.Height);
            cuts.Add((name, plane, c.X + (centre.X - w / 2.0) * c.Scale, c.Y + (centre.Y - h / 2.0) * c.Scale, c.Scale));
        }
        var seed = cuts[0];
        var mean = seed.Plane.Resample(seed.X, seed.Y, seed.S, w, h).Standardised();
        for (var pass = 1; pass <= passes; pass++)
        {
            var sum = new float[w * h];
            var used = 0;
            foreach (var (name, plane, x, y, s) in cuts)
            {
                var templ = mean.Sized((int)Math.Round(w * s), (int)Math.Round(h * s));
                var slack = Math.Max(4, (int)Math.Round(0.07 * 190 * s));
                if (Ncc.Peak(plane, templ, (int)Math.Round(x) - slack, (int)Math.Round(y) - slack, templ.Width + 2 * slack, templ.Height + 2 * slack) is not { } p) continue;
                var keep = p.Score >= min;
                Console.WriteLine($"pass {pass} {name}: {p.Score:0.000} off {(p.X - x) / s:0.0},{(p.Y - y) / s:0.0} units{(keep ? "" : "  (left out)")}");
                if (!keep) continue;
                var cut = plane.Resample(p.X, p.Y, s, w, h).Standardised();
                for (var i = 0; i < sum.Length; i++) sum[i] += cut.Data[i];
                used++;
            }
            if (used == 0) return 1;
            mean = new GreyPlane(w, h, sum.Select(v => v / used).ToArray());
            Console.WriteLine($"pass {pass}: {used} frames");
        }
        var path = Path.Combine(outFolder, $"{letter}-{word}.col");
        new LabelColumnShape(word, Stretch(mean), cuts.Count).Save(path);
        Console.WriteLine($"saved {path} ({w} x {h} units)");
        return 0;
    }

    /// <summary>The frame at the reference height and how much it was enlarged to get there.</summary>
    internal static (Frame Frame, double Factor) LoadScaled(string path)
    {
        var raw = FrameLoader.FromPng(path);
        if (raw.Height == FrameNormalizer.ReferenceHeight) return (raw, 1);
        var n = FrameNormalizer.ToReference(raw, raw.Height);
        return (n.Frame, n.Factor);
    }

    internal static Frame Load(string path)
    {
        var raw = FrameLoader.FromPng(path);
        return raw.Height == FrameNormalizer.ReferenceHeight ? raw : FrameNormalizer.ToReference(raw, raw.Height).Frame;
    }

    internal static IEnumerable<string> Expand(string pattern)
    {
        if (Directory.Exists(pattern)) return Directory.EnumerateFiles(pattern, "*.png").Order(StringComparer.Ordinal);
        var dir = Path.GetDirectoryName(pattern);
        var file = Path.GetFileName(pattern);
        if (string.IsNullOrEmpty(dir)) dir = ".";
        return file.Contains('*') || file.Contains('?')
            ? Directory.EnumerateFiles(dir, file).Order(StringComparer.Ordinal)
            : [pattern];
    }

    private static double Option(List<string> rest, string name, double fallback)
    {
        var i = rest.IndexOf(name);
        if (i < 0 || i + 1 >= rest.Count) return fallback;
        var v = double.Parse(rest[i + 1], CultureInfo.InvariantCulture);
        rest.RemoveRange(i, 2);
        return v;
    }

    /// <summary>Stretched to 12-242, as the shapes are kept.</summary>
    private static GreyPlane Stretch(GreyPlane p)
    {
        var lo = p.Data.Min();
        var hi = p.Data.Max();
        var o = new GreyPlane(p.Width, p.Height);
        for (var i = 0; i < p.Data.Length; i++) o.Data[i] = hi - lo < 1e-9 ? 127 : 12 + 230 * (p.Data[i] - lo) / (hi - lo);
        return o;
    }
}
