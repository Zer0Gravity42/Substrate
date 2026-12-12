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
