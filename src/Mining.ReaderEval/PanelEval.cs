using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Panel;
using Mining.Reader.Templates;

namespace Mining.ReaderEval;

/// <summary>Panel harvesting, per-panel detail and the leave-one-panel-out check for ReaderEval.</summary>
internal static class PanelEval
{
    public const string LabelSuffix = ".panel.txt";

    /// <summary>The labelled panel beside a labels file: the frame normalised to the reference height.</summary>
    public static PanelHarvester.Labelled LoadLabelled(string labelsPath)
    {
        var png = labelsPath[..^LabelSuffix.Length] + ".png";
        var json = labelsPath[..^LabelSuffix.Length] + ".expected.json";
        var frame = FrameLoader.FromPng(png);
        var height = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? frame.Height : frame.Height;
        return new PanelHarvester.Labelled(Path.GetFileName(png), FrameNormalizer.ToReference(frame, height).Frame, PanelHarvester.LoadLabels(labelsPath));
    }

    /// <summary>harvest-panel: harvests every given labels file into one set and saves it, replacing the folder's templates.</summary>
    public static int Harvest(IReadOnlyList<string> labelFiles, string folder)
    {
        foreach (var file in labelFiles)
        {
            if (file.EndsWith(LabelSuffix, StringComparison.OrdinalIgnoreCase) && File.Exists(file)) continue;
            Console.Error.WriteLine($"not a {LabelSuffix} file: {file}");
            return 2;
        }
        var log = new List<string>();
        TemplateSet set;
        try
        {
            set = PanelHarvester.Harvest(labelFiles.Select(LoadLabelled).ToList(), log, lenient: Environment.GetEnvironmentVariable("HARVEST_LENIENT") == "1");
        }
        catch (PanelHarvestException e)
        {
            foreach (var line in log) Console.WriteLine(line);
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine($"nothing saved to {folder}");            return 3;
        }
        foreach (var line in log) Console.WriteLine(line);
        set.Save(folder);
        Console.WriteLine($"saved {set.Templates.Count} panel templates to {folder}");
        Console.WriteLine($"trained: {string.Join(" ", set.TrainedNames.Order(StringComparer.Ordinal))}");
        var probe = new TemplatePanelReader(set);
        Console.WriteLine(probe.IncompleteWarning ?? "digits, '.' and '%' all trained");
        Console.WriteLine($"names refused for untrained letters: {probe.UnsafeNames.Count}");
        var clashes = new PanelMatcher(set).Clashes(0.95);
        Console.WriteLine($"template clashes (different characters scoring 0.95 or more against each other): {clashes.Count}");
        foreach (var (a, b, s) in clashes.OrderByDescending(c => c.Score).Take(40))
            Console.WriteLine($"  {set.Templates[a].Name} #{a} ~ {set.Templates[b].Name} #{b}: {s:0.000}");
        if (Environment.GetEnvironmentVariable("SHOW_CLASHES") is not null)
            foreach (var (a, b, _) in clashes.Take(6))
            {
                var pa = set.Templates[a].Pixels;
                var pb = set.Templates[b].Pixels;
                for (var r = 0; r < Math.Max(pa.GetLength(0), pb.GetLength(0)); r++)
                    Console.WriteLine("    " + Row(pa, r) + "   " + Row(pb, r));
                Console.WriteLine();
            }
        return 0;
    }

    /// <summary>
    /// panel-margins: for every labelled glyph on lines that pair one to one with their labels, its own
    /// character's best score less the best score of any other character, per character: with the
    /// folder's templates (self-trained when they came from these panels), then with each panel held out.
    /// </summary>
    public static int Margins(IReadOnlyList<string> labelFiles, string folder)
    {
        var labelled = labelFiles.Select(LoadLabelled).ToList();
        var saved = TemplateSet.Load(folder);
        PrintMargins($"templates from {folder} (self-trained if harvested from these panels)", labelled, _ => saved);
        if (labelled.Count > 1)
            PrintMargins("each panel held out (templates harvested from the others)", labelled,
                i => PanelHarvester.Harvest(labelled.Where((_, j) => j != i)));
        return 0;
    }

