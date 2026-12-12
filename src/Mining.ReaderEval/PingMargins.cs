using System.Globalization;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.ReaderEval;

/// <summary>
/// ReaderEval ping-margins: measures <see cref="TemplatePingReader.FontOnlyRunnerUpMargin"/> (final review I1). A digit with
/// no harvested template (today 4 and 9) is matched only by its font templates, which score lower against a real glyph than
/// a harvested template of another digit can. No labelled tag holds a 9, so the risk is measured on the digits that do
/// have real glyphs, one at a time: digit d's harvested templates are left out (its font templates stay, as for 4 and 9),
/// and every real d glyph (d's harvested templates themselves, and the labelled tags' d glyphs) is matched against the rest.
/// A glyph read as another digit with the font d as runner-up is the 9-read-as-8 case: its lead is what the margin must
/// beat. The cost side: every labelled tag glyph read with the full set, whose runner-up is a font-only digit.
/// </summary>
internal static class PingMargins
{
    public static int Run(string folder, string templates, string fonts)
    {
        var harvested = TemplateSet.Load(Path.Combine(templates, "digits"));
        var icons = TemplateSet.Load(Path.Combine(templates, "icons"));
        var font = FontGlyphSynth.Digits(fonts);
        if (font.Templates.Count == 0 || harvested.Templates.Count == 0 || icons.Templates.Count == 0)
        {
            Console.Error.WriteLine("ping-margins needs the fonts, harvested digit templates and icon templates");
            return 2;
        }
        var untrained = TemplatePingReader.RequiredCharacters.Where(c => c != "," && !harvested.TrainedNames.Contains(c)).Select(c => c[0]).ToList();
        var floor = TemplatePingReader.ConfidenceFloor;
        var margin = TemplatePingReader.AmbiguityMargin;
        Console.WriteLine($"harvested digits: {string.Join(" ", harvested.TrainedNames.Order(StringComparer.Ordinal))}; font-only: {string.Join(" ", untrained)}; floor {floor}, margin {margin}, font-only runner-up margin now {TemplatePingReader.FontOnlyRunnerUpMargin}");

        // Real glyphs: the harvested digit templates, and the labelled tags' glyphs (rock tags whose glyph count fits the label).
        var tagGlyphs = new List<(string Source, char Digit, bool[,] Cell)>();
        foreach (var png in Directory.EnumerateFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            if (!File.Exists(json)) continue;
            var e = Expected.Load(json);
            var numbers = e.Pings.Where(p => p.Number is not null).ToList();
            if (numbers.Count != 1) continue;
            var text = numbers[0].Number!.Value.ToString("#,0", CultureInfo.InvariantCulture);
            var raw = FrameLoader.FromPng(png);
            var frame = FrameNormalizer.ToReference(raw, e.ScreenHeight ?? raw.Height).Frame;
            var analysis = PingTagFinder.Analyse(frame);
            foreach (var factor in ScaleTracker.Steps)
            {
                var tags = PingTagFinder.FindTags(analysis, factor)
                    .Where(t => TagIconClassifier.Classify(t.Icon, icons, floor).Icon == TagIcon.Rock && t.Text.Glyphs.Count == text.Length).ToList();
                if (tags.Count != 1) continue;
                for (var k = 0; k < text.Length; k++)
                    if (char.IsAsciiDigit(text[k])) tagGlyphs.Add(($"{Path.GetFileNameWithoutExtension(png)}[{k}]x{factor}", text[k], tags[0].Text.Glyphs[k].Cell));
                break;
            }
        }
        Console.WriteLine($"labelled tag digit glyphs: {tagGlyphs.Count} ({string.Join(" ", tagGlyphs.GroupBy(g => g.Digit).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"))})");

        // Part A: leave one digit's harvested templates out.
        Console.WriteLine();
        Console.WriteLine("== A: digit d with its harvested templates left out (font templates kept): real d glyphs ==");
        var risky = new List<double>();
        var otherWrong = 0;
        foreach (var d in harvested.TrainedNames.Where(n => n.Length == 1 && char.IsAsciiDigit(n[0])).Order(StringComparer.Ordinal))
        {
            var set = new TemplateSet();
            foreach (var t in harvested.Templates.Where(t => t.Name != d)) set.Add(t);
            foreach (var t in font.Templates) set.Add(t);
            var fontD = new TemplateSet();
            foreach (var t in font.Templates.Where(t => t.Name == d)) fontD.Add(t);
            var probes = harvested.Templates.Where(t => t.Name == d).Select((t, i) => ($"harvested {d}-{i + 1}", t.Pixels))
                .Concat(tagGlyphs.Where(g => g.Digit == d[0]).Select(g => (g.Source, g.Cell))).ToList();
            foreach (var (source, cell) in probes)
            {
                var best = set.Best(cell, out var score, out var runnerUp, out var runnerUpName);
                fontD.Best(cell, out var ownFont);
                var read = best is null || score < floor || score - runnerUp < margin ? "?" : best.Name;
                var lead = score - runnerUp;
                var verdict = read == "?" ? "refused (floor/margin)" : read == d ? "correct" : runnerUpName == d ? "WRONG, runner-up the true font digit" : "WRONG, runner-up another";
                if (read != "?" && read != d)
                {
                    if (runnerUpName == d) risky.Add(lead);
                    else otherWrong++;
                }
                Console.WriteLine($"  {d}: {source,-40} best '{best?.Name}' {score:0.000} runner-up '{runnerUpName}' {runnerUp:0.000} lead {lead:0.000}, font {d} {ownFont:0.000}: {verdict}");
            }
        }
        Console.WriteLine(risky.Count == 0
            ? "  no confident misread with the true font digit as runner-up"
            : $"  confident misreads with the true font digit as runner-up: {risky.Count}, leads {string.Join(" ", risky.Order().Select(l => l.ToString("0.000", CultureInfo.InvariantCulture)))} (max {risky.Max():0.000})");
        Console.WriteLine($"  confident misreads with another runner-up (not caught by this rule): {otherWrong}");

        // Part B: the cost, on the full set (harvested ∪ font) with 4 and 9 font-only.
        Console.WriteLine();
        Console.WriteLine("== B: labelled tag glyphs, full set: leads over a font-only runner-up ==");
        var union = new TemplateSet();
        foreach (var t in harvested.Templates.Concat(font.Templates)) union.Add(t);
        var leads = new List<double>();
        foreach (var (source, digit, cell) in tagGlyphs)
        {
            var best = union.Best(cell, out var score, out var runnerUp, out var runnerUpName);
            var read = best is null || score < floor || score - runnerUp < margin ? "?" : best.Name;
            if (runnerUpName is { Length: 1 } r && untrained.Contains(r[0]))
            {
                if (read == digit.ToString()) leads.Add(score - runnerUp);
                Console.WriteLine($"  {source,-40} label {digit} read '{read}' {score:0.000} runner-up '{runnerUpName}' {runnerUp:0.000} lead {score - runnerUp:0.000}");
            }
        }
        Console.WriteLine(leads.Count == 0
            ? "  no correct read has a font-only runner-up"
            : $"  correct reads with a font-only runner-up: {leads.Count}, leads {string.Join(" ", leads.Order().Select(l => l.ToString("0.000", CultureInfo.InvariantCulture)))} (min {leads.Min():0.000})");

        // Part C: the font handicap. For a real glyph of a harvested digit d: its best harvested d template (the glyph's own
        // cell left out) minus its best font d template. A font-only true digit (a real 9) scores this much less than a
        // harvested 9 would; a harvested 8 that beats the font 9 but would lose to a harvested 9 leads it by less than this.
        // So a margin above the largest handicap refuses every such misread.
        Console.WriteLine();
        Console.WriteLine("== C: font handicap, harvested d (own cell left out) minus font d, on labelled tag glyphs ==");
        var handicaps = new List<double>();
        foreach (var (source, digit, cell) in tagGlyphs)
        {
            var d = digit.ToString();
            var own = new TemplateSet();
            foreach (var t in harvested.Templates.Where(t => t.Name == d && !Same(t.Pixels, cell))) own.Add(t);
            if (own.Templates.Count == 0) { Console.WriteLine($"  {source,-40} label {d}: no other harvested {d}"); continue; }
            var fontD = new TemplateSet();
            foreach (var t in font.Templates.Where(t => t.Name == d)) fontD.Add(t);
            own.Best(cell, out var sh);
            fontD.Best(cell, out var sf);
            handicaps.Add(sh - sf);
            Console.WriteLine($"  {source,-40} label {d}: harvested {sh:0.000} font {sf:0.000} handicap {sh - sf:0.000}");
        }
        if (handicaps.Count > 0)
            Console.WriteLine($"  handicaps: {handicaps.Count}, max {handicaps.Max():0.000}, sorted {string.Join(" ", handicaps.Order().Select(l => l.ToString("0.000", CultureInfo.InvariantCulture)))}");
        return 0;
    }

    private static bool Same(bool[,] a, bool[,] b)
    {
        if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1)) return false;
        for (var y = 0; y < a.GetLength(0); y++)
            for (var x = 0; x < a.GetLength(1); x++)
                if (a[y, x] != b[y, x]) return false;
        return true;
    }
}
