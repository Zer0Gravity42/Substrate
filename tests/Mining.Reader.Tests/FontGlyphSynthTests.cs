using System.Diagnostics;
using System.Globalization;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself when tools/webfonts (under the project root) does
/// not hold both Blender Pro files. The fonts are git-ignored and used locally only.
/// </summary>
public sealed class FontsFactAttribute : FactAttribute
{
    public FontsFactAttribute()
    {
        if (FontsFolder() is null) Skip = "Blender Pro fonts not in tools/webfonts";
    }

    public static string? FontsFolder()
    {
        var root = FixtureFactAttribute.ProjectRoot();
        if (root is null) return null;
        var dir = Path.Combine(root, "tools", "webfonts");
        return File.Exists(Path.Combine(dir, FontGlyphSynth.MediumFile)) && File.Exists(Path.Combine(dir, FontGlyphSynth.BoldFile))
            ? dir
            : null;
    }
}

/// <summary>Fonts and labelled screenshots both present (both are git-ignored and local).</summary>
public sealed class FontsAndFixturesFactAttribute : FactAttribute
{
    public FontsAndFixturesFactAttribute()
    {
        if (FontsFactAttribute.FontsFolder() is null) Skip = "Blender Pro fonts not in tools/webfonts";
        else if (new FixtureFactAttribute().Skip is { } why) Skip = why;
    }
}

public class FontGlyphSynthTests(ITestOutputHelper output)
{
    private static string Fonts => FontsFactAttribute.FontsFolder()!;

