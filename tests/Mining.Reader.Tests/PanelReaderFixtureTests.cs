using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Panel;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>Fixtures present and Windows text recognition available; skips cleanly otherwise.</summary>
public sealed class PanelOcrFixtureFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> WhyNoOcr = new(() =>
    {
        using var reader = new Mining.Reader.Ocr.OcrTextReader();
        return reader.Available ? null : $"Windows text recognition unavailable: {reader.Warning}";
    });

    public PanelOcrFixtureFactAttribute()
    {
        if (new FixtureFactAttribute().Skip is { } why) Skip = why;
        else if (WhyNoOcr.Value is { } noOcr) Skip = noOcr;
    }
}

/// <summary>Fixtures and the Blender Pro fonts present; skips cleanly otherwise.</summary>
public sealed class FontsFixtureFactAttribute : FactAttribute
{
    public FontsFixtureFactAttribute()
    {
        if (new FixtureFactAttribute().Skip is { } why) Skip = why;
        else if (FontsFactAttribute.FontsFolder() is null) Skip = "Blender Pro fonts not in tools/webfonts";
    }
}

/// <summary>Fixtures, the Blender Pro fonts and Windows text recognition all present; skips cleanly otherwise.</summary>
public sealed class PanelOcrFontsFixtureFactAttribute : FactAttribute
{
    public PanelOcrFontsFixtureFactAttribute()
    {
        if (new PanelOcrFixtureFactAttribute().Skip is { } why) Skip = why;
        else if (FontsFactAttribute.FontsFolder() is null) Skip = "Blender Pro fonts not in tools/webfonts";
    }
}

/// <summary>
/// The template panel reader on the user's own screenshots (fixtures/screens) with templates harvested
/// from them (fixtures/templates/panel-argo from the Argo MOLE panels snip-*, fixtures/templates/panel-hyun
/// from the provisionally labelled Gatac Hyun panels). Both are git-ignored, so these skip on a clean
/// checkout.
/// <para>
/// Honest limits: the Argo gate is self-trained (templates come from the same three panels it
/// scores; see <see cref="Fixtures_ArgoLeaveOnePanelOut_ReadsNoPanel_WrongOreCheckVacuous"/> for the held-out check),
/// two of the three show the same rock, and none shows a green EASY badge (only the Hyun panels do).
/// </para>
/// </summary>
public class PanelReaderFixtureTests(ITestOutputHelper output)
{
    private const string ArgoPrefix = "snip-";
    private static readonly string[] HyunPanels =
        ["capture-20261203-044605", "capture-20261203-044616", "capture-20261203-045042", "capture-20261203-045058", "capture-20261203-045110"];

    private static string Screens => FixtureFactAttribute.ScreensDirectory()!;

    private static TemplatePanelReader Reader(string set)
    {
        var folder = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", set);
        var chars = TemplateSet.Load(folder);
        Assert.True(chars.Templates.Count > 0, $"no templates in {folder}: run ReaderEval harvest-panel first");
        return new TemplatePanelReader(chars);
    }

    private static IEnumerable<(string Name, Expected Expected)> Labelled(Func<string, bool> keep) =>
        Directory.EnumerateFiles(Screens, "*.expected.json").Order(StringComparer.OrdinalIgnoreCase)
            .Select(json => (Name: Path.GetFileName(json)[..^".expected.json".Length], Json: json))
            .Where(p => keep(p.Name))
            .Select(p => (p.Name, Expected.Load(p.Json)));

    /// <summary>Reads through the scale-aware wrapper, as the app does.</summary>
    private static PanelReading? Read(TemplatePanelReader reader, string name, Expected expected)
    {
        var frame = FrameLoader.FromPng(Path.Combine(Screens, name + ".png"));
        var height = expected.ScreenHeight ?? frame.Height;
        return new ScaleAwarePanelReader(reader, _ => height).Read(frame);
    }