    /// <summary>
    /// panel-synth: builds the font-synthesised panel set (timed, cold) and scores it on every labelled glyph of lines
    /// that pair one to one with their labels: top-1 correct, at the reading floor, and a confident read (floor and
    /// margin) of the true or of another character. Then the same with the union of the synthetic set and
    /// <paramref name="harvestedFolders"/>.
    /// </summary>
    public static int Synth(IReadOnlyList<string> labelFiles, string fonts, string? harvestedFolders)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var synth = FontGlyphSynth.Panel(fonts, TemplatePanelReader.SyntheticCharacters()); // first call: a cold build
        sw.Stop();
        Console.WriteLine($"synthetic panel set: {synth.Templates.Count} templates, {synth.TrainedNames.Count} characters, cold build {sw.ElapsedMilliseconds} ms");
        foreach (var g in synth.Templates.GroupBy(t => t.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.Write($"{g.Key}:{g.Count()} ");
        Console.WriteLine();
        var labelled = labelFiles.Select(LoadLabelled).ToList();
        ScoreGlyphs("synthetic only", labelled, synth);
        if (harvestedFolders is not null)
        {
            var union = new TemplateSet();
            foreach (var t in synth.Templates) union.Add(t);
            foreach (var folder in harvestedFolders.Split(';', StringSplitOptions.RemoveEmptyEntries))
                foreach (var t in TemplateSet.Load(folder).Templates) union.Add(t);
            ScoreGlyphs("synthetic + harvested", labelled, union);
        }
        return 0;
    }

    /// <summary>
    /// panel-time: each labelled panel's frame (normalised to the reference height) read <paramref name="runs"/> times after
    /// one warm-up read; per panel the median and worst, then over all reads.
    /// </summary>
    public static int Time(IReadOnlyList<string> labelFiles, TemplatePanelReader reader, int runs)
    {
        var all = new List<double>();
        foreach (var p in labelFiles.Select(LoadLabelled))
        {
            reader.Read(p.Frame);
            var ms = new List<double>();
            for (var i = 0; i < runs; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                reader.Read(p.Frame);
                ms.Add(sw.Elapsed.TotalMilliseconds);
            }
            ms.Sort();
            all.AddRange(ms);
            Console.WriteLine($"  {p.Name} ({p.Frame.Width}x{p.Frame.Height}): median {ms[ms.Count / 2]:0} ms, worst {ms[^1]:0} ms");
        }
        all.Sort();
        Console.WriteLine($"  all: median {all[all.Count / 2]:0} ms, worst {all[^1]:0} ms over {all.Count} reads");
        return 0;
    }

    /// <summary>Diagnostics (PANEL_OCR_DUMP=folder): saves every image handed to OCR as a PNG and prints the lines read.</summary>
    internal sealed class DumpingReader(Mining.Core.Reading.ITextReader inner, string folder) : Mining.Core.Reading.ITextReader
    {
        private int _n;
        public bool Available => inner.Available;
        public string? Warning => inner.Warning;

        public IReadOnlyList<Mining.Core.Reading.OcrLine> ReadLines(Frame f, PixelRect region, Mining.Core.Reading.OcrPrep prep)
        {
            var lines = inner.ReadLines(f, region, prep);
            var path = Path.Combine(folder, $"ocr-{_n++:000}.png");
            using var bmp = new System.Drawing.Bitmap(f.Width, f.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, f.Width, f.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            for (var r = 0; r < f.Height; r++)
                System.Runtime.InteropServices.Marshal.Copy(f.Bgra, r * f.Width * 4, data.Scan0 + r * data.Stride, f.Width * 4);
            bmp.UnlockBits(data);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"  [{Path.GetFileName(path)}] " + string.Join(" | ", lines.Select(l => $"{l.Text}@{l.Bounds.Y}")));
            return lines;
        }
    }

    /// <summary>Diagnostics: stretches the stacked image horizontally by <paramref name="sx"/> (nearest column) and/or thickens bright ink by one column before OCR; bounds map back in y only (all the stacker uses).</summary>
    internal sealed class ReshapingReader(Mining.Core.Reading.ITextReader inner, double sx, bool bolder) : Mining.Core.Reading.ITextReader
    {
        public bool Available => inner.Available;
        public string? Warning => inner.Warning;

        public IReadOnlyList<Mining.Core.Reading.OcrLine> ReadLines(Frame f, PixelRect region, Mining.Core.Reading.OcrPrep prep)
        {
            var w = (int)Math.Round(f.Width * sx);
            var bgra = new byte[w * f.Height * 4];
            for (var y = 0; y < f.Height; y++)
                for (var x = 0; x < w; x++)
                {
                    var src = Math.Min(f.Width - 1, (int)(x / sx));
                    var o = (y * w + x) * 4;
                    Array.Copy(f.Bgra, (y * f.Width + src) * 4, bgra, o, 4);
                    if (bolder && src > 0)
                        for (var c = 0; c < 3; c++)
                            bgra[o + c] = Math.Max(bgra[o + c], f.Bgra[(y * f.Width + src - 1) * 4 + c]);
                }
            return inner.ReadLines(new Frame(w, f.Height, bgra), new PixelRect(0, 0, w, f.Height), prep);
        }
    }

    /// <summary>One labelled value of a panel line: its kind, the line, the geometric field and the label's text.</summary>
    private sealed record FieldTruth(string Kind, int Line, string Label);

    /// <summary>
    /// The labelled values of a panel (from its .panel.txt): mass, resistance, instability, SCU, and per row percent, name
    /// and quality. Line indices are into the layout's lines (header excluded).
    /// </summary>
    private static List<FieldTruth> Truths(IReadOnlyList<string> labels)
    {
        var truths = new List<FieldTruth>();
        var afterComposition = false;
        for (var k = 1; k < labels.Count; k++)
        {
            var label = labels[k].Trim();
            if (label is "-" or "") continue;
            var tokens = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = k - 1;
            if (tokens[0] is "MASS:" or "RESISTANCE:" or "INSTABILITY:")
            {
                if (tokens.Length > 1) truths.Add(new(tokens[0].TrimEnd(':').ToLowerInvariant(), line, tokens[1]));
            }
            else if (tokens[0] == "COMPOSITION")
            {
                afterComposition = true;
                if (tokens.Length > 1) truths.Add(new("scu", line, tokens[1]));
            }
            else if (afterComposition && tokens.Length >= 3 && tokens[0].EndsWith('%'))
            {
                truths.Add(new("percent", line, tokens[0]));
                truths.Add(new("name", line, string.Join(" ", tokens[1..^1])));
                truths.Add(new("quality", line, tokens[^1]));
            }
        }
        return truths;
    }

    /// <summary>
    /// panel-fields: per labelled panel and value (mass, SCU, resistance, instability, row percent, name, quality), what the
    /// templates read, what OCR read on the value's own field and whether each says the label; for several OCR preparations
    /// (the OCR diagnosis). Values are taken as the two-reader reader takes them.
    /// </summary>
    public static int Fields(IReadOnlyList<string> labelFiles, TemplateSet set, Mining.Core.Reading.ITextReader ocr, bool detail,
        IPanelTextSource? lineModel = null)
    {
        var variants = new (string Name, IPanelTextSource Source)[]
        {
            ("Task 5 preset (one stacked call, no repeat)", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1 }),
            ("separate calls", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Separate = true }),
            ("invert", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Invert = true }),
            ("gap 2", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Gap = 2 }),
            ("enlarge 1.5", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Enlarge = 1.5 }),
            ("enlarge 2", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Enlarge = 2 }),
            ("invert enlarge 2", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Invert = true, Enlarge = 2 }),
            ("tag prep", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 1, Prep = Mining.Core.Reading.OcrPrep.Tag }),
            ("wider 1.3", new OcrPanelText(new ReshapingReader(ocr, 1.3, false)) { InkFloor = 0, Repeat = 1 }),
            ("bolder", new OcrPanelText(new ReshapingReader(ocr, 1.0, true)) { InkFloor = 0, Repeat = 1 }),
            ("repeat 2 all", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 2, RepeatBelow = double.PositiveInfinity }),
            ("repeat 3 all", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 3, RepeatBelow = double.PositiveInfinity }),
            ("repeat 2 below 4", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 2, RepeatBelow = 4 }),
            ("repeat 2 below 6", new OcrPanelText(ocr) { InkFloor = 0 }),
            ("repeat 2 below 8", new OcrPanelText(ocr) { InkFloor = 0, Repeat = 2, RepeatBelow = 8 }),
            ("repeat 2 below 6 gap 2", new OcrPanelText(ocr) { InkFloor = 0, Gap = 2 }),
            ("repeat 2 below 6 enlarge 2", new OcrPanelText(ocr) { InkFloor = 0, Enlarge = 2 }),
            ("repeat 2 below 6 wider 1.3", new OcrPanelText(new ReshapingReader(ocr, 1.3, false)) { InkFloor = 0 }),
            ("repeat 2 below 6 bolder", new OcrPanelText(new ReshapingReader(ocr, 1.0, true)) { InkFloor = 0 }),
            ("repeat 2 below 6 ink floor 48", new OcrPanelText(ocr) { InkFloor = 48 }),
            ("repeat 2 below 6 ink floor 96", new OcrPanelText(ocr) { InkFloor = 96 }),
            ("repeat 2 below 6 ink floor 120", new OcrPanelText(ocr) { InkFloor = 120 }),
            ("repeat 2 below 6 ink floor 140", new OcrPanelText(ocr) { InkFloor = 140 }),
            ("repeat 2 below 6 ink floor 160", new OcrPanelText(ocr) { InkFloor = 160 }),
            ("repeat 2 below 6 ink floor 190", new OcrPanelText(ocr) { InkFloor = 190 }),
            ("ink floor 140 (no repeat)", new OcrPanelText(ocr) { Repeat = 1, InkFloor = 140 }),
            ("new preset (repeat 2 below 6, ink floor 128)", new OcrPanelText(ocr)),
        };
        if (lineModel is not null) variants = [("line model", lineModel), .. variants];
        var matcher = new PanelMatcher(set);
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Default);
        var panels = labelFiles.Select(LoadLabelled).ToList();
        var only = Environment.GetEnvironmentVariable("PANEL_FIELDS_VARIANT");
        foreach (var (variantName, source) in variants)
        {
            if (only is not null && !variantName.StartsWith(only, StringComparison.Ordinal)) continue;
            var counts = new SortedDictionary<string, int[]>(StringComparer.Ordinal); // kind -> [n, tEq, t?, tWrong, oEmpty, oAgree, oWrong, both]
            var ms = new List<long>();
            Console.WriteLine($"== OCR: {variantName} ==");
            foreach (var p in panels)
            {
                var layouts = PanelLocator.Find(PanelLocator.Analyse(p.Frame), TemplatePanelReader.SearchMinScale * TemplatePanelReader.ReferenceCapHeight,
                    TemplatePanelReader.SearchMaxScale * TemplatePanelReader.ReferenceCapHeight);
                if (layouts.Count == 0)
                {
                    Console.WriteLine($"  {p.Name}: 0 panels");
                    continue;
                }
                // As the reader does: the panel whose header reads "SCAN RESULTS" (HUD art can make a false candidate first).
                var layout = layouts.FirstOrDefault(l => new PanelText(matcher, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin)
                    .Read(l.Header).Compact == TemplatePanelReader.HeaderText) ?? layouts[0];
                var scale = layout.GlyphHeight / TemplatePanelReader.ReferenceCapHeight;
                var margin = scale is >= 0.9 and <= 1.1 ? TemplatePanelReader.AmbiguityMargin : Mining.Reader.Ping.TemplatePingReader.LadderAmbiguityMargin;
                var floorOverride = Environment.GetEnvironmentVariable("PF_FLOOR") is { } pf ? double.Parse(pf, CultureInfo.InvariantCulture) : TemplatePanelReader.ConfidenceFloor;
                if (Environment.GetEnvironmentVariable("PF_MARGIN") is { } pm) margin = double.Parse(pm, CultureInfo.InvariantCulture);
                var text = new PanelText(matcher, floorOverride, margin);
                var reads = layout.Lines.Select(text.Read).ToList();
                var fields = Environment.GetEnvironmentVariable("PF_COLOUR") == "1"
                    ? layout.Lines.Select(l => ColourFields.Of(p.Frame, l, layout.Bounds.X, layout.Bounds.X + layout.Bounds.Width - 1)).ToList()
                    : layout.Lines.Select(TemplatePanelReader.GeometricFields).ToList();
                var items = new List<PanelOcrItem>();
                for (var i = 0; i < layout.Lines.Count; i++)
                    foreach (var (x0, x1) in fields[i])
                        items.Add(new PanelOcrItem(new PixelRect(x0, layout.Lines[i].Bounds.Y, x1 - x0 + 1, layout.Lines[i].Bounds.Height)));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var texts = source.Read(p.Frame, items);
                ms.Add(sw.ElapsedMilliseconds);
                var ocrFields = new List<string[]>();
                var k = 0;
                for (var i = 0; i < layout.Lines.Count; i++)
                {
                    ocrFields.Add(texts.Skip(k).Take(fields[i].Count).ToArray());
                    k += fields[i].Count;
                }

                string TemplateField(int line, int fi) =>
                    string.Concat(reads[line].Chars.Where(c => c.Pixels.Min(q => q.X) >= fields[line][fi].X0 && c.Pixels.Min(q => q.X) <= fields[line][fi].X1).Select(c => c.Char));

                if (detail)
                    for (var li = 0; li < reads.Count; li++)
                        Console.WriteLine($"  {p.Name} line {li} glyphs: " + string.Join(" ", reads[li].Chars.Select(c =>
                            $"{c.Char}{c.Score:0.00}" + (c.RunnerUp is null ? "" : $"/{c.RunnerUp}{c.Lead:0.00}"))));

                foreach (var t in Truths(p.Labels))
                {
                    if (t.Line >= layout.Lines.Count) continue;
                    var of = ocrFields[t.Line];
                    string tpl, said;
                    string? ocrWhy;
                    bool tOk;
                    switch (t.Kind)
                    {
                        case "percent":
                        {
                            var f0 = of.Length > 0 ? of[0] : "";
                            var tokens = f0.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                            said = tokens.Length > 0 ? tokens[0] : "";
                            var full = fields[t.Line].Count > 0 ? TemplateField(t.Line, 0) : "";
                            tpl = full.Contains('%') ? full[..(full.IndexOf('%') + 1)] : full;
                            ocrWhy = TemplatePanelReader.Disagreement(t.Label, said, "");
                            tOk = tpl == t.Label;
                            break;
                        }
                        case "quality":
                            said = of.Length > 1 ? of[^1] : "";
                            tpl = fields[t.Line].Count > 1 ? TemplateField(t.Line, fields[t.Line].Count - 1) : "";
                            ocrWhy = TemplatePanelReader.Disagreement(t.Label, said, "");
                            tOk = tpl == t.Label;
                            break;
                        case "name":
                        {
                            var f0 = of.Length > 0 ? of[0] : "";
                            var tokens = f0.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                            var ocrName = string.Join(" ", tokens.Skip(1).Concat(of.Skip(1).Take(Math.Max(0, of.Length - 2))));
                            var matched = PanelNames.Match(ocrName, vocabulary, out _);
                            said = ocrName;
                            var full = fields[t.Line].Count > 0 ? string.Concat(Enumerable.Range(0, fields[t.Line].Count - 1).Select(fi => TemplateField(t.Line, fi))) : "";
                            tpl = full.Contains('%') ? full[(full.IndexOf('%') + 1)..] : full;
                            ocrWhy = ocrName.Length == 0 ? TemplatePanelReader.OcrEmpty : matched is not null && PanelNames.Compact(matched) == PanelNames.Compact(t.Label) ? null : TemplatePanelReader.ReadersDisagree;
                            tOk = tpl == PanelNames.Compact(t.Label);
                            break;
                        }
                        default:
                            said = of.Length > 1 ? of[1] : "";
                            tpl = fields[t.Line].Count > 1 ? TemplateField(t.Line, 1) : "";
                            if (t.Kind == "scu" && tpl.EndsWith("SCU", StringComparison.Ordinal)) tpl = tpl[..^3];
                            ocrWhy = TemplatePanelReader.Disagreement(t.Label.TrimEnd('%') + (t.Label.EndsWith('%') ? "%" : ""), said, t.Kind == "scu" ? "SCU" : "");
                            tOk = tpl == t.Label;
                            break;
                    }
                    if (!counts.TryGetValue(t.Kind, out var c)) counts[t.Kind] = c = new int[9];
                    c[0]++;
                    if (tOk) c[1]++;
                    else if (tpl.Contains('?') || tpl.Length == 0) c[2]++;
                    else c[3]++;
                    if (ocrWhy == TemplatePanelReader.OcrEmpty) c[4]++;
                    else if (ocrWhy is null) c[5]++;
                    else c[6]++;
                    if (tOk && ocrWhy is null) c[7]++;
                    // Not applied by the reader (it maps only 'ø', 'S' and 'B', Task 6c): how many OCR misreads are only its
                    // upper-case 'Ø' (U+00D8) for the HUD font's slashed zero.
                    if (t.Kind != "name" && ocrWhy == TemplatePanelReader.ReadersDisagree
                        && TemplatePanelReader.Disagreement(t.Label, said.Replace('Ø', '0'), t.Kind == "scu" ? "SCU" : "") is null) c[8]++;
                    if (detail)
                        Console.WriteLine($"  {p.Name} {t.Kind,-11} label '{t.Label}'  templates '{tpl}'{(tOk ? "" : tpl.Contains('?') || tpl.Length == 0 ? " (?)" : " (WRONG)")}  OCR '{said}' {(ocrWhy is null ? "agrees" : ocrWhy == TemplatePanelReader.OcrEmpty ? "(empty)" : "(WRONG)")}");
                }
            }
            Console.WriteLine($"  {"field",-11} {"n",3}  templates: = / ? / wrong   OCR: empty / = / wrong (of which only Ø for 0)   both =");
            foreach (var (kind, c) in counts)
                Console.WriteLine($"  {kind,-11} {c[0],3}  {c[1],12} / {c[2],2} / {c[3],2}   {c[4],10} / {c[5],2} / {c[6],2} ({c[8]})   {c[7],5}");
            var tot = counts.Values.Aggregate(new int[9], (a, c) => a.Zip(c, (x, y) => x + y).ToArray());
            Console.WriteLine($"  {"all",-11} {tot[0],3}  {tot[1],12} / {tot[2],2} / {tot[3],2}   {tot[4],10} / {tot[5],2} / {tot[6],2} ({tot[8]})   {tot[7],5}   OCR ms per panel median {ms.Order().ElementAt(ms.Count / 2)} max {ms.Max()}");
        }
        return 0;
    }

    private static void ScoreGlyphs(string title, IReadOnlyList<PanelHarvester.Labelled> panels, TemplateSet set)
    {
        var matcher = new PanelMatcher(set);
        Console.WriteLine($"== {title} ({set.Templates.Count} templates) ==");
        foreach (var ship in panels.GroupBy(p => p.Name.StartsWith("snip-", StringComparison.Ordinal) ? "argo" : "hyun"))
        {
            int total = 0, top1 = 0, floor = 0, confident = 0, confidentWrong = 0;
            var misses = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in ship)
            {
                var layouts = PanelLocator.Find(PanelLocator.Analyse(p.Frame), TemplatePanelReader.SearchMinScale * TemplatePanelReader.ReferenceCapHeight,
                    TemplatePanelReader.SearchMaxScale * TemplatePanelReader.ReferenceCapHeight);
                if (layouts.Count != 1) continue;
                var lines = new[] { layouts[0].Header }.Concat(layouts[0].Lines).ToList();
                for (var k = 0; k < Math.Min(lines.Count, p.Labels.Count); k++)
                {
                    var label = p.Labels[k].Trim();
                    if (label is "-" or "" || PanelText.PairOneToOne(lines[k], label) is not { } pairs) continue;
                    foreach (var (ch, piece) in pairs)
                    {
                        var best = matcher.Best(piece.Cell, out var score, out var runnerUp);
                        if (Environment.GetEnvironmentVariable("PANEL_SYNTH_SCORES") is not null && (char.IsAsciiDigit(ch) || ch is '.' or '%'))
                        {
                            Console.WriteLine($"    {p.Name} line {k + 1} '{ch}': best '{best?.Name}' {score:0.000} lead {score - runnerUp:0.000}, own {matcher.ScoreFor(piece.Cell, ch.ToString()):0.000}");
                            var own = set.Templates.Where(t => t.Name == ch.ToString()).MaxBy(t =>
                            {
                                var one = new TemplateSet();
                                one.Add(t);
                                return new PanelMatcher(one).ScoreFor(piece.Cell, t.Name);
                            });
                            if (own is not null)
                                for (var r = 0; r < Math.Max(piece.Cell.GetLength(0), own.Pixels.GetLength(0)); r++)
                                    Console.WriteLine("      " + Row(piece.Cell, r) + "   " + Row(own.Pixels, r));
                        }
                        total++;
                        var ok = best?.Name == ch.ToString();
                        if (ok) top1++;
                        else
                        {
                            var key = $"{ch}->{best?.Name}";
                            misses[key] = misses.GetValueOrDefault(key) + 1;
                        }
                        if (ok && score >= TemplatePanelReader.ConfidenceFloor) floor++;
                        if (score >= TemplatePanelReader.ConfidenceFloor && score - runnerUp >= TemplatePanelReader.AmbiguityMargin)
                        {
                            if (ok) confident++;
                            else
                            {
                                confidentWrong++;
                                Console.WriteLine($"    confident wrong: {p.Name} line {k + 1} '{ch}' read '{best?.Name}' {score:0.000} lead {score - runnerUp:0.000}");
                            }
                        }
                    }
                }
            }
            Console.WriteLine($"  {ship.Key}: {total} glyphs; top-1 {top1}; true at the floor {floor}; confident true {confident}; CONFIDENT WRONG {confidentWrong}");
            Console.WriteLine($"    misses: {string.Join(" ", misses.OrderByDescending(m => m.Value).Select(m => $"{m.Key}x{m.Value}"))}");
        }
    }

    private static void PrintMargins(string title, IReadOnlyList<PanelHarvester.Labelled> panels, Func<int, TemplateSet> setFor)
    {
        var stats = new Dictionary<char, (int N, double Min, string MinOther, int UnderMargin, int OtherAhead, int Confident)>();
        var untrained = 0;
        for (var i = 0; i < panels.Count; i++)
        {
            var matcher = new PanelMatcher(setFor(i));
            var layouts = PanelLocator.Find(PanelLocator.Analyse(panels[i].Frame));
            if (layouts.Count != 1) continue;
            var lines = new[] { layouts[0].Header }.Concat(layouts[0].Lines).ToList();
            for (var k = 0; k < Math.Min(lines.Count, panels[i].Labels.Count); k++)
            {
                var label = panels[i].Labels[k].Trim();
                if (label is "-" or "" || PanelText.PairOneToOne(lines[k], label) is not { } pairs) continue;
                foreach (var (ch, piece) in pairs)
                {
                    var ranked = matcher.Ranked(piece.Cell);
                    var own = ranked.Where(r => r.Name == ch.ToString()).Select(r => r.Score).DefaultIfEmpty(-1).First();
                    if (own < 0)
                    {
                        untrained++;
                        continue;
                    }
                    var other = ranked.FirstOrDefault(r => r.Name != ch.ToString());
                    var margin = own - (other.Name is null ? 0 : other.Score);
                    if (!stats.TryGetValue(ch, out var s)) s = (0, double.PositiveInfinity, "", 0, 0, 0);
                    stats[ch] = (s.N + 1, Math.Min(s.Min, margin), margin < s.Min ? other.Name ?? "-" : s.MinOther,
                        s.UnderMargin + (margin < TemplatePanelReader.AmbiguityMargin ? 1 : 0), s.OtherAhead + (margin < 0 ? 1 : 0),
                        s.Confident + (margin <= -TemplatePanelReader.AmbiguityMargin && other.Score >= TemplatePanelReader.ConfidenceFloor ? 1 : 0));
                }
            }
        }
        Console.WriteLine($"== own score less best other score, per character: {title} ==");
        foreach (var (ch, s) in stats.OrderBy(kv => kv.Value.Min))
            Console.WriteLine($"  {ch}: {s.N} glyphs, min {s.Min:+0.000;-0.000} (vs {s.MinOther}), under the {TemplatePanelReader.AmbiguityMargin:0.00} margin {s.UnderMargin}, another character ahead {s.OtherAhead}, of which a confident misread (other at the floor or above, ahead by the margin) {s.Confident}");
        if (untrained > 0) Console.WriteLine($"  ({untrained} glyphs of characters with no template skipped)");
    }

    /// <summary>panel-clashes: the pairs of templates of different characters scoring above <paramref name="min"/>, counted per character pair, with the worst drawn.</summary>
    public static int Clashes(string folder, double min)
    {
        var set = TemplateSet.Load(folder);
        var matcher = new PanelMatcher(set);
        var clashes = matcher.Clashes(min);
        Console.WriteLine($"{set.Templates.Count} templates in {folder}; pairs of different characters above {min:0.000}: {clashes.Count}");
        if (matcher.MaxClash() is { } max)
            Console.WriteLine($"highest: {set.Templates[max.A].Name} #{max.A} ~ {set.Templates[max.B].Name} #{max.B} {max.Score:0.000}");
        foreach (var g in clashes.GroupBy(c => string.Join("~", new[] { set.Templates[c.A].Name, set.Templates[c.B].Name }.Order(StringComparer.Ordinal)))
                     .OrderByDescending(g => g.Max(c => c.Score)))
            Console.WriteLine($"  {g.Key}: {g.Count()} pairs, highest {g.Max(c => c.Score):0.000}");
        var outliers = matcher.Outliers(min);
        Console.WriteLine($"templates closer to another character than to their own, above {min:0.000}: {outliers.Count}");
        foreach (var (i, o, cross, own) in outliers.OrderByDescending(x => x.Cross))
            Console.WriteLine($"  {set.Templates[i].Name} #{i}: {set.Templates[o].Name} #{o} {cross:0.000}, own best {own:0.000}");
        foreach (var (a, b, s) in clashes.OrderByDescending(c => c.Score).Take(3))
        {
            Console.WriteLine($"  {set.Templates[a].Name} #{a} ~ {set.Templates[b].Name} #{b}: {s:0.000}");
            var pa = set.Templates[a].Pixels;
            var pb = set.Templates[b].Pixels;
            for (var r = 0; r < Math.Max(pa.GetLength(0), pb.GetLength(0)); r++)
                Console.WriteLine("    " + Row(pa, r) + "   " + Row(pb, r));
        }
        return 0;
    }

    private static string Row(bool[,] p, int r) =>
        r >= p.GetLength(0) ? new string(' ', p.GetLength(1)) : new string(Enumerable.Range(0, p.GetLength(1)).Select(c => p[r, c] ? '#' : '.').ToArray());

    public sealed record PanelCase(string Name, Expected Expected, PanelReading? Read, string? Lines, string? Unclear, long Milliseconds = -1);

    /// <summary>Prints each panel case's reading and the panel counts. Returns true when every panel row is exact, every reading valid and every badge matches.</summary>
    /// <param name="labelled">How many of the cases have harvest labels beside them: when the templates came from those, the result is self-trained.</param>
    public static bool Report(string title, IReadOnlyList<PanelCase> cases, int labelled = 0)
    {
        var withPanel = cases.Where(c => c.Expected.Panel is not null).ToList();
        int rowsExpected = 0, rowsExact = 0, valid = 0, badges = 0, nulls = 0, unclear = 0, wrong = 0, wrongValue = 0;
        Console.WriteLine($"== panels: {title} ==");
        if (labelled > 0)
            Console.WriteLine($"SELF-TRAINED: {labelled} of these panels have harvest labels; if the templates were harvested from them (as for panel-argo and panel-hyun), a pass shows the reader works on what it was trained on, not a measured accuracy (see leave-one-panel-out)");
        foreach (var c in withPanel)
        {
            var e = c.Expected.Panel!;
            var report = EvalScorer.Score([(c.Expected with { Pings = [] }, [], c.Read)], OreCatalog.Default);
            rowsExpected += report.PanelRowsExpected;
            rowsExact += report.PanelRowsExact;
            var validation = c.Read is null ? null : PanelValidator.Validate(c.Read, OreCatalog.Default);
            if (validation is { IsValid: true }) valid++;
            var badgeOk = c.Read is not null && EvalScorer.BadgeMatches(e.Badge, c.Read.Badge);
            if (badgeOk) badges++;
            wrong += EvalScorer.PanelWrongOre(e, c.Read, OreCatalog.Default);
            wrongValue += report.PanelWrongValue;
            if (c.Read is null) nulls++;
            else if (c.Read.TotalScu is null) unclear++;

            Console.WriteLine($"{c.Name}: {(c.Read is null ? "NO PANEL" : c.Read.TotalScu is null ? "UNCLEAR" : "read")}"
                + (c.Read is null ? "" : $"  mass {c.Read.MassKg?.ToString(CultureInfo.InvariantCulture) ?? "-"} (want {e.MassKg.ToString(CultureInfo.InvariantCulture)})"
                    + $"  scu {c.Read.TotalScu?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-"} (want {e.TotalScu.ToString("0.00", CultureInfo.InvariantCulture)})"
                    + $"  badge {c.Read.Badge} (want {e.Badge}{(badgeOk ? "" : ", MISS")})"
                    + $"  rows {report.PanelRowsExact}/{report.PanelRowsExpected}"
                    + $"  valid {(validation!.IsValid ? "yes" : "no: " + validation.Reason)}"
                    + $"  min {c.Read.MinConfidence:0.000}")
                + (c.Milliseconds >= 0 ? $"  ({c.Milliseconds} ms)" : ""));
            if (c.Unclear is not null) Console.WriteLine($"    unclear: {c.Unclear}");
            foreach (var miss in report.Misses) Console.WriteLine($"    {miss[(miss.IndexOf(' ', 5) + 1)..]}");
            if (c.Lines is not null) Console.WriteLine(c.Lines);
        }
        Console.WriteLine($"panels {withPanel.Count}: read {withPanel.Count - nulls - unclear}, unclear {unclear}, not found {nulls}");
        Console.WriteLine($"panel rows exact {rowsExact}/{rowsExpected}; valid {valid}/{withPanel.Count}; badge {badges}/{withPanel.Count}; wrong ore {wrong}; wrong value {wrongValue}");
        var read = withPanel.Count - nulls - unclear;
        if (read == 0)
            Console.WriteLine("wrong ore 0 and wrong value 0 are VACUOUS here: no panel was read (all Unclear or not found), so they are no evidence of safety");
        var ok = withPanel.Count > 0 && rowsExact * 100L >= EvalScorer.GatePercent * (long)rowsExpected && wrong == 0 && wrongValue == 0
            && valid == withPanel.Count && badges == withPanel.Count;
        Console.WriteLine($"{(ok ? "PANEL GATE PASSED" : "PANEL GATE FAILED")} ({title}{(labelled > 0 ? "; SELF-TRAINED" : "")})");
        Console.WriteLine();
        return ok;
    }

    public static string DescribeLines(TemplatePanelReader reader) =>
        string.Join(Environment.NewLine, reader.LastLines.Select(l => "      | " + PanelText.Describe(l)));

    /// <summary>
    /// Each labelled panel read with templates harvested from the other labelled panels only.
    /// </summary>
    public static void LeaveOneOut(IReadOnlyList<string> labelFiles, Func<string, Expected> expectedFor)
    {
        Console.WriteLine("== leave-one-panel-out (native height) ==");
        var labelled = labelFiles.Select(LoadLabelled).ToList();
        var cases = new List<PanelCase>();
        for (var i = 0; i < labelled.Count; i++)
        {
            var others = labelled.Where((_, j) => j != i).ToList();
            TemplateSet set;
            try
            {
                set = PanelHarvester.Harvest(others);
            }
            catch (PanelHarvestException e)
            {
                Console.WriteLine($"{labelled[i].Name}: {e.Message}; read with no templates");
                set = new TemplateSet();
            }
            var reader = new TemplatePanelReader(set);
            var read = reader.Read(labelled[i].Frame);
            Console.WriteLine($"{labelled[i].Name}: templates from {string.Join(", ", others.Select(o => o.Name))}"
                + (reader.IncompleteWarning is { } w ? $" ({w})" : ""));
            cases.Add(new PanelCase(labelled[i].Name, expectedFor(labelFiles[i]), read, DescribeLines(reader), reader.LastUnclearReason));
        }
        Report("leave-one-panel-out", cases);
    }
}
