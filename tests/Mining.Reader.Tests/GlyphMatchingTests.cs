using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// Runs only when MINING_SLOW=1 (and the fixtures, and with <c>fonts</c> the Blender Pro fonts, are present): exhaustive
/// checks too slow for every build. Each has a cheap always-on counterpart.
/// </summary>
public sealed class SlowFactAttribute : FactAttribute
{
    public SlowFactAttribute(bool fonts)
    {
        if (Environment.GetEnvironmentVariable("MINING_SLOW") != "1") Skip = "slow check: set MINING_SLOW=1";
        else if ((fonts ? new FontsAndFixturesFactAttribute().Skip : new FixtureFactAttribute().Skip) is { } why) Skip = why;
    }
}

/// <summary>
/// Speed must not change a decision. The fast similarity must give bit-identical scores to the original
/// algorithm (kept here as <see cref="ReferenceSimilarity"/>), and the prefilter in <see cref="TemplateSet.Best(bool[,], out double, out double)"/>
/// may only skip templates that cannot change the best or runner-up score (which drive the 0.85 floor and the
/// 0.04 / 0.06 margins): same template, same scores to the bit, with and without it, on every fixture glyph and
/// the synthetic sets.
/// </summary>
public class GlyphMatchingTests(ITestOutputHelper output)
{
    // ---- The original algorithm (before the speed work), verbatim ------------------------------

    private static double ReferenceSimilarity(float[] a, float[] b)
    {
        var best = double.NegativeInfinity;
        for (var dy = -GlyphTemplate.MaxShift; dy <= GlyphTemplate.MaxShift; dy++)
            for (var dx = -GlyphTemplate.MaxShift; dx <= GlyphTemplate.MaxShift; dx++)
                best = Math.Max(best, ReferenceShifted(a, b, dx, dy));
        return best;
    }

    private static double ReferenceShifted(float[] a, float[] b, int dx, int dy)
    {
        const int Size = GlyphTemplate.Size;
        const int n = Size * Size;
        double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        for (var y = 0; y < Size; y++)
        {
            var by = y + dy;
            for (var x = 0; x < Size; x++)
            {
                var bx = x + dx;
                double va = a[y * Size + x];
                double vb = by >= 0 && by < Size && bx >= 0 && bx < Size ? b[by * Size + bx] : 0;
                sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb;
            }
        }
        var cov = sab - sa * sb / n;
        var va2 = saa - sa * sa / n;
        var vb2 = sbb - sb * sb / n;
        return va2 <= 1e-12 || vb2 <= 1e-12 ? 0 : cov / Math.Sqrt(va2 * vb2);
    }

    private static GlyphTemplate? ReferenceBest(TemplateSet set, bool[,] glyph, out double score, out double runnerUp)
    {
        score = 0;
        runnerUp = -1;
        if (set.Templates.Count == 0) return null;
        var probe = GlyphTemplate.Normalize(glyph);
        var byName = new Dictionary<string, (GlyphTemplate Template, double Score)>(StringComparer.Ordinal);
        foreach (var t in set.Templates)
        {
            var s = ReferenceSimilarity(probe, t.Normalized);
            if (!byName.TryGetValue(t.Name, out var seen) || s > seen.Score)
                byName[t.Name] = (t, s);
        }
        var ranked = byName.Values.OrderByDescending(v => v.Score).ToList();
        score = ranked[0].Score;
        if (ranked.Count > 1) runnerUp = ranked[1].Score;
        return ranked[0].Template;
    }

    // ---- Corpora -----------------------------------------------------------------------------