    private List<(string Name, Expected Expected, PanelReading? Read)> ReadAll(TemplatePanelReader reader, Func<string, bool> keep)
    {
        var results = new List<(string, Expected, PanelReading?)>();
        foreach (var (name, expected) in Labelled(keep).Where(l => l.Expected.Panel is not null))
        {
            var read = Read(reader, name, expected);
            results.Add((name, expected, read));
            output.WriteLine($"{name}: {(read is null ? "no panel" : read.TotalScu is null ? $"UNCLEAR ({reader.LastUnclearReason})" : "read")}"
                + (read is null ? "" : $", badge {read.Badge} (want {expected.Panel!.Badge}), rows {string.Join("; ", read.Rows.Select(r => $"{r.Percent} {r.OreText} {r.Quality}"))}, min {read.MinConfidence:0.000}"));
            foreach (var line in reader.LastLines) output.WriteLine("    | " + PanelText.Describe(line));
        }
        return results;
    }

    private static EvalReport Score(IEnumerable<(string Name, Expected Expected, PanelReading? Read)> results) =>
        EvalScorer.Score(results.Select(r => (r.Expected with { Pings = [] }, (IReadOnlyList<PingReading>)[], r.Read)).ToList(), OreCatalog.Default);

    /// <summary>
    /// Argo panels, SELF-TRAINED (the templates come from these three panels): asserts safety only, no
    /// wrong ore, no wrong value (mass, SCU, or a right ore with a wrong percent or quality), and the
    /// badge right on every panel (Unknown where none is shown). The exact-row rate and the refusals are
    /// printed, not asserted: the 95 % row gate is ReaderEval's and is reported, refusals being safe.
    /// </summary>
    [FixtureFact]
    public void Fixtures_ArgoPanels_SelfTrained_NoWrongOreOrValue_BadgesRight()
    {
        output.WriteLine("SELF-TRAINED: the Argo templates were harvested from these three panels");
        var results = ReadAll(Reader("panel-argo"), n => n.StartsWith(ArgoPrefix, StringComparison.Ordinal));
        var report = Score(results);
        var wrong = results.Sum(r => EvalScorer.PanelWrongOre(r.Expected.Panel!, r.Read, OreCatalog.Default));
        var badges = results.Count(r => r.Read is not null && EvalScorer.BadgeMatches(r.Expected.Panel!.Badge, r.Read.Badge));
        var refused = results.Count(r => r.Read?.TotalScu is null);
        output.WriteLine($"SELF-TRAINED rows exact {report.PanelRowsExact}/{report.PanelRowsExpected} (reported, not asserted; ReaderEval gate is {EvalScorer.GatePercent} %), "
            + $"panels refused (Unclear or not found) {refused}/{results.Count}, wrong ore {wrong}, wrong value {report.PanelWrongValue}, badge {badges}/{results.Count}");
        foreach (var m in report.Misses) output.WriteLine(m);

        Assert.Equal(3, results.Count);
        // Not vacuous: at least one panel was actually read (not refused), so the safety checks bite.
        var read = results.Count(r => r.Read?.TotalScu is not null);
        Assert.True(read >= 1, $"no Argo panel read (refused {refused}/{results.Count}): the safety checks would be vacuous");
        Assert.Equal(0, wrong);
        Assert.Equal(0, report.PanelWrongValue);
        Assert.Equal(results.Count, badges);
    }

    /// <summary>With the Argo set and the shipped catalog, no vocabulary name is refused for untrained letters.</summary>
    [FixtureFact]
    public void Fixtures_ArgoSet_DefaultCatalog_HasNoUnsafeNames()
    {
        var reader = Reader("panel-argo");
        output.WriteLine(reader.LetterWarning ?? "every vocabulary letter trained");

        Assert.Empty(reader.UnsafeNames);
    }