    [Fact]
    public void Missing_folder_gives_empty_set()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-font-folder-" + Guid.NewGuid().ToString("N"));
        Assert.Empty(FontGlyphSynth.Digits(missing).Templates);
        Assert.Empty(FontGlyphSynth.Letters(missing, "ABC").Templates);
    }

    [Fact]
    public void Folder_without_fonts_or_with_broken_fonts_gives_empty_set()
    {
        var dir = Directory.CreateTempSubdirectory("fontsynth-test-");
        try
        {
            Assert.Empty(FontGlyphSynth.Digits(dir.FullName).Templates);
            // Not a font: must be refused quietly, not thrown.
            File.WriteAllText(Path.Combine(dir.FullName, FontGlyphSynth.MediumFile), "not a font");
            File.WriteAllText(Path.Combine(dir.FullName, FontGlyphSynth.BoldFile), "not a font");
            Assert.Empty(FontGlyphSynth.Digits(dir.FullName).Templates);
            Assert.Empty(FontGlyphSynth.Letters(dir.FullName, "MASS").Templates);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Null_or_empty_folder_gives_empty_set()
    {
        Assert.Empty(FontGlyphSynth.Digits(null!).Templates);
        Assert.Empty(FontGlyphSynth.Digits("").Templates);
        Assert.Empty(FontGlyphSynth.Letters("", "A").Templates);
    }

    [FontsFact]
    public void Digits_cover_every_digit_and_the_comma()
    {
        var sw = Stopwatch.StartNew();
        var set = FontGlyphSynth.Build(Fonts, FontGlyphSynth.DigitCharacters);
        sw.Stop();
        var names = set.TrainedNames;
        foreach (var ch in "0123456789,")
            Assert.Contains(ch.ToString(), names);

        output.WriteLine($"uncached build: {sw.ElapsedMilliseconds} ms, {set.Templates.Count} templates, {FontGlyphSynth.VariantCount} variants");
        foreach (var g in set.Templates.GroupBy(t => t.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            output.WriteLine($"  '{g.Key}': {g.Count()}");

        // The public entry point caches: a second call costs almost nothing and is an independent copy.
        var a = FontGlyphSynth.Digits(Fonts);
        sw.Restart();
        var b = FontGlyphSynth.Digits(Fonts);
        sw.Stop();
        output.WriteLine($"cached call: {sw.Elapsed.TotalMilliseconds:F2} ms");
        Assert.Equal(a.Templates.Count, b.Templates.Count);
        Assert.NotSame(a, b);
    }

    /// <summary>
    /// Two classes whose templates are all copies of the same shape: every template is at least as close to the
    /// other class as to its own, so all are flagged in the first pass. Pruning must still leave each class one.
    /// </summary>
    [Fact]
    public void Confusable_pruning_never_removes_a_character()
    {
        static bool[,] Ring(int flipRow = -1, int flipCol = -1)
        {
            var m = new bool[14, 9];
            for (var r = 1; r < 13; r++)
                for (var c = 1; c < 8; c++)
                    m[r, c] = r is 1 or 2 or 11 or 12 || c is 1 or 2 or 6 or 7;
            if (flipRow >= 0) m[flipRow, flipCol] = !m[flipRow, flipCol];
            return m;
        }
        var templates = new List<GlyphTemplate>
        {
            new("0", Ring()), new("0", Ring(5, 4)),
            new("8", Ring()), new("8", Ring(7, 4)),
            new("6", Ring(3, 4)),
        };
        var kept = FontGlyphSynth.DropConfusable(templates);
        foreach (var name in new[] { "0", "8", "6" })
            Assert.Contains(kept, t => t.Name == name);
    }

    /// <summary>
    /// A property of the shipped set, checked with the matcher's shifted similarity (the pruning uses a zero-shift
    /// correlation, so this is not true by construction). It holds because confusable samples are pruned: on the
    /// unpruned 2787-template set 3 of 276 synthetic 8s are nearer a 0 than any other 8.
    /// </summary>
    [FontsFact]
    public void Shipped_set_has_no_8_nearer_a_0_than_another_8()
    {
        var set = FontGlyphSynth.Digits(Fonts);
        var eights = set.Templates.Where(t => t.Name == "8").ToList();
        var zeros = set.Templates.Where(t => t.Name == "0").ToList();
        Assert.True(eights.Count > 1 && zeros.Count > 0);
        var failures = 0;
        foreach (var e in eights)
        {
            var self = eights.Where(o => !ReferenceEquals(o, e)).Max(o => GlyphTemplate.Similarity(e.Normalized, o.Normalized));
            var zero = zeros.Max(z => GlyphTemplate.Similarity(e.Normalized, z.Normalized));
            if (self <= zero) failures++;
        }
        output.WriteLine($"{eights.Count} eights, {failures} closer to a 0 than to another 8");
        Assert.Equal(0, failures);
    }

    [FontsFact]
    public void Letters_render_the_requested_characters()
    {
        var set = FontGlyphSynth.Letters(Fonts, "MASRE");
        foreach (var ch in "MASRE")
            Assert.Contains(ch.ToString(), set.TrainedNames);
        Assert.DoesNotContain("0", set.TrainedNames);
    }

    /// <summary>
    /// The spike's finding: with only the synthetic set, the best-matching character is the true one for
    /// every real glyph of the labelled Argo and Hyun tags the finder returns (41 at the time of writing; 52 since
    /// the finder returns the Hyun 14,000 and 3,400 tags). Counts only: no score thresholds are asserted.
    /// <para>
    /// Known miss (<see cref="KnownMisses"/>): the 3 of the Hyun 3,400 (044338) is closest to the synthetic 5 by
    /// 0.003; making the bold Hyun digits read is left to the template/OCR agreement work (universal reader Task 4).
    /// </para>
    /// </summary>
    [FontsAndFixturesFact]
    public void True_character_is_top1_on_every_labelled_tag_glyph()
    {
        var root = FixtureFactAttribute.ProjectRoot()!;
        var icons = TemplateSet.Load(Path.Combine(root, "fixtures", "templates", "icons"));
        var set = FontGlyphSynth.Digits(Fonts);
        int total = 0, correct = 0, known = 0;
        var matchMs = new List<double>();
        foreach (var png in Directory.EnumerateFiles(FixtureFactAttribute.ScreensDirectory()!, "*.png").Order(StringComparer.Ordinal))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            if (!File.Exists(json)) continue;
            var exp = Expected.Load(json);
            var numbers = exp.Pings.Where(p => p.Number is not null).Select(p => p.Number!.Value).ToList();
            if (numbers.Count != 1) continue;
            var text = numbers[0].ToString("#,0", CultureInfo.InvariantCulture);

            var raw = FrameLoader.FromPng(png);
            var frame = FrameNormalizer.ToReference(raw, exp.ScreenHeight ?? raw.Height).Frame;
            var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(frame)).Where(t => t.Text.Glyphs.Count == text.Length).ToList();
            var rock = icons.Templates.Count == 0
                ? tags
                : tags.Where(t => TagIconClassifier.Classify(t.Icon, icons, TemplatePingReader.ConfidenceFloor).Icon == TagIcon.Rock).ToList();
            var tag = rock.FirstOrDefault() ?? tags.FirstOrDefault();
            if (tag is null)
            {
                output.WriteLine($"{Path.GetFileName(png)} {exp.Ship} '{text}': no tag with {text.Length} glyphs (finder), not scored");
                continue;
            }

            var line = new List<string>();
            for (var i = 0; i < text.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                var best = set.Best(tag.Text.Glyphs[i].Cell, out var score, out var runnerUp);
                sw.Stop();
                matchMs.Add(sw.Elapsed.TotalMilliseconds);
                total++;
                var ok = best?.Name == text[i].ToString();
                if (ok) correct++;
                else if (KnownMisses.Contains((Path.GetFileNameWithoutExtension(png), i))) known++;
                line.Add($"{text[i]}->{best?.Name}({score:F3},m{score - runnerUp:F3}){(ok ? "" : " WRONG")}");
            }
            output.WriteLine($"{Path.GetFileName(png)} {exp.Ship ?? "argo"} '{text}': {string.Join(" ", line)}");
        }
        matchMs.Sort();
        output.WriteLine($"top-1 correct {correct}/{total}; templates {set.Templates.Count}; match per glyph median {matchMs[matchMs.Count / 2]:F2} ms, max {matchMs[^1]:F2} ms");
        Assert.True(total >= 41, $"only {total} labelled glyphs scored; expected at least the spike's 41");
        Assert.Equal(total, correct + known);
    }

    [Fact]
    public void Panel_set_is_empty_without_fonts()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-font-folder-" + Guid.NewGuid().ToString("N"));
        Assert.Empty(FontGlyphSynth.Panel(missing, "0123456789").Templates);
        Assert.Empty(FontGlyphSynth.Panel("", "0").Templates);
    }

    /// <summary>Every character a panel shows (digits, '.', '%', ':', parentheses, header, labels, the vocabulary's letters) is synthesised; none is pruned away.</summary>
    [FontsFact]
    public void Panel_set_covers_every_panel_character()
    {
        var characters = Mining.Reader.Panel.TemplatePanelReader.SyntheticCharacters();
        var sw = Stopwatch.StartNew();
        var set = FontGlyphSynth.BuildPanel(Fonts, characters);
        sw.Stop();
        output.WriteLine($"{characters.Length} characters '{characters}': {set.Templates.Count} templates, cold build {sw.ElapsedMilliseconds} ms");
        foreach (var ch in characters)
            Assert.Contains(ch.ToString(), set.TrainedNames);
        Assert.All("0123456789.%:()HQZ", ch => Assert.Contains(ch, characters));
    }

    /// <summary>
    /// The synthetic panel set alone, on every labelled real panel glyph of a line that pairs one to one with its label
    /// (as harvesting pairs them): how often the true character is the best match. Counts only, measured with the
    /// shipped parameters (heights 9 and 12, near-copy 0.9) at the time of writing: Hyun 109 of 130, Argo 275 of 327.
    /// The Hyun's 9-10 px panel text is drawn with the game's own hinting, so most true matches stay under the reading
    /// floor (printed): the synthetic set rarely reads a Hyun glyph on its own.
    /// </summary>
    [FontsAndFixturesFact]
    public void Panel_true_character_is_top1_on_most_labelled_panel_glyphs()
    {
        var set = FontGlyphSynth.Panel(Fonts, Mining.Reader.Panel.TemplatePanelReader.SyntheticCharacters());
        var matcher = new Mining.Reader.Panel.PanelMatcher(set);
        var counts = new Dictionary<string, (int Total, int Top1, int AtFloor)>();
        foreach (var labels in Directory.EnumerateFiles(FixtureFactAttribute.ScreensDirectory()!, "*.panel.txt").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(labels)[..^".panel.txt".Length];
            var exp = Expected.Load(Path.Combine(FixtureFactAttribute.ScreensDirectory()!, name + ".expected.json"));
            var raw = FrameLoader.FromPng(Path.Combine(FixtureFactAttribute.ScreensDirectory()!, name + ".png"));
            var frame = FrameNormalizer.ToReference(raw, exp.ScreenHeight ?? raw.Height).Frame;
            var layouts = Mining.Reader.Panel.PanelLocator.Find(Mining.Reader.Panel.PanelLocator.Analyse(frame),
                Mining.Reader.Panel.TemplatePanelReader.SearchMinScale * Mining.Reader.Panel.TemplatePanelReader.ReferenceCapHeight,
                Mining.Reader.Panel.TemplatePanelReader.SearchMaxScale * Mining.Reader.Panel.TemplatePanelReader.ReferenceCapHeight);
            Assert.Single(layouts);
            var lines = new[] { layouts[0].Header }.Concat(layouts[0].Lines).ToList();
            var text = Mining.Reader.Panel.PanelHarvester.LoadLabels(labels);
            var ship = name.StartsWith("snip-", StringComparison.Ordinal) ? "argo" : "hyun";
            var c = counts.GetValueOrDefault(ship);
            for (var k = 0; k < Math.Min(lines.Count, text.Count); k++)
            {
                var label = text[k].Trim();
                if (label is "-" or "" || Mining.Reader.Panel.PanelText.PairOneToOne(lines[k], label) is not { } pairs) continue;
                foreach (var (ch, piece) in pairs)
                {
                    var best = matcher.Best(piece.Cell, out var score, out _);
                    var ok = best?.Name == ch.ToString();
                    c = (c.Total + 1, c.Top1 + (ok ? 1 : 0), c.AtFloor + (ok && score >= Mining.Reader.Panel.TemplatePanelReader.ConfidenceFloor ? 1 : 0));
                }
            }
            counts[ship] = c;
        }
        foreach (var (ship, c) in counts)
            output.WriteLine($"{ship}: {c.Total} glyphs, true character top-1 {c.Top1}, of which at the reading floor {c.AtFloor}; {set.Templates.Count} templates");

        Assert.True(counts["hyun"].Total >= 130 && counts["argo"].Total >= 327, "fewer labelled glyphs than when measured");
        Assert.True(counts["hyun"].Top1 >= 109, $"Hyun top-1 {counts["hyun"].Top1}, measured 109");
        Assert.True(counts["argo"].Top1 >= 275, $"Argo top-1 {counts["argo"].Top1}, measured 275");
    }

    /// <summary>Labelled glyphs (capture name, glyph index) known to miss top-1; see the test's remarks.</summary>
    private static readonly HashSet<(string Capture, int Glyph)> KnownMisses = [("capture-20261203-044338", 0)];
}