    private static bool[,] Mask(string[] rows)
    {
        var m = new bool[rows.Length, rows[0].Length];
        for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < rows[0].Length; x++)
                m[y, x] = rows[y][x] == '#';
        return m;
    }

    /// <summary>Every pixel-art glyph and icon of <see cref="SyntheticTags"/>, plus an empty and a full mask.</summary>
    private static List<bool[,]> SyntheticMasks() =>
        SyntheticTags.Glyphs.Values.Concat(SyntheticTags.BoldGlyphs.Values)
            .Concat([SyntheticTags.PinIcon, SyntheticTags.AlienIcon, SyntheticTags.StripIcon])
            .Select(Mask)
            .Concat([new bool[12, 7], Mask(["###", "###"])])
            .ToList();

    /// <summary>Digit templates harvested from synthetic tags in both fonts (the reader tests' training set, and a bold one).</summary>
    private static TemplateSet SyntheticSet()
    {
        var set = new TemplateSet();
        var t = new SyntheticTags(width: 500);
        foreach (var g in TemplateHarvester.HarvestText(t.Frame, t.AddTag(10, 10, "1,234,567,890"), "1,234,567,890")) set.Add(g);
        var bold = new SyntheticTags(palette: SyntheticTags.Indigo);
        foreach (var g in TemplateHarvester.HarvestText(bold.Frame, bold.AddTag(10, 10, "14,031", font: SyntheticTags.BoldGlyphs), "14,031")) set.Add(g);
        return set;
    }

    private static readonly Lazy<List<(string Where, bool[,] Cell)>> FixtureCellsOnce = new(FindFixtureCells);

    private static List<(string Where, bool[,] Cell)> FixtureCells() => FixtureCellsOnce.Value;

    /// <summary>
    /// Every distinct glyph cell and icon mask of every candidate the finder gives on every fixture, at each ladder step
    /// (a cell found again at another step is listed once, where it was first found).
    /// </summary>
    private static List<(string Where, bool[,] Cell)> FindFixtureCells()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cells = new List<(string, bool[,])>();
        void Add(string where, bool[,] cell)
        {
            var key = $"{cell.GetLength(0)}x{cell.GetLength(1)}:{string.Concat(cell.Cast<bool>().Select(b => b ? '1' : '0'))}";
            if (seen.Add(key)) cells.Add((where, cell));
        }
        foreach (var png in Directory.EnumerateFiles(FixtureFactAttribute.ScreensDirectory()!, "*.png").Order(StringComparer.Ordinal))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var raw = FrameLoader.FromPng(png);
            var h = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? raw.Height : 2160;
            var a = PingTagFinder.Analyse(FrameNormalizer.ToReference(raw, h).Frame);
            foreach (var factor in new[] { 1.0, 0.9, 1.1 })
                foreach (var tag in PingTagFinder.FindTags(a, factor).Concat(PingTagFinder.FindShipStripTags(a, factor)))
                {
                    for (var i = 0; i < tag.Text.Glyphs.Count; i++)
                        Add($"{Path.GetFileNameWithoutExtension(png)} x{factor} {tag.Bounds.X},{tag.Bounds.Y} #{i}", tag.Text.Glyphs[i].Cell);
                    Add($"{Path.GetFileNameWithoutExtension(png)} x{factor} {tag.Bounds.X},{tag.Bounds.Y} icon", tag.Icon);
                }
        }
        return cells;
    }

    private static TemplateSet Union(params TemplateSet[] sets)
    {
        var u = new TemplateSet();
        foreach (var t in sets.SelectMany(s => s.Templates)) u.Add(t);
        return u;
    }

    // ---- Checks ------------------------------------------------------------------------------

    private static void AssertSameBest(TemplateSet set, bool[,] probe, string where, bool againstReference)
    {
        // The public Best (prefiltered from PrefilterFrom templates), and the prefilter forced on whatever the set's size.
        var fast = set.Best(probe, out var score, out var runnerUp);
        var all = set.Best(probe, out var allScore, out var allRunnerUp, prefilter: false);
        var paths = new List<(string, GlyphTemplate?, double, double)> { ("public", fast, score, runnerUp) };
        if (set.Templates.Count < TemplateSet.PrefilterFrom)
            paths.Add(("prefilter", set.Best(probe, out var forcedScore, out var forcedRunnerUp, prefilter: true), forcedScore, forcedRunnerUp));
        foreach (var (name, t, s, r) in paths)
        {
            Assert.True(ReferenceEquals(t, all), $"{where}: {name} picked {t?.Name}, exhaustive {all?.Name}");
            Assert.True(BitConverter.DoubleToInt64Bits(s) == BitConverter.DoubleToInt64Bits(allScore)
                        && BitConverter.DoubleToInt64Bits(r) == BitConverter.DoubleToInt64Bits(allRunnerUp),
                $"{where}: {name} {s:R}/{r:R}, exhaustive {allScore:R}/{allRunnerUp:R}");
        }
        if (!againstReference) return;
        var reference = ReferenceBest(set, probe, out var refScore, out var refRunnerUp);
        Assert.True(ReferenceEquals(fast, reference), $"{where}: now {fast?.Name}, before {reference?.Name}");
        Assert.True(BitConverter.DoubleToInt64Bits(score) == BitConverter.DoubleToInt64Bits(refScore)
                    && BitConverter.DoubleToInt64Bits(runnerUp) == BitConverter.DoubleToInt64Bits(refRunnerUp),
            $"{where}: now {score:R}/{runnerUp:R}, before {refScore:R}/{refRunnerUp:R}");
    }

    [Fact]
    public void Similarity_is_bit_identical_to_the_original_on_synthetic_shapes()
    {
        var shapes = SyntheticMasks().Concat(SyntheticSet().Templates.Select(t => t.Pixels)).Select(GlyphTemplate.Normalize).ToList();
        foreach (var a in shapes)
            foreach (var b in shapes)
                Assert.Equal(BitConverter.DoubleToInt64Bits(ReferenceSimilarity(a, b)), BitConverter.DoubleToInt64Bits(GlyphTemplate.Similarity(a, b)));
    }

    /// <summary>
    /// A shape that is nearly, not quite, flat (variance just over the 1e-12 cutoff) divides the rounding error of the
    /// dot product by a tiny standard deviation. The bound must still never fall under the exact score there, or the
    /// prefilter could skip a template that belongs in the top two.
    /// </summary>
    [Fact]
    public void Upper_bound_holds_for_nearly_flat_shapes()
    {
        var rng = new Random(11);
        float[] NearlyFlat(float level)
        {
            var v = new float[GlyphTemplate.Size * GlyphTemplate.Size];
            Array.Fill(v, level);
            for (var k = 0; k < 3; k++) v[rng.Next(v.Length)] += (float)(rng.NextDouble() * 4e-6);
            return v;
        }
        var ordinary = SyntheticMasks().Select(GlyphTemplate.Normalize).ToList();
        var violations = 0;
        for (var i = 0; i < 300; i++)
        {
            var level = (float)(0.1 + 0.8 * rng.NextDouble());
            var probe = new GlyphTemplate.Probe(NearlyFlat(level));
            var others = new List<float[]> { NearlyFlat((float)(0.1 + 0.8 * rng.NextDouble())) };
            others.AddRange(ordinary.Take(3));
            foreach (var t in others.Select(o => new GlyphTemplate.Shape(o)))
            {
                var exact = GlyphTemplate.Similarity(probe, t);
                var bound = GlyphTemplate.UpperBound(probe, t);
                if (bound < exact) violations++;
            }
            // And an ordinary probe against a nearly flat template.
            var normal = new GlyphTemplate.Probe(ordinary[i % ordinary.Count]);
            var flat = new GlyphTemplate.Shape(NearlyFlat(level));
            if (GlyphTemplate.UpperBound(normal, flat) < GlyphTemplate.Similarity(normal, flat)) violations++;
        }
        Assert.Equal(0, violations);
    }

    [Fact]
    public void Best_is_unchanged_on_synthetic_glyphs()
    {
        var set = SyntheticSet();
        var probes = SyntheticMasks().Concat(set.Templates.Select(t => t.Pixels)).ToList();
        for (var i = 0; i < probes.Count; i++)
            AssertSameBest(set, probes[i], $"synthetic probe {i}", againstReference: true);
    }

    /// <summary>
    /// The always-on check against the full harvested + font-synthesised set (863 templates), about 20 probes: the Hyun
    /// 21,500 tag's six glyphs and icon (044353, also against the original algorithm), the Argo 11,700 tag's first three
    /// glyphs (035913), every other synthetic shape and every 200th font template. The exhaustive versions over every fixture glyph
    /// are <see cref="Best_is_unchanged_on_every_fixture_glyph_with_harvested_templates"/> and
    /// <see cref="Best_is_unchanged_with_font_synthesised_templates"/> (opt-in, <see cref="SlowFactAttribute"/>).
    /// </summary>
    [FontsAndFixturesFact]
    public void Best_is_unchanged_on_a_sample_with_font_synthesised_templates()
    {
        var root = FixtureFactAttribute.ProjectRoot()!;
        var set = Union(TemplateSet.Load(Path.Combine(root, "fixtures", "templates", "digits")),
            FontGlyphSynth.Digits(FontsFactAttribute.FontsFolder()!));
        var checkedCells = 0;
        // Hyun 21,500: every glyph and the icon, also against the original algorithm. Argo 11,700: its first three glyphs.
        foreach (var (name, x0, x1, take, reference) in new[] { ("capture-20261203-044353", 1880, 1965, 7, true), ("capture-20261203-035913", 1880, 1960, 3, false) })
        {
            var png = Path.Combine(FixtureFactAttribute.ScreensDirectory()!, name + ".png");
            if (!File.Exists(png)) continue;
            var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(FrameLoader.FromPng(png))),
                t => t.Bounds.X >= x0 && t.Bounds.X < x1 && t.Bounds.Y is > 800 and < 840);
            foreach (var (cell, i) in tag.Text.Glyphs.Select((g, i) => (g.Cell, i)).Append((tag.Icon, -1)).Take(take))
            {
                AssertSameBest(set, cell, $"{name} #{i}", againstReference: reference);
                checkedCells++;
            }
        }
        // Every other synthetic shape (digits of both fonts, the icons, an empty and a full mask) and every 200th font template.
        var synthetic = SyntheticMasks().Where((_, i) => i % 2 == 0).Concat(set.Templates.Where((_, i) => i % 200 == 0).Select(t => t.Pixels)).ToList();
        for (var i = 0; i < synthetic.Count; i++)
            AssertSameBest(set, synthetic[i], $"synthetic probe {i}", againstReference: false);
        output.WriteLine($"{checkedCells} fixture cells and {synthetic.Count} synthetic probes against {set.Templates.Count} templates");
        Assert.True(checkedCells >= 10, $"only {checkedCells} fixture cells");
    }

    /// <summary>Opt-in (slow: about 20 s in Debug). Run with MINING_SLOW=1 dotnet test --filter GlyphMatchingTests.</summary>
    [SlowFact(fonts: false)]
    public void Best_is_unchanged_on_every_fixture_glyph_with_harvested_templates()
    {
        var root = FixtureFactAttribute.ProjectRoot()!;
        var digits = TemplateSet.Load(Path.Combine(root, "fixtures", "templates", "digits"));
        var icons = TemplateSet.Load(Path.Combine(root, "fixtures", "templates", "icons"));
        var cells = FixtureCells();
        foreach (var (where, cell) in cells)
        {
            AssertSameBest(digits, cell, where, againstReference: true);
            AssertSameBest(icons, cell, where, againstReference: true);
        }
        output.WriteLine($"{cells.Count} fixture cells checked against {digits.Templates.Count} digit and {icons.Templates.Count} icon templates");
    }

    /// <summary>
    /// The font-synthesised set (838 templates) with the harvested ones: every fixture cell, every synthetic shape and
    /// every fourth font template itself as a probe; prefilter against exhaustive everywhere, and against the original
    /// algorithm on every fixture cell of a labelled tag (the original is too slow for all of them).
    /// Opt-in (slow: about 3 min in Debug, under 30 s in Release). Run with
    /// MINING_SLOW=1 dotnet test tests/Mining.Reader.Tests -c Release --filter GlyphMatchingTests.
    /// </summary>
    [SlowFact(fonts: true)]
    public void Best_is_unchanged_with_font_synthesised_templates()
    {
        var root = FixtureFactAttribute.ProjectRoot()!;
        var set = Union(TemplateSet.Load(Path.Combine(root, "fixtures", "templates", "digits")),
            FontGlyphSynth.Digits(FontsFactAttribute.FontsFolder()!));
        var cells = FixtureCells();
        var referenced = 0;
        foreach (var (where, cell) in cells)
        {
            // Labelled tags sit near the screen centre (x 1880-1900, y 805-835 at the reference height).
            var labelled = where.Contains(" x1 18", StringComparison.Ordinal) && !where.EndsWith("icon", StringComparison.Ordinal);
            AssertSameBest(set, cell, where, againstReference: labelled);
            if (labelled) referenced++;
        }
        var synthetic = SyntheticMasks().Concat(set.Templates.Where((_, i) => i % 4 == 0).Select(t => t.Pixels)).ToList();
        for (var i = 0; i < synthetic.Count; i++)
            AssertSameBest(set, synthetic[i], $"synthetic probe {i}", againstReference: false);
        output.WriteLine($"{cells.Count} fixture cells ({referenced} also against the original) and {synthetic.Count} synthetic probes, {set.Templates.Count} templates");
        Assert.True(referenced >= 40, $"only {referenced} labelled-tag cells compared with the original");
    }
}