    /// <summary>
    /// Brute force, independent of <see cref="TemplatePanelReader.UnsafeNames"/>: in every vocabulary
    /// name, replacing any one or two untrained letters by any trained characters never gives another vocabulary
    /// name, so an untrained glyph read as a trained one cannot turn one ore into another.
    /// </summary>
    [FixtureFact]
    public void Fixtures_ArgoSet_UntrainedLetterSubstitution_NeverReachesAnotherName()
    {
        var chars = TemplateSet.Load(Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", "panel-argo"));
        var trained = chars.TrainedNames.Where(n => n.Length == 1).Select(n => n[0]).ToList();
        var vocabulary = OreCatalog.Default.Ores.SelectMany(o => new[] { o.Name.ToUpperInvariant(), o.Name.ToUpperInvariant() + "(RAW)", o.Name.ToUpperInvariant() + "(ORE)" })
            .Append("INERTMATERIALS")
            .Concat(OreCatalog.PanelAliases.Keys.Select(a => a.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant()))
            .ToHashSet(StringComparer.Ordinal);
        var substitutions = 0;

        foreach (var name in vocabulary)
            for (var i = 0; i < name.Length; i++)
            {
                if (trained.Contains(name[i])) continue;
                foreach (var t in trained)
                {
                    var misread = name[..i] + t + name[(i + 1)..];
                    substitutions++;
                    Assert.False(vocabulary.Contains(misread), $"{name} with '{name[i]}' read as '{t}' is {misread}");
                    // And a second untrained letter further on read as any trained character too.
                    for (var j = i + 1; j < name.Length; j++)
                    {
                        if (trained.Contains(name[j])) continue;
                        foreach (var u in trained)
                        {
                            var twice = misread[..j] + u + misread[(j + 1)..];
                            substitutions++;
                            Assert.False(vocabulary.Contains(twice), $"{name} with '{name[i]}' read as '{t}' and '{name[j]}' as '{u}' is {twice}");
                        }
                    }
                }
            }
        output.WriteLine($"{substitutions} substitutions checked");
        Assert.True(substitutions > 0);
    }

    /// <summary>Every Argo panel reading that is not a refusal (Unclear or no panel) passes PanelValidator; refusals are counted and printed.</summary>
    [FixtureFact]
    public void Fixtures_ArgoPanels_EveryReadingNotRefused_PassesValidation()
    {
        var results = ReadAll(Reader("panel-argo"), n => n.StartsWith(ArgoPrefix, StringComparison.Ordinal));
        var read = results.Where(r => r.Read?.TotalScu is not null).ToList();
        output.WriteLine($"read {read.Count}, refused {results.Count - read.Count} of {results.Count}");

        Assert.Equal(3, results.Count);
        Assert.True(read.Count >= 1, "no Argo panel read: the validation check would be vacuous");
        foreach (var (name, _, reading) in read)
        {
            var v = PanelValidator.Validate(reading!, OreCatalog.Default);
            Assert.True(v.IsValid, $"{name}: {v.Reason}");
        }
    }

    /// <summary>Every labelled frame without a panel (far scans, ping-only captures) reads no panel, with either template set.</summary>
    [FixtureFact]
    public void Fixtures_NoPanelFrameReturnsNull()
    {
        var argo = Reader("panel-argo");
        var hyun = Reader("panel-hyun");
        var frames = Labelled(_ => true).Where(l => l.Expected.Panel is null).ToList();

        Assert.NotEmpty(frames);
        foreach (var (name, expected) in frames)
        {
            Assert.True(Read(argo, name, expected) is null, $"{name}: a panel was read with the Argo set");
            Assert.True(Read(hyun, name, expected) is null, $"{name}: a panel was read with the Hyun set");
        }
    }

    /// <summary>
    /// Hyun panels (provisional labels, own template set), reported separately from the Argo gate. Checked:
    /// every panel is found and its badge read (EASY on the Raw Ice panels). No row is gated yet: every
    /// Hyun panel reads Unclear (digits 1 2 3 5 6 7 9 have no Hyun template), so the zero wrong ores and
    /// wrong values asserted here are VACUOUS and are no evidence of safety.
    /// </summary>
    [FixtureFact]
    public void Fixtures_Hyun_BadgesOnly_NoRowGatedYet_WrongOreCheckVacuous()
    {
        output.WriteLine("SELF-TRAINED and PROVISIONAL: the Hyun templates were harvested from these panels' provisional labels");
        var results = ReadAll(Reader("panel-hyun"), n => HyunPanels.Contains(n));
        var report = Score(results);
        output.WriteLine($"rows exact {report.PanelRowsExact}/{report.PanelRowsExpected}");
        output.WriteLine($"read cleanly: {results.Count(r => r.Read?.TotalScu is not null)} of {results.Count} (when 0, the wrong-ore and wrong-value checks below are vacuous)");
        foreach (var m in report.Misses) output.WriteLine(m);

        Assert.Equal(HyunPanels.Length, results.Count);
        foreach (var (name, expected, read) in results)
        {
            Assert.True(read is not null, $"{name}: no panel");
            Assert.True(EvalScorer.BadgeMatches(expected.Panel!.Badge, read.Badge), $"{name}: badge {read.Badge}, want {expected.Panel.Badge}");
            Assert.Equal(0, EvalScorer.PanelWrongOre(expected.Panel, read, OreCatalog.Default));
            Assert.Equal(0, EvalScorer.PanelWrongValue(expected.Panel, read, OreCatalog.Default));
        }
        Assert.Equal(3, results.Count(r => r.Read!.Badge == Badge.Easy));
    }

    private static readonly Lazy<Mining.Reader.Ocr.OcrTextReader> Ocr = new(() => new Mining.Reader.Ocr.OcrTextReader());

    /// <summary>Both harvested sets (Argo and Hyun) as one.</summary>
    private static TemplateSet Harvested()
    {
        var union = new TemplateSet();
        foreach (var set in new[] { "panel-argo", "panel-hyun" })
            foreach (var t in TemplateSet.Load(Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", set)).Templates)
                union.Add(t);
        Assert.True(union.Templates.Count > 0, "no panel templates: run ReaderEval harvest-panel first");
        return union;
    }

    /// <summary>The two-reader panel reader: both harvested sets (Argo and Hyun) as one, and Windows OCR.</summary>
    private static TemplatePanelReader TwoReaders() => new(Harvested(), new TemplateSet(), Ocr.Value);

    private sealed class NoOcr : IPanelTextSource
    {
        public bool Available => false;
        public string? Warning => "OCR switched off for the test";
        public int Calls { get; private set; }

        public IReadOnlyList<string> Read(Mining.Core.Pipeline.Frame f, IReadOnlyList<PanelOcrItem> items)
        {
            Calls++;
            return items.Select(_ => "").ToList();
        }
    }

    /// <summary>
    /// With OCR unavailable, the two-reader reader with the font-synthesised panel set present reads every labelled panel
    /// exactly as the v1 reader over the harvested sets alone (same reading, rows, confidence and reason): the synthetic
    /// set never decides anything without OCR.
    /// </summary>
    [FontsFixtureFact]
    public void Fixtures_OcrUnavailable_WithSyntheticSet_ReadsEveryPanelAsV1OverTheHarvestedSets()
    {
        var harvested = Harvested();
        var synthetic = FontGlyphSynth.Panel(FontsFactAttribute.FontsFolder()!, TemplatePanelReader.SyntheticCharacters());
        Assert.True(synthetic.Templates.Count > 0);
        var v1 = new TemplatePanelReader(harvested);
        var ocr = new NoOcr();
        var reader = new TemplatePanelReader(harvested, synthetic, ocr);

        var frames = Labelled(_ => true).Where(l => l.Expected.Panel is not null).ToList();
        var panels = 0;
        foreach (var (name, expected) in frames)
        {
            var want = Read(v1, name, expected);
            var got = Read(reader, name, expected);
            SameReading.Assert(want, got, name);
            if (v1.LastUnclearReason is { } why)
                Assert.Equal($"{TemplatePanelReader.OcrUnavailable}, read by templates alone (v1): {why}", reader.LastUnclearReason);
            else
                Assert.Null(reader.LastUnclearReason);
            panels++;
            output.WriteLine($"{name}: {(want is null ? "no panel" : want.TotalScu is null ? $"Unclear ({v1.LastUnclearReason})" : $"read, {want.Rows.Count} rows")} (both)");
        }

        Assert.Equal(8, panels);
        Assert.Equal(0, ocr.Calls);
    }

    /// <summary>
    /// Two readers on every labelled panel (Argo snips and the provisional Hyun panels, 045110 included): every panel
    /// is found, and no row, mass or SCU is wrong. A badge read as Unknown is counted and printed (it raises no alert);
    /// any other badge must equal its label. Refusals are printed, not asserted.
    /// </summary>
    [PanelOcrFixtureFact]
    public void Fixtures_TwoReaders_EveryPanelFound_NoWrongOreOrValue()
    {
        var reader = TwoReaders();
        var results = ReadAll(reader, n => n.StartsWith(ArgoPrefix, StringComparison.Ordinal) || HyunPanels.Contains(n));
        var report = Score(results);
        var unknownBadges = results.Count(r => r.Read is { Badge: Badge.Unknown });
        output.WriteLine($"two readers: rows exact {report.PanelRowsExact}/{report.PanelRowsExpected}, panels read {results.Count(r => r.Read?.TotalScu is not null)}/{results.Count}, wrong value {report.PanelWrongValue}, badges Unknown {unknownBadges}/{results.Count}");

        Assert.Equal(8, results.Count);
        foreach (var (name, expected, read) in results)
        {
            Assert.True(read is not null, $"{name}: no panel");
            Assert.True(expected.Panel is not null, $"{name}: no panel label");
            if (read.TotalScu is not null) Assert.True(PanelValidator.Validate(read, OreCatalog.Default).IsValid, $"{name}: an invalid reading was not refused");
            Assert.Equal(0, EvalScorer.PanelWrongOre(expected.Panel, read, OreCatalog.Default));
            Assert.Equal(0, EvalScorer.PanelWrongValue(expected.Panel, read, OreCatalog.Default));
            if (read.Badge != Badge.Unknown)
                Assert.True(EvalScorer.BadgeMatches(expected.Panel.Badge, read.Badge), $"{name}: badge {read.Badge}, want {expected.Panel.Badge}");
        }
        Assert.Equal(0, report.PanelWrongValue);
    }

    /// <summary>
    /// The two-reader scorecard with the font-synthesised panel set added to both harvested sets (Task 5b), on all 8
    /// labelled panels. Asserted: every panel found, no wrong row, no wrong ore, no wrong value, badges right. Correct
    /// and refused rows are measured and printed, not asserted (refusing is safe; no read is forced). Measured at the
    /// time of writing: 0 correct / 29 refused / 0 wrong. Since Task 6c OCR's 'ø', 'S' and 'B' count as 0, 5 and 8 in
    /// numbers; the Argo panels are still refused by OCR reading nothing (a quality 0, a mass) or a template '?' (a percent),
    /// the Hyun panels by the templates (synthetic glyphs score 0.6-0.75 against the Hyun's 9-10 px text, under the 0.85
    /// floor). So the no-wrong-row check holds on refusals only today.
    /// </summary>
    [PanelOcrFontsFixtureFact]
    public void Fixtures_TwoReaders_WithSyntheticPanelSet_NoWrongRow()
    {
        var harvested = Harvested();
        var synthetic = FontGlyphSynth.Panel(FontsFactAttribute.FontsFolder()!, TemplatePanelReader.SyntheticCharacters());
        var reader = new TemplatePanelReader(harvested, synthetic, Ocr.Value);
        output.WriteLine($"{harvested.Templates.Count} harvested + {synthetic.Templates.Count} synthetic templates");

        var results = ReadAll(reader, n => n.StartsWith(ArgoPrefix, StringComparison.Ordinal) || HyunPanels.Contains(n));
        var report = Score(results);
        var readRows = results.Sum(r => r.Read is null ? 0 : r.Read.Rows.Count);
        var wrongRows = readRows - report.PanelRowsExact;
        output.WriteLine($"two readers + synthetic panel set (measured): rows correct {report.PanelRowsExact} / refused {report.PanelRowsExpected - readRows} / wrong {wrongRows} of {report.PanelRowsExpected}");

        Assert.Equal(8, results.Count);
        Assert.Equal(29, report.PanelRowsExpected);
        Assert.Equal(0, wrongRows);
        foreach (var (name, expected, read) in results)
        {
            Assert.True(read is not null, $"{name}: no panel");
            if (read.TotalScu is not null) Assert.True(PanelValidator.Validate(read, OreCatalog.Default).IsValid, $"{name}: an invalid reading was not refused");
            Assert.Equal(0, EvalScorer.PanelWrongOre(expected.Panel!, read, OreCatalog.Default));
            Assert.Equal(0, EvalScorer.PanelWrongValue(expected.Panel!, read, OreCatalog.Default));
            if (read.Badge != Badge.Unknown)
                Assert.True(EvalScorer.BadgeMatches(expected.Panel!.Badge, read.Badge), $"{name}: badge {read.Badge}, want {expected.Panel.Badge}");
        }
    }

    /// <summary>
    /// The OCR tuning (Task 5b) on the labelled row values (each row's percent and quality, from the .panel.txt
    /// transcriptions), every field cropped as the reader crops it: OCR says the label for more of them than with the
    /// Task 5 preset (one copy of each crop, no ink floor). Measured at the time of writing (Windows OCR en-US): 22 of 58
    /// with the Task 5 preset, 35 with the shipped one. Asserted: at least 10 more (OCR versions differ between PCs).
    /// </summary>
    [PanelOcrFixtureFact]
    public void Fixtures_PanelOcr_ShippedPreset_ReadsMoreRowValuesThanTask5()
    {
        var oldPreset = new OcrPanelText(Ocr.Value) { Repeat = 1, InkFloor = 0 };
        var newPreset = new OcrPanelText(Ocr.Value);
        int total = 0, agreeOld = 0, agreeNew = 0;
        foreach (var labels in Directory.EnumerateFiles(Screens, "*.panel.txt").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(labels)[..^".panel.txt".Length];
            var expected = Expected.Load(Path.Combine(Screens, name + ".expected.json"));
            var raw = FrameLoader.FromPng(Path.Combine(Screens, name + ".png"));
            var frame = FrameNormalizer.ToReference(raw, expected.ScreenHeight ?? raw.Height).Frame;
            var layout = Assert.Single(PanelLocator.Find(PanelLocator.Analyse(frame), TemplatePanelReader.SearchMinScale * TemplatePanelReader.ReferenceCapHeight,
                TemplatePanelReader.SearchMaxScale * TemplatePanelReader.ReferenceCapHeight));
            var text = PanelHarvester.LoadLabels(labels);
            var items = new List<PanelOcrItem>();
            var truths = new List<(string Percent, string Quality, int First, int Last)>();
            var afterComposition = false;
            for (var i = 0; i < layout.Lines.Count; i++)
            {
                var label = i + 1 < text.Count ? text[i + 1].Trim() : "-";
                var tokens = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var fields = TemplatePanelReader.GeometricFields(layout.Lines[i]);
                var first = items.Count;
                foreach (var (x0, x1) in fields)
                    items.Add(new PanelOcrItem(new Mining.Core.Reading.PixelRect(x0, layout.Lines[i].Bounds.Y, x1 - x0 + 1, layout.Lines[i].Bounds.Height)));
                if (tokens.Length > 0 && tokens[0] == "COMPOSITION") afterComposition = true;
                else if (afterComposition && tokens.Length >= 3 && tokens[0].EndsWith('%') && fields.Count >= 2)
                    truths.Add((tokens[0], tokens[^1], first, items.Count - 1));
            }
            foreach (var (preset, isNew) in new[] { (oldPreset, false), (newPreset, true) })
            {
                var said = preset.Read(frame, items);
                var agree = truths.Sum(t =>
                    (TemplatePanelReader.Disagreement(t.Percent, said[t.First].Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), "") is null ? 1 : 0)
                    + (TemplatePanelReader.Disagreement(t.Quality, said[t.Last], "") is null ? 1 : 0));
                if (isNew) agreeNew += agree;
                else agreeOld += agree;
            }
            total += 2 * truths.Count;
        }
        output.WriteLine($"row percents and qualities: {total}; OCR says the label: Task 5 preset {agreeOld}, shipped preset {agreeNew}");

        Assert.Equal(58, total);
        Assert.True(agreeNew >= agreeOld + 10, $"shipped preset {agreeNew}, Task 5 preset {agreeOld}");
    }

    /// <summary>
    /// Each Argo panel read with templates harvested from the other two only. Two panels show the same
    /// rock (030422, 033009), so 034833 is the one held-out result on a rock the templates never saw;
    /// 030422 is also drawn in a narrower glyph style than the other two. Gated only on safety: a
    /// held-out panel may read Unclear, never a wrong ore or value. Today every held-out panel reads
    /// no panel at all, so these checks are VACUOUS: they are no evidence that a held-out panel is safe.
    /// </summary>
    [FixtureFact]
    public void Fixtures_ArgoLeaveOnePanelOut_ReadsNoPanel_WrongOreCheckVacuous()
    {
        var labels = Directory.EnumerateFiles(Screens, ArgoPrefix + "*.panel.txt").Order(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Equal(3, labels.Count);
        var panels = labels.Select(l =>
        {
            var name = Path.GetFileName(l)[..^".panel.txt".Length];
            var expected = Expected.Load(Path.Combine(Screens, name + ".expected.json"));
            var frame = FrameLoader.FromPng(Path.Combine(Screens, name + ".png"));
            var normalized = FrameNormalizer.ToReference(frame, expected.ScreenHeight ?? frame.Height).Frame;
            return (Name: name, Expected: expected, Labelled: new PanelHarvester.Labelled(name, normalized, PanelHarvester.LoadLabels(l)));
        }).ToList();

        var totalExact = 0;
        var totalRows = 0;
        for (var i = 0; i < panels.Count; i++)
        {
            var reader = new TemplatePanelReader(PanelHarvester.Harvest(panels.Where((_, j) => j != i).Select(p => p.Labelled)));
            var read = reader.Read(panels[i].Labelled.Frame);
            var report = Score([(panels[i].Name, panels[i].Expected, read)]);
            totalExact += report.PanelRowsExact;
            totalRows += report.PanelRowsExpected;
            output.WriteLine($"{panels[i].Name} held out: {(read is null ? "no panel" : read.TotalScu is null ? $"UNCLEAR ({reader.LastUnclearReason})" : "read")}, rows {report.PanelRowsExact}/{report.PanelRowsExpected}"
                + (reader.IncompleteWarning is { } w ? $" ({w})" : ""));
            foreach (var line in reader.LastLines) output.WriteLine("    | " + PanelText.Describe(line));

            Assert.Equal(0, EvalScorer.PanelWrongOre(panels[i].Expected.Panel!, read, OreCatalog.Default));
            Assert.Equal(0, EvalScorer.PanelWrongValue(panels[i].Expected.Panel!, read, OreCatalog.Default));
        }
        output.WriteLine($"leave-one-panel-out rows exact {totalExact}/{totalRows} (no panel read: the wrong-ore and wrong-value checks are vacuous)");
    }
}
