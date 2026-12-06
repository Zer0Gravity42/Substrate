using System.Text;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.Reader.Tests;

/// <summary>The template panel reader on synthetic pixel-art panels (see <see cref="SyntheticPanel"/>).</summary>
public class TemplatePanelReaderTests
{
    /// <summary>A training panel that holds every digit (the 9 in its instability), '.', '%', ':', parentheses and the label letters.</summary>
    private static readonly SyntheticPanel.Content Training = SyntheticPanel.Default() with { Instability = "219.07" };

    private static readonly Lazy<TemplateSet> Trained = new(() =>
    {
        var p = new SyntheticPanel(900, 520);
        p.Draw(120, 40, Training);
        var log = new List<string>();
        var set = PanelHarvester.Harvest([new PanelHarvester.Labelled("training", p.Frame, SyntheticPanel.Labels(Training))], log);
        Assert.All(log.Where(l => !l.StartsWith("highest score", StringComparison.Ordinal)), l => Assert.Contains("paired", l, StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains("NOT paired", StringComparison.Ordinal));
        return set;
    });

    /// <summary>The training panel drawn at HUD scale 0.7 (header cap height 10 px, as on the Gatac Hyun), harvested.</summary>
    private static readonly Lazy<TemplateSet> TrainedAt70 = new(() =>
    {
        var p = new SyntheticPanel(900, 520);
        p.Draw(120, 40, Training);
        return PanelHarvester.Harvest([new PanelHarvester.Labelled("training at 0.7", SyntheticScale.Render(p.Frame, 0.7), SyntheticPanel.Labels(Training))]);
    });

    private static TemplateSet Without(params string[] names)
    {
        var set = new TemplateSet();
        foreach (var t in Trained.Value.Templates.Where(t => !names.Contains(t.Name)))
            set.Add(t);
        return set;
    }

    private static PanelReading? Read(SyntheticPanel.Content c, TemplateSet? set = null, int width = 1200, int x = 300, int y = 60, OreCatalog? catalog = null)
    {
        var p = new SyntheticPanel(width, 560);
        p.Draw(x, y, c);
        return new TemplatePanelReader(set ?? Trained.Value, catalog: catalog).Read(p.Frame);
    }

    [Fact]
    public void Harvest_TrainsEveryPanelCharacter()
    {
        var reader = new TemplatePanelReader(Trained.Value);
        Assert.Null(reader.IncompleteWarning);
        Assert.Empty(reader.MissingCharacters);
    }

    [Fact]
    public void Reads_SyntheticPanel_Exactly()
    {
        var p = Read(SyntheticPanel.Default());

        Assert.NotNull(p);
        Assert.Equal(21832, p.MassKg);
        Assert.Equal(68, p.ResistancePct);
        Assert.Equal(214.07, p.Instability);
        Assert.Equal(14.74, p.TotalScu);
        Assert.Equal(Badge.Easy, p.Badge);
        Assert.Equal(
            [(14.41, "SAVRILIUM (ORE)", 636), (34.66, "SAVRILIUM (ORE)", 322), (5.40, "GOLD (ORE)", 553), (45.51, "INERT MATERIALS", 0)],
            p.Rows.Select(r => (r.Percent, r.OreText, r.Quality)));
        Assert.True(PanelValidator.Validate(p, OreCatalog.Default).IsValid);
        Assert.InRange(p.MinConfidence, TemplatePanelReader.ConfidenceFloor, 1.0);
    }

    [Theory]
    [InlineData(700, 20, 10)]
    [InlineData(1200, 820, 200)]
    [InlineData(3840, 2600, 30)]
    public void Reads_PanelAnywhere_InAFrameOfAnyWidth(int width, int x, int y)
    {
        var p = Read(SyntheticPanel.Default(), width: width, x: x, y: y);

        Assert.NotNull(p);
        Assert.Equal(14.74, p.TotalScu);
        Assert.Equal(4, p.Rows.Count);
        Assert.InRange(p.Bounds.X, x - 40, x);
        Assert.Contains(p.Rows, r => r.Bounds.X >= x && r.Bounds.X < x + 10);
    }

    [Fact]
    public void Badge_RedFill_IsImpossible_NoBox_IsUnknown_OtherFill_IsOther()
    {
        Assert.Equal(Badge.Impossible, Read(SyntheticPanel.Default() with { BadgeFill = SyntheticPanel.RedFill })!.Badge);
        Assert.Equal(Badge.Unknown, Read(SyntheticPanel.Default() with { BadgeFill = null })!.Badge);
        Assert.Equal(Badge.Other, Read(SyntheticPanel.Default() with { BadgeFill = SyntheticPanel.YellowFill })!.Badge);
    }

    [Fact]
    public void Badge_GreenFill_IsEasy_WithItsBox()
    {
        var p = Read(SyntheticPanel.Default(), x: 300, y: 60)!;

        Assert.Equal(Badge.Easy, p.Badge);
        Assert.Equal(18, p.BadgeBounds.Height);
        Assert.InRange(p.BadgeBounds.X, 295, 298);
    }

    [Fact]
    public void NoHeader_ReturnsNull()
    {
        var p = new SyntheticPanel(900, 300);
        p.Text(100, 100, "MASS: 21832", SyntheticPanel.Orange);
        p.Text(100, 124, "COMPOSITION 14.74 SCU", SyntheticPanel.Orange);

        Assert.Null(new TemplatePanelReader(Trained.Value).Read(p.Frame));
    }

    [Fact]
    public void HeaderThatDoesNotRead_ReturnsNull()
    {
        Assert.Null(Read(SyntheticPanel.Default(), new TemplateSet()));
        Assert.Null(Read(SyntheticPanel.Default(), Without("U")));
    }

    [Fact]
    public void MissingDigitTemplate_ReadsUnclear_WithNoRows()
    {
        var reader = new TemplatePanelReader(Without("9"));
        Assert.Equal(["9"], reader.MissingCharacters);

        var p = Read(SyntheticPanel.Default(), Without("9"))!;

        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
        Assert.False(PanelValidator.Validate(p, OreCatalog.Default).IsValid);
    }

    [Fact]
    public void UnreadableGlyph_ReadsUnclear_NeverGuessed()
    {
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        // Smudge the first row's quality "636": its middle digit becomes a solid block no template matches.
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight;
        var qualityX = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10 - SyntheticPanel.TextWidth("636");
        p.Fill(qualityX + 12, rowY, 10, SyntheticPanel.GlyphHeight, SyntheticPanel.Orange);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.True(read.MinConfidence < TemplatePanelReader.ConfidenceFloor);
        Assert.Contains("row 1", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void LetterWithNoTemplate_NeverYieldsAValidPanel()
    {
        // No 'G' template: the G of GOLD reads '?' (Unclear) or as another letter, giving a name outside
        // the vocabulary that the validator rejects. Either way no SCU is shown and no ore is guessed.
        var p = Read(SyntheticPanel.Default(), Without("G"))!;

        Assert.False(PanelValidator.Validate(p, OreCatalog.Default).IsValid);
        Assert.DoesNotContain(p.Rows, r => OreCatalog.Default.ResolvePanelName(r.OreText).Ore?.Name == "Gold");
    }

    [Fact]
    public void NameOutsideTheVocabulary_IsKeptAsRead_AndTheValidatorRejectsThePanel()
    {
        var c = SyntheticPanel.Default(("14.41%", "SAVRILIUM (ORE)", "636"), ("34.66%", "BOLD (ORE)", "322"), ("50.93%", "INERT MATERIALS", "0"));

        var p = Read(c)!;

        Assert.Equal("BOLD (ORE)", p.Rows[1].OreText);
        var v = PanelValidator.Validate(p, OreCatalog.Default);
        Assert.False(v.IsValid);
        Assert.Contains("Unknown ore name", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NameAnotherOreCouldBeMisreadAs_ThroughAnUntrainedLetter_ReadsUnclear()
    {
        // "GOLQ" differs from "GOLD" only in a letter with no template: a GOLQ glyph could read as D.
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Golq", "signature": 2 }, { "name": "Savrilium", "signature": 3 } ] }""";
        var catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        var reader = new TemplatePanelReader(Trained.Value, catalog: catalog);
        Assert.Contains("GOLD(ORE)", reader.UnsafeNames);
        Assert.DoesNotContain("SAVRILIUM(ORE)", reader.UnsafeNames);

        var p = Read(SyntheticPanel.Default(), catalog: catalog)!;

        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
    }

    [Fact]
    public void UntrainedVocabularyLetters_AreListed_AndRecordedAsAHealthWarning()
    {
        // The training panel has no H, Q, W, X or Z; the shipped catalog has HEPHAESTANITE, QUANTAINIUM,
        // "(RAW)", BEXALITE and QUARTZ.
        var health = new ReaderHealth();
        var reader = new TemplatePanelReader(Trained.Value, health);

        Assert.Equal(["H", "Q", "W", "X", "Z"], reader.UntrainedLetters);
        Assert.Equal(reader.LetterWarning, health.Snapshot().Warning);
        Assert.Contains("panel letter set incomplete: missing H Q W X Z", health.Snapshot().Warning, StringComparison.Ordinal);
        Assert.Empty(reader.UnsafeNames);
    }

    [Fact]
    public void MassWithALostDigit_ReadsUnclear_NeverAWrongValue()
    {
        // "21832" with its 8 not drawn: what is left reads "21" and "32", a glyph pitch too far apart.
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var massY = 60 + 34 + SyntheticPanel.LineStep;
        var pitch = 5 * SyntheticPanel.Scale + SyntheticPanel.Gap;
        p.Fill(300 + 150 + 2 * pitch, massY, pitch - SyntheticPanel.Gap, SyntheticPanel.GlyphHeight, SyntheticPanel.Sky);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.MassKg);
        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.Contains("mass", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void MassWithItsFirstDigitLost_ReadsUnclear()
    {
        // "21832" with its 2 not drawn reads "1832", one pitch right of the value column.
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var pitch = 5 * SyntheticPanel.Scale + SyntheticPanel.Gap;
        p.Fill(300 + 150, 60 + 34 + SyntheticPanel.LineStep, pitch - SyntheticPanel.Gap, SyntheticPanel.GlyphHeight, SyntheticPanel.Sky);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.MassKg);
        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.Contains("value column", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void QualityWithItsLastDigitLost_ReadsUnclear()
    {
        // The first row's quality "636" with its last 6 not drawn reads "63", a pitch short of the quality column.
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight;
        var qualityX = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10 - SyntheticPanel.TextWidth("636");
        var pitch = 5 * SyntheticPanel.Scale + SyntheticPanel.Gap;
        p.Fill(qualityX + 2 * pitch, rowY, pitch - SyntheticPanel.Gap, SyntheticPanel.GlyphHeight, SyntheticPanel.Sky);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.Contains("row 1", reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.True(reader.LastUnclearReason!.Contains("quality column", StringComparison.Ordinal), reader.LastUnclearReason);
    }

    [Fact]
    public void PercentWithItsFirstDigitLost_ReadsUnclear()
    {
        // The second row's "34.66%" with its 3 not drawn reads "4.66%", a pitch right of the percent column.
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight + SyntheticPanel.LineStep;
        p.Fill(300, rowY, 5 * SyntheticPanel.Scale, SyntheticPanel.GlyphHeight, SyntheticPanel.Sky);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.True(reader.LastUnclearReason!.Contains("percent column", StringComparison.Ordinal), reader.LastUnclearReason);
    }

    /// <summary>An O ring plus <paramref name="extra"/> pixels inside it: plus 4 scores about 0.95 against the ring, plus 12 about 0.87.</summary>
    private static bool[,] Ring(int extra)
    {
        var c = new bool[14, 10];
        for (var r = 0; r < 14; r++)
            for (var x = 0; x < 10; x++)
                c[r, x] = r < 2 || r > 11 || x < 2 || x > 7;
        for (var i = 0; i < extra; i++) c[2 + i / 6, 2 + i % 6] = true;
        return c;
    }

    private static PanelMatcher Pair(string a, string b, int extra)
    {
        var set = new TemplateSet();
        set.Add(new GlyphTemplate(a, Ring(0)));
        set.Add(new GlyphTemplate(b, Ring(extra)));
        return new PanelMatcher(set);
    }

    [Fact]
    public void LookalikeMargin_DigitPairsOnly_LettersKeepTheNormalMargin()
    {
        const double floor = TemplatePanelReader.ConfidenceFloor, margin = TemplatePanelReader.AmbiguityMargin;
        var o = Ring(0);
        var letters = Pair("O", "D", 4);
        var digits = Pair("0", "8", 4);
        var digitsApart = Pair("0", "8", 12);
        var mixed = Pair("0", "O", 4);

        // Every pair is a look-alike (above 0.81), and the ring wins by about 0.05 (0.13 for digitsApart).
        Assert.Contains(("O", "D"), letters.Lookalikes());
        Assert.Contains(("0", "8"), digits.Lookalikes());
        letters.Best(o, out var s, out var runnerUp);
        Assert.InRange(s - runnerUp, margin, PanelMatcher.LookalikeMargin);

        // A letter pair at +0.05 reads (a name: the vocabulary and the validator guard it).
        Assert.Equal("O", letters.Read(o, floor, margin, out _));
        // A digit pair at +0.05 is '?'; at +0.13 it reads.
        Assert.Null(digits.Read(o, floor, margin, out _));
        Assert.Equal("0", digitsApart.Read(o, floor, margin, out _));
        // A digit over a letter at +0.05 reads at the glyph, but needs the stricter margin in a numeric field.
        Assert.Equal("0", mixed.Read(o, floor, margin, out _, out var mixedRunnerUp, out _));
        Assert.True(mixed.NeedsLookalikeMargin("0", mixedRunnerUp, numericField: true));
        Assert.False(mixed.NeedsLookalikeMargin("0", mixedRunnerUp, numericField: false));
        Assert.False(letters.NeedsLookalikeMargin("O", "D", numericField: true));
    }

    [Fact]
    public void DigitLeadingALookalikeLetterByLessThanTheMargin_InANumericField_ReadsUnclear()
    {
        // The trained set plus an "O" made from the 0 template with 4 more pixels inside it: every 0 now
        // leads that O by about 0.05, enough for the 0.04 margin but not for a number.
        var zero = Trained.Value.Templates.First(t => t.Name == "0").Pixels;
        var fake = (bool[,])zero.Clone();
        int r0 = int.MaxValue, r1 = -1, c0 = int.MaxValue, c1 = -1;
        for (var r = 0; r < zero.GetLength(0); r++)
            for (var c = 0; c < zero.GetLength(1); c++)
                if (zero[r, c])
                {
                    r0 = Math.Min(r0, r); r1 = Math.Max(r1, r); c0 = Math.Min(c0, c); c1 = Math.Max(c1, c);
                }
        var added = 0;
        for (var r = r0 + 1; r < r1 && added < 4; r++)
            for (var c = c0 + 1; c < c1 && added < 4; c++)
                if (!fake[r, c])
                {
                    fake[r, c] = true;
                    added++;
                }
        var set = new TemplateSet();
        foreach (var t in Trained.Value.Templates) set.Add(t);
        set.Add(new GlyphTemplate("O", fake));
        var matcher = new PanelMatcher(set);
        matcher.Best(zero, out var s, out var runnerUp, out var runnerUpName);
        Assert.Equal("O", runnerUpName);
        Assert.InRange(s - runnerUp, TemplatePanelReader.AmbiguityMargin, PanelMatcher.LookalikeMargin);

        var reader = new TemplatePanelReader(set);
        var read = reader.Read(DrawDefault())!;

        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.True(reader.LastUnclearReason!.Contains("look-alike 'O'", StringComparison.Ordinal), reader.LastUnclearReason);
    }

    private static Mining.Core.Pipeline.Frame DrawDefault()
    {
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        return p.Frame;
    }

    [Fact]
    public void QualityWithALostDigit_ReadsUnclear()
    {
        // The first row's quality "636" with its middle 3 not drawn would otherwise read 66.
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight;
        var qualityX = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10 - SyntheticPanel.TextWidth("636");
        var pitch = 5 * SyntheticPanel.Scale + SyntheticPanel.Gap;
        p.Fill(qualityX + pitch, rowY, pitch - SyntheticPanel.Gap, SyntheticPanel.GlyphHeight, SyntheticPanel.Sky);

        var reader = new TemplatePanelReader(Trained.Value);
        var read = reader.Read(p.Frame)!;

        Assert.Null(read.TotalScu);
        Assert.Empty(read.Rows);
        Assert.Contains("row 1", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Harvest_MislabelledSample_IsRefused()
    {
        // The header's last S labelled as O: an S-shaped O template would clash with the S templates.
        var p = new SyntheticPanel(900, 520);
        p.Draw(120, 40, Training);
        var labels = SyntheticPanel.Labels(Training).ToList();
        labels[0] = "SCAN RESULTO";

        var e = Assert.Throws<PanelHarvestException>(() => PanelHarvester.Harvest([new PanelHarvester.Labelled("mislabelled", p.Frame, labels)]));

        Assert.True(e.Score >= PanelHarvester.MaxCrossScore);
        Assert.Equal(["O", "S"], new[] { e.Set.Templates[e.A].Name, e.Set.Templates[e.B].Name }.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Align_KeepsATrueGlyphWithALookalikeAboveTheReadingFloorLessMargin()
    {
        // In the 5x7 font O and D differ only at two corners (about 0.89 against each other), yet GOLD aligns.
        var p = new SyntheticPanel(900, 520);
        p.Draw(120, 40, Training);
        var gold = Assert.Single(PanelLocator.Find(PanelLocator.Analyse(p.Frame))).Lines[7];
        var o = gold.Glyphs.Single(g => g.Bounds.X == 120 + 90 + 5 * SyntheticPanel.Scale + SyntheticPanel.Gap);
        var matcher = new PanelMatcher(Trained.Value);
        var text = new PanelText(Trained.Value, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);

        Assert.True(matcher.ScoreFor(o.Cell, "D") > TemplatePanelReader.ConfidenceFloor - TemplatePanelReader.AmbiguityMargin);
        Assert.NotNull(text.Align(gold, "5.40% GOLD (ORE) 553", PanelHarvester.MinAlignScore));
    }

    [Fact]
    public void Align_RefusesAUnitAnotherCharacterMatchesBetter()
    {
        var p = new SyntheticPanel(900, 520);
        p.Draw(120, 40, Training);
        var mass = Assert.Single(PanelLocator.Find(PanelLocator.Analyse(p.Frame))).Lines[1];
        var text = new PanelText(Trained.Value, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);

        Assert.NotNull(text.Align(mass, "MASS: 21832", PanelHarvester.MinAlignScore));
        // The 8 labelled 0: its score as a 0 passes the alignment floor, but 8 matches it better.
        var eight = mass.Glyphs.Single(g => g.Bounds.X == 120 + 150 + 2 * (5 * SyntheticPanel.Scale + SyntheticPanel.Gap));
        var matcher = new PanelMatcher(Trained.Value);
        Assert.InRange(matcher.ScoreFor(eight.Cell, "0"), PanelHarvester.MinAlignScore, matcher.ScoreFor(eight.Cell, "8") - 0.01);
        Assert.Null(text.Align(mass, "MASS: 21032", PanelHarvester.MinAlignScore));
    }

    // ---- HUD scale: measured from the header's cap height, 0.6-1.5 of the reference ----

    private static (SyntheticPanel Panel, Mining.Core.Pipeline.Frame Frame) Drawn(SyntheticPanel.Content c, double scale = 1.0, int width = 1200, int height = 560, int x = 300, int y = 60)
    {
        var p = new SyntheticPanel(width, height);
        p.Draw(x, y, c);
        return (p, scale == 1.0 ? p.Frame : SyntheticScale.Render(p.Frame, scale));
    }

    [Fact]
    public void TemplatesAlone_SeventyPercentPanel_ReadsUnclear_WithoutReadingItsLines()
    {
        var (_, frame) = Drawn(SyntheticPanel.Default(), 0.7);
        // Templates harvested from a training panel drawn at the same 0.7 scale: they would read it, but with no second
        // reader a panel is read only at 0.9-1.1 (final review I2).
        var reader = new TemplatePanelReader(TrainedAt70.Value);
        var linesRead = 0;
        reader.LineReadStarted = () => Interlocked.Increment(ref linesRead);

        var p = reader.Read(frame);

        Assert.NotNull(p);
        Assert.InRange(reader.LastScale, 0.65, 0.8);
        Assert.Null(p.TotalScu);
        Assert.Null(p.MassKg);
        Assert.Empty(p.Rows);
        Assert.Contains($"outside {TemplatePanelReader.TemplateOnlyMinScale}-{TemplatePanelReader.TemplateOnlyMaxScale}", reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.Equal(Badge.Easy, p.Badge); // the badge is still read, by colour
        Assert.Equal(0, linesRead); // refused before the line read (final review I3)
    }

    [Fact]
    public void OcrUnavailable_SeventyPercentPanel_ReadsUnclear_AsTemplatesAlone()
    {
        var (reader, ocr, p) = TwoReaders(SyntheticPanel.Default(), scale: 0.7, set: TrainedAt70.Value, available: false);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.OcrUnavailable, reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.Contains($"outside {TemplatePanelReader.TemplateOnlyMinScale}-{TemplatePanelReader.TemplateOnlyMaxScale}", reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.Equal(0, ocr.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ValueLineCutByTheFrameRightEdge_ReadsUnclear(int which)
    {
        // The rule ends 8 px inside the frame; one value runs on past the frame's right edge.
        var ruleRight = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10;
        var width = ruleRight + 8;
        var pitch = 5 * SyntheticPanel.Scale + SyntheticPanel.Gap;
        while ((width - 1 - (300 + 150)) % pitch > pitch - SyntheticPanel.Gap - 2) width++; // the edge cuts through a glyph, not a gap
        var digits = new string('0', (width - (300 + 150)) / (5 * SyntheticPanel.Scale + SyntheticPanel.Gap) + 2);
        var c = which switch
        {
            0 => SyntheticPanel.Default() with { Mass = "21" + digits },
            1 => SyntheticPanel.Default() with { Resistance = "68" + digits + "%" },
            _ => SyntheticPanel.Default() with { Instability = "214.07" + digits },
        };
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(Drawn(c, width: width).Frame)!;

        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains($"the {new[] { "MASS", "RESISTANCE", "INSTABILITY" }[which]} line meets the frame edge", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void PanelLines_AreReadOnAtMostTheReadersThreadCap()
    {
        var reader = new TemplatePanelReader(Trained.Value);
        int active = 0, peak = 0, lines = 0;
        reader.LineReadStarted = () =>
        {
            Interlocked.Increment(ref lines);
            var now = Interlocked.Increment(ref active);
            int seen;
            while (now > (seen = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, now, seen) != seen) { }
            Thread.Sleep(60); // long enough for every line the cap allows to be in flight at once
            Interlocked.Decrement(ref active);
        };

        var p = reader.Read(Drawn(SyntheticPanel.Default()).Frame);

        Assert.Equal(14.74, p!.TotalScu);
        Assert.True(lines > TemplatePingReader.DefaultMaxThreads, $"{lines} lines: too few to test the cap");
        Assert.InRange(peak, 1, TemplatePingReader.DefaultMaxThreads);
    }

    [Fact]
    public void PanelLines_AreReadAtTheReadersPriority_AndTheThreadsArePutBack()
    {
        var before = ReaderThreads.Priority;
        var reader = new TemplatePanelReader(Trained.Value);
        var seen = new System.Collections.Concurrent.ConcurrentBag<ThreadPriority>();
        reader.LineReadStarted = () => seen.Add(Thread.CurrentThread.Priority);
        try
        {
            ReaderThreads.Priority = ThreadPriority.BelowNormal;
            var p = reader.Read(Drawn(SyntheticPanel.Default()).Frame);

            Assert.Equal(14.74, p!.TotalScu);
            Assert.NotEmpty(seen);
            Assert.All(seen, s => Assert.Equal(ThreadPriority.BelowNormal, s));
            Assert.Equal(ThreadPriority.Normal, Thread.CurrentThread.Priority); // the calling thread is put back
        }
        finally
        {
            ReaderThreads.Priority = before;
        }
    }

    [Fact]
    public void PanelAboveTheScaleRange_IsRefusedBeforeItsLinesAreRead()
    {
        var reader = new TemplatePanelReader(Trained.Value);
        var linesRead = 0;
        reader.LineReadStarted = () => Interlocked.Increment(ref linesRead);

        var p = reader.Read(Drawn(SyntheticPanel.Default(), 1.5, height: 600).Frame);

        Assert.NotNull(p);
        Assert.Contains("scale", reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.Equal(0, linesRead);
    }

    [Fact]
    public void PanelAboveTheScaleRange_ReadsUnclear_NoRows()
    {
        var (_, frame) = Drawn(SyntheticPanel.Default(), 1.5, height: 600); // measures about 1.6: its header is drawn a little over 13 px at factor 1
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(frame);

        Assert.NotNull(p);
        Assert.True(reader.LastScale > TemplatePanelReader.MaxScale, $"scale {reader.LastScale}");
        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("scale", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void PanelBelowTheScaleRange_IsNeverRead()
    {
        var (_, frame) = Drawn(SyntheticPanel.Default(), 0.45);
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(frame);

        // Either not found or Unclear: never a row.
        Assert.True(p is null || (p.TotalScu is null && p.Rows.Count == 0), "a panel below 0.6 scale gave rows");
    }

    [Fact]
    public void PanelCutByTheFrameBottom_ReadsUnclear()
    {
        // The frame ends inside the third composition row: rows 3 and 4 are off-screen.
        var (_, frame) = Drawn(SyntheticPanel.Default(), height: 330);
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(frame)!;

        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("off-screen", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void PanelCutByTheFrameRightEdge_ReadsUnclear()
    {
        // The qualities' right column and the end of the rule lie past the frame's right edge.
        var ruleRight = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10;
        var (_, frame) = Drawn(SyntheticPanel.Default(), width: ruleRight - 8);
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(frame);

        Assert.True(p is null || (p.TotalScu is null && p.Rows.Count == 0), "a panel cut by the frame edge gave rows");
        if (p is not null) Assert.Contains("off-screen", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    // ---- Mass against volume ----

    [Fact]
    public void MassWildlyInconsistentWithScu_ReadsUnclear()
    {
        var reader = new TemplatePanelReader(Trained.Value);

        var p = reader.Read(Drawn(SyntheticPanel.Default() with { Mass = "34", Scu = "3413.00" }).Frame)!;

        Assert.Null(p.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("mass", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void MassConsistentWithScu_Reads()
    {
        var p = new TemplatePanelReader(Trained.Value).Read(Drawn(SyntheticPanel.Default()).Frame)!;

        Assert.Equal(14.74, p.TotalScu);
        Assert.True(PanelValidator.MassFitsScu(p.MassKg!.Value, p.TotalScu!.Value));
    }

    // ---- Two readers: template and OCR ----

    /// <summary>A second reader that reads exactly what was drawn (scaled), optionally altered.</summary>
    private sealed class FakeOcr(SyntheticPanel panel, double scale = 1.0) : IPanelTextSource
    {
        public bool Available { get; init; } = true;
        public string? Warning => Available ? null : "fake OCR off";
        public Func<string, string> Edit { get; init; } = s => s;
        public List<string> Seen { get; } = [];
        public int Calls { get; private set; }

        public IReadOnlyList<string> Read(Mining.Core.Pipeline.Frame f, IReadOnlyList<PanelOcrItem> items)
        {
            Calls++;
            var texts = items.Select(i => Edit(panel.TextIn(i.Region, scale))).ToList();
            Seen.AddRange(texts);
            return texts;
        }
    }

    private static (TemplatePanelReader Reader, FakeOcr Ocr, PanelReading? Read) TwoReaders(SyntheticPanel.Content c, Func<string, string>? edit = null,
        bool available = true, OreCatalog? catalog = null, double scale = 1.0, Action<SyntheticPanel>? paint = null, TemplateSet? set = null, TemplateSet? synthetic = null)
    {
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, c);
        paint?.Invoke(p);
        var ocr = new FakeOcr(p, scale) { Available = available, Edit = edit ?? (s => s) };
        var reader = new TemplatePanelReader(set ?? Trained.Value, synthetic ?? new TemplateSet(), ocr, catalog: catalog);
        return (reader, ocr, reader.Read(scale == 1.0 ? p.Frame : SyntheticScale.Render(p.Frame, scale)));
    }

    /// <summary>The trained set split: the named characters' templates as the "synthetic" set, the rest as the harvested one.</summary>
    private static (TemplateSet Harvested, TemplateSet Synthetic) SyntheticOnly(params string[] names)
    {
        var synthetic = new TemplateSet();
        foreach (var t in Trained.Value.Templates.Where(t => names.Contains(t.Name))) synthetic.Add(t);
        return (Without(names), synthetic);
    }

    [Fact]
    public void TwoReaders_Agreeing_ReadThePanel_InOneOcrCall()
    {
        var (reader, ocr, p) = TwoReaders(SyntheticPanel.Default());

        Assert.NotNull(p);
        Assert.True(p.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal(21832, p.MassKg);
        Assert.Equal(
            [(14.41, "SAVRILIUM (ORE)", 636), (34.66, "SAVRILIUM (ORE)", 322), (5.40, "GOLD (ORE)", 553), (45.51, "INERT MATERIALS", 0)],
            p.Rows.Select(r => (r.Percent, r.OreText, r.Quality)));
        Assert.Equal(1, ocr.Calls);
    }

    [Fact]
    public void TwoReaders_SeventyPercentPanel_Reads()
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), scale: 0.7, set: TrainedAt70.Value);

        Assert.True(p?.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal(4, p!.Rows.Count);
    }

    [Fact]
    public void TwoReaders_OcrReadsAnotherMass_ReadsUnclear()
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == "21832" ? "21932" : s);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.ReadersDisagree, reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoReaders_OcrReadsAnotherQuality_ReadsUnclear()
    {
        // OCR's own measured misread on an Argo panel: 636 read as 635.
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == "636" ? "635" : s);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.ReadersDisagree, reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoReaders_OcrReadsNothingForAValue_ReadsUnclear()
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == "553" ? "" : s);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.OcrEmpty, reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoReaders_CommasAreIgnored_OtherCharactersDisagree()
    {
        Assert.True(TwoReaders(SyntheticPanel.Default(), s => s == "21832" ? "21,832" : s).Read!.TotalScu is not null);
        Assert.Null(TwoReaders(SyntheticPanel.Default(), s => s == "21832" ? "2I832" : s).Read!.TotalScu);
        Assert.Null(TwoReaders(SyntheticPanel.Default(), s => s == "21832" ? "21832." : s).Read!.TotalScu);
    }

    /// <summary>
    /// The number rule is identical digits after OCR's three measured confusables are mapped (user ruling, Task 6c): OCR's
    /// 'ø' for the HUD font's slashed zero, 'S' for 5 and 'B' for 8 count as 0, 5 and 8 in OCR's number text.
    /// </summary>
    [Theory]
    [InlineData("0", "ø")]
    [InlineData("5.40%", "5.4ø%")]
    [InlineData("45.51%", "4S.S1%")]
    [InlineData("878", "87B")]
    [InlineData("21832", "21B32")]
    [InlineData("850", "BSø")]
    [InlineData("15.50", "1S.Sø SCU", "SCU")]
    [InlineData("14.74", "14.74SCU", "SCU")]
    public void OcrConfusables_AreTheirDigits_InANumber(string templates, string ocr, string suffix = "") =>
        Assert.Null(TemplatePanelReader.Disagreement(templates, ocr, suffix));

    /// <summary>
    /// Only ø, S and B are mapped, only in OCR's text, and the mapped text must still equal the template digits: any other
    /// letter (o, O, Ø, lower-case s and b, I), a mapped digit that is not the template's, and an unrelated word disagree.
    /// </summary>
    [Theory]
    [InlineData("0", "o")]
    [InlineData("0", "O")]
    [InlineData("0", "Ø")]
    [InlineData("5", "s")]
    [InlineData("8", "b")]
    [InlineData("1", "I")]
    [InlineData("636", "63S")]
    [InlineData("0", "B")]
    [InlineData("8", "S")]
    [InlineData("5", "ø")]
    [InlineData("855", "BASS")]
    [InlineData("85", "SCAN")]
    [InlineData("14.74", "14.74 5CU", "SCU")]
    [InlineData("0", "øø")]
    public void OcrConfusables_OtherwiseDisagree(string templates, string ocr, string suffix = "") =>
        Assert.Equal(TemplatePanelReader.ReadersDisagree, TemplatePanelReader.Disagreement(templates, ocr, suffix));

    /// <summary>
    /// A reader that lets OCR abstain (the Gatac font, which OCR cannot read): empty text and text that is not a number let the
    /// templates' read stand, but a clean number that differs still vetoes it. Without the option nothing changes.
    /// </summary>
    [Theory]
    [InlineData("710", "no", null)]               // measured: OCR's '710' on a Gatac row
    [InlineData("1111", "1m", null)]              // measured: OCR's '1111' on a Gatac mass
    [InlineData("10.50%", "", null)]              // measured: nothing read
    [InlineData("16.54", "SCU", null, "SCU")]     // only the suffix: nothing of the number
    [InlineData("325", "33", TemplatePanelReader.ReadersDisagree)]   // a clean number that differs still vetoes
    [InlineData("710", "711", TemplatePanelReader.ReadersDisagree)]
    [InlineData("10.50%", "10.50%", null)]
    public void Ocr_may_abstain_on_a_font_it_cannot_read_but_a_clean_other_number_still_vetoes(string templates, string ocr, string? want, string suffix = "")
    {
        Assert.Equal(want, TemplatePanelReader.Disagreement(templates, ocr, suffix, mayAbstain: true));
        if (want is null && TemplatePanelReader.Disagreement(templates, ocr, suffix) is { } strict)
            Assert.True(strict is TemplatePanelReader.ReadersDisagree or TemplatePanelReader.OcrEmpty);   // the strict reader refuses it
    }

    /// <summary>OCR's text for a number says nothing (empty, a word, only the suffix): the templates then stand alone.</summary>
    [Theory]
    [InlineData("", "", false, true)]
    [InlineData("no", "", false, true)]
    [InlineData("1m", "", false, true)]
    [InlineData("SCU", "SCU", false, true)]
    [InlineData("1,111", "", false, false)]
    [InlineData("19.99 SCU", "SCU", false, false)]
    [InlineData("10.50%", "", true, false)]
    [InlineData("%", "", true, true)]
    public void OcrAbstains_when_its_text_holds_no_number(string ocr, string suffix, bool percent, bool abstains) =>
        Assert.Equal(abstains, TemplatePanelReader.OcrAbstains(ocr, suffix, percent));

    /// <summary>
    /// OCR missing glyphs of the templates' number (measured on the Gatac font: 22.70 as 2.70, 325 as 33) is not the same as
    /// OCR reading another number: only a proper subsequence counts.
    /// </summary>
    [Theory]
    [InlineData("22.70%", "2.70%", "", true)]
    [InlineData("22.70%", "2.70", "", true)]
    [InlineData("1111", "111", "", true)]
    [InlineData("18031", "1,811", "", false)]      // not a subsequence: a 1 where the 0 or 3 was
    [InlineData("325", "33", "", false)]           // a misread, not a drop: the templates have one 3
    [InlineData("710", "711", "", false)]
    [InlineData("710", "710", "", false)]          // equal is agreement, not a drop
    [InlineData("710", "", "", false)]
    [InlineData("710", "no", "", false)]
    [InlineData("19.99", "19.9 SCU", "SCU", true)]
    public void OcrLostGlyphs_only_for_a_proper_subsequence_of_the_templates_number(string templates, string ocr, string suffix, bool lost) =>
        Assert.Equal(lost, TemplatePanelReader.OcrLostGlyphs(templates, ocr, suffix));

    [Fact]
    public void The_ship_switch_reads_with_the_Gatac_reader_only_when_the_HUD_is_a_Gatac()
    {
        var argo = new PanelReading(new PixelRect(1, 1, 1, 1), 1, 0, 0, Badge.Easy, default, 1, [], 1);
        var gatac = argo with { MassKg = 2 };
        var gatacHud = false;
        var reader = new ShipPanelReader(() => gatacHud, new Fixed(argo), new Fixed(gatac));
        var frame = new Mining.Core.Pipeline.Frame(1, 1, new byte[4]);
        Assert.Same(argo, reader.Read(frame));
        gatacHud = true;
        Assert.Same(gatac, reader.Read(frame));
    }

    private sealed class Fixed(PanelReading r) : Mining.Core.Pipeline.IPanelReader
    {
        public PanelReading? Read(Mining.Core.Pipeline.Frame f) => r;
    }

    /// <summary>The mapping is OCR's side only: template text holding S, B or ø (no number shape allows it) is not turned into digits.</summary>
    [Theory]
    [InlineData("S", "5")]
    [InlineData("B", "8")]
    [InlineData("ø", "0")]
    public void OcrConfusables_AreNotMappedInTheTemplateText(string templates, string ocr) =>
        Assert.Equal(TemplatePanelReader.ReadersDisagree, TemplatePanelReader.Disagreement(templates, ocr, ""));

    /// <summary>OCR's number text with every 0, 5 and 8 given as ø, S and B (as measured on the Argo), names left as drawn.</summary>
    private static string Confusables(string s) =>
        s.Any(char.IsAsciiDigit) ? s.Replace('0', 'ø').Replace('5', 'S').Replace('8', 'B') : s;

    [Fact]
    public void TwoReaders_OcrConfusablesInEveryNumber_ReadThePanel_NamesAsPrinted()
    {
        var (reader, ocr, p) = TwoReaders(SyntheticPanel.Default(), Confusables);

        Assert.Contains(ocr.Seen, s => s.Contains('ø') || s.Contains('B'));
        Assert.True(p?.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal(21832, p!.MassKg);
        Assert.Equal(14.74, p.TotalScu);
        Assert.Equal(
            [(14.41, "SAVRILIUM (ORE)", 636), (34.66, "SAVRILIUM (ORE)", 322), (5.40, "GOLD (ORE)", 553), (45.51, "INERT MATERIALS", 0)],
            p.Rows.Select(r => (r.Percent, r.OreText, r.Quality)));
    }

    [Theory]
    [InlineData("636", "63S")] // a mapped quality that is not the template's
    [InlineData("553", "SS8")]
    [InlineData("21832", "2183B")] // a mapped mass that is not the template's
    public void TwoReaders_MappedOcrNumberDisagreeingWithTheTemplates_ReadsUnclear(string drawn, string said)
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == drawn ? said : s);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.ReadersDisagree, reader.LastUnclearReason, StringComparison.Ordinal);
    }

    /// <summary>Names keep their own rules: the mapping never reaches a row name (an OCR name of digits is not an ore).</summary>
    [Fact]
    public void TwoReaders_ConfusableMappingIsNotAppliedToNames()
    {
        // GOLD (ORE) read by OCR with its letters as the digits the mapping would make of S and B elsewhere: the name rules
        // are unchanged, so the result is what it was before the mapping (row 3's name refused).
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == "GOLD (ORE)" ? "5480 (ORE)" : s);

        Assert.Null(p!.TotalScu);
        Assert.Contains("row 3 name", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrOnlyNumber_WithTheTemplatesDoubtful_AndOcrConfusables_ReadsUnclear()
    {
        // The template reader must read the digits on its own: a smudged quality stays refused whatever OCR says.
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight;
        var qualityX = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10 - SyntheticPanel.TextWidth("636");
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), Confusables,
            paint: s => s.Fill(qualityX + 12, rowY, 10, SyntheticPanel.GlyphHeight, SyntheticPanel.Orange));

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("row 1", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrUnavailable_WithOcrConfusables_ReadsAsV1_NoOcrCall()
    {
        var (reader, ocr, p) = TwoReaders(SyntheticPanel.Default(), Confusables, available: false);
        var v1 = new TemplatePanelReader(Trained.Value);
        var p1 = new SyntheticPanel(1200, 560);
        p1.Draw(300, 60, SyntheticPanel.Default());
        var expected = v1.Read(p1.Frame)!;

        Assert.Equal(0, ocr.Calls);
        Assert.Equal((expected.MassKg, expected.TotalScu, expected.Badge), (p!.MassKg, p.TotalScu, p.Badge));
        Assert.Equal(expected.Rows.Select(r => (r.Percent, r.OreText, r.Quality)), p.Rows.Select(r => (r.Percent, r.OreText, r.Quality)));
        Assert.Null(reader.LastUnclearReason);
    }

    [Fact]
    public void OcrOnlyNumber_WithTheTemplatesDoubtful_ReadsUnclear()
    {
        // The first row's quality has its middle digit smudged: templates read '?', OCR still reads "636".
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight;
        var qualityX = 300 - 3 + SyntheticPanel.TextWidth("SCAN RESULTS") * 23 / 10 - SyntheticPanel.TextWidth("636");
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(),
            paint: s => s.Fill(qualityX + 12, rowY, 10, SyntheticPanel.GlyphHeight, SyntheticPanel.Orange));

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("row 1", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrUnavailable_ValueWithAnUntrainedDigit_ReadsUnclear_OtherwiseAsV1()
    {
        var (harvested, synthetic) = SyntheticOnly("3");
        var (reader, _, refused) = TwoReaders(SyntheticPanel.Default(), available: false, set: harvested, synthetic: synthetic);
        Assert.Null(refused!.TotalScu);
        Assert.Contains(TemplatePanelReader.OcrUnavailable, reader.LastUnclearReason, StringComparison.Ordinal);

        var (_, ocr, v1) = TwoReaders(SyntheticPanel.Default(), available: false);
        Assert.Equal(14.74, v1!.TotalScu);
        Assert.Equal(4, v1.Rows.Count);
        Assert.Equal(0, ocr.Calls);
    }

    /// <summary>A shape no panel glyph resembles (a checkerboard), standing in for a bad template.</summary>
    private static GlyphTemplate Checkerboard(string name)
    {
        var q = new bool[16, 9];
        for (var r = 0; r < 16; r++)
            for (var c = 0; c < 9; c++)
                q[r, c] = (r + c) % 2 == 0;
        return new GlyphTemplate(name, q);
    }

    /// <summary>
    /// With OCR unavailable the two-reader reader reads exactly as v1 over the harvested set alone, even where only a
    /// synthetic template would read: here the harvested '8' is a bad template (the character is "trained", so no
    /// untrained-character list could catch it) and only the synthetic 8 reads the 8 of 21832.
    /// </summary>
    [Fact]
    public void OcrUnavailable_ReadsExactlyAsV1OverTheHarvestedSet_WhereOnlyTheSynthetic8WouldRead()
    {
        var (harvested, synthetic) = SyntheticOnly("8");
        harvested.Add(Checkerboard("8"));
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());
        var union = new TemplateSet();
        foreach (var t in harvested.Templates.Concat(synthetic.Templates)) union.Add(t);
        var unionV1 = new TemplatePanelReader(union).Read(p.Frame);
        Assert.Equal(21832, unionV1!.MassKg); // the synthetic 8 reads it

        var v1 = new TemplatePanelReader(harvested);
        var expected = v1.Read(p.Frame);
        var ocr = new FakeOcr(p) { Available = false };
        var reader = new TemplatePanelReader(harvested, synthetic, ocr);
        var read = reader.Read(p.Frame);

        Assert.Null(expected!.TotalScu); // v1 over the harvested set cannot read the 8
        SameReading.Assert(expected, read, "the default panel");
        Assert.Equal($"{TemplatePanelReader.OcrUnavailable}, read by templates alone (v1): {v1.LastUnclearReason}", reader.LastUnclearReason);
        Assert.Equal(0, ocr.Calls);
    }

    [Theory]
    [InlineData("V")]   // a letter of SAVRILIUM
    [InlineData(".")]   // the decimal point of every percent and of the SCU total
    [InlineData("%")]
    public void OcrUnavailable_ASyntheticOnlyCharacter_ReadsUnclear(string untrained)
    {
        var (harvested, synthetic) = SyntheticOnly(untrained);
        var (reader, ocr, p) = TwoReaders(SyntheticPanel.Default(), available: false, set: harvested, synthetic: synthetic);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains(TemplatePanelReader.OcrUnavailable, reader.LastUnclearReason, StringComparison.Ordinal);
        Assert.Equal(0, ocr.Calls);
    }

    [Fact]
    public void OcrAvailable_ASyntheticOnlyLetter_Reads()
    {
        var (harvested, synthetic) = SyntheticOnly("V", ".", "%");
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), set: harvested, synthetic: synthetic);

        Assert.True(p!.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal(4, p.Rows.Count);
    }

    /// <summary>A stand-in "synthetic" set holding only Q: a shape no panel glyph resembles.</summary>
    private static TemplateSet SyntheticQ()
    {
        var set = new TemplateSet();
        set.Add(Checkerboard("Q"));
        return set;
    }

    [Fact]
    public void UnsafeNames_UseTheUnion_WhileOcrReads_AndTheHarvestedSet_WhenItIsUnavailable()
    {
        // GOQ's Q could read as "LD" while Q is untrained, making GOLD unsafe. A synthetic Q (in the union) trains it,
        // but only while OCR can check: with OCR unavailable the reader is v1, and v1 has no Q.
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Goq", "signature": 2 }, { "name": "Savrilium", "signature": 3 } ] }""";
        var catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        var (reader, _, read) = TwoReaders(SyntheticPanel.Default(), catalog: catalog, synthetic: SyntheticQ());
        Assert.DoesNotContain("GOLD(ORE)", reader.UnsafeNames);
        Assert.True(read!.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal("GOLD (ORE)", read.Rows[2].OreText);

        var (v1, _, refused) = TwoReaders(SyntheticPanel.Default(), available: false, catalog: catalog, synthetic: SyntheticQ());
        Assert.Null(refused!.TotalScu);
        Assert.Empty(refused.Rows);
        Assert.Contains("untrained letter", v1.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrName_SAVRIUUM_ReadsAsSavrilium()
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s.Replace("SAVRILIUM", "SAVRIUUM", StringComparison.Ordinal));

        Assert.True(p!.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal("SAVRILIUM (ORE)", p.Rows[0].OreText);
        Assert.Equal("Savrilium", OreCatalog.Default.ResolvePanelName(p.Rows[0].OreText).Ore?.Name);
    }

    [Fact]
    public void OcrName_Ambiguous_ReadsUnclear()
    {
        // GOLX is one edit from GOLD and from GOLI: no unique best name, and the deciding template letter is smudged
        // (unreadable), so the template letters cannot settle it either.
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight + 2 * SyntheticPanel.LineStep;
        var d = 300 + 90 + 3 * (5 * SyntheticPanel.Scale + SyntheticPanel.Gap);
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Goli", "signature": 2 }, { "name": "Savrilium", "signature": 3 } ] }""";
        var catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s.Replace("GOLD", "GOLX", StringComparison.Ordinal), catalog: catalog,
            paint: s => s.Fill(d, rowY, 10, SyntheticPanel.GlyphHeight, SyntheticPanel.White));

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("name", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrName_NearTie_SettledByConfidentTemplateLetters()
    {
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Goli", "signature": 2 }, { "name": "Savrilium", "signature": 3 } ] }""";
        var catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s.Replace("GOLD", "GOLX", StringComparison.Ordinal), catalog: catalog);

        Assert.True(p!.TotalScu is not null, reader.LastUnclearReason);
        Assert.Equal("GOLD (ORE)", p.Rows[2].OreText);
    }

    [Fact]
    public void OcrName_ContradictedByTemplateLetters_ReadsUnclear()
    {
        // OCR says SAVRILIUM where the template letters read GOLD.
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), s => s == "GOLD (ORE)" ? "SAVRILIUM (ORE)" : s);

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("template letters", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SAVRIUUM", "SAVRILIUM")]
    [InlineData("SAVRIUUM (ORE)", "SAVRILIUM (ORE)")]
    [InlineData("SAVRtLtUM (ORE)", "SAVRILIUM (ORE)")]
    [InlineData("BEXAUTE(RAW)", "BEXALITE (RAW)")]
    [InlineData("NERTMATERiALS", "INERT MATERIALS")]
    [InlineData("RAW 'CE", "RAW ICE")]
    [InlineData("GOLD (ORE)", "GOLD (ORE)")]
    public void OreNames_MatchTheVocabulary_WithinTwoEdits(string ocr, string printed)
    {
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Default);

        Assert.Equal(printed, PanelNames.Match(ocr, vocabulary, out var why));
        Assert.Null(why);
    }

    [Theory]
    [InlineData("OCRTMATERIALS")]   // three edits from INERT MATERIALS
    [InlineData("")]
    [InlineData("SAVRIUUM (OR")]    // SAVRILIUM, three edits from both suffixed forms
    public void OreNames_TooFarOrEmpty_AreRefused(string ocr)
    {
        Assert.Null(PanelNames.Match(ocr, PanelNames.Vocabulary(OreCatalog.Default), out var why));
        Assert.NotNull(why);
    }

    [Fact]
    public void OreNames_TwoNamesEquallyClose_AreRefused()
    {
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Goli", "signature": 2 } ] }""";
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json))));

        Assert.Null(PanelNames.Match("GOLX", vocabulary, out var why));
        Assert.Contains("ambiguous", why, StringComparison.Ordinal);
    }

    [Fact]
    public void OreNames_OneEditApart_TemplatesConfirmOcrsBest_NeverOverruleIt()
    {
        // TARANITE and LARANITE differ in one letter: OCR alone cannot tell them apart.
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Default);

        Assert.Null(PanelNames.Match("TARANITE (ORE)", vocabulary, out var why));
        Assert.Contains("ambiguous", why, StringComparison.Ordinal);
        Assert.Equal("TARANITE (ORE)", PanelNames.Match("TARANITE (ORE)", vocabulary, out _, templateLetters: "TARANITE(ORE)"));
        // The templates' pick differing from OCR's best match (an exact TARANITE) is the readers disagreeing: Unclear.
        Assert.Null(PanelNames.Match("TARANITE (ORE)", vocabulary, out _, templateLetters: "LARANITE(ORE)"));
        // The deciding letter doubtful, or the template letters cut differently: still ambiguous.
        Assert.Null(PanelNames.Match("TARANITE (ORE)", vocabulary, out _, templateLetters: "?ARANITE(ORE)"));
        Assert.Null(PanelNames.Match("TARANITE (ORE)", vocabulary, out _, templateLetters: "TARANITE(ORE"));
    }

    [Fact]
    public void OreNames_ATieIsNeverBrokenByAnUntrainedLetter()
    {
        // GOLX ties GOLD and GOLQ. With Q untrained, a template 'D' could be a Q glyph read as D: it cannot drop GOLQ.
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Golq", "signature": 2 } ] }""";
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json))));

        Assert.Equal("GOLD", PanelNames.Match("GOLX", vocabulary, out _, templateLetters: "GOLD", trained: _ => true));
        Assert.Null(PanelNames.Match("GOLX", vocabulary, out var why, templateLetters: "GOLD", trained: c => c != 'Q'));
        Assert.Contains("ambiguous", why, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoReaders_OcrNameReachableThroughAnUntrainedLetter_ReadsUnclear()
    {
        // Q has no template. GOQ is two edits from GOLD, so OCR's GOLD is a unique best, but a GOQ glyph could read GOLD by
        // templates (its Q seen as "LD"): both readers saying GOLD is not enough while GOLD (ORE) is an UnsafeNames name.
        const string json = """{ "maxRocks": 6, "ores": [ { "name": "Gold", "signature": 1 }, { "name": "Goq", "signature": 2 }, { "name": "Savrilium", "signature": 3 } ] }""";
        var catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(), catalog: catalog);

        Assert.Contains("GOLD(ORE)", reader.UnsafeNames);
        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("untrained letter", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SAVRILIUM(ORE)", "SAVRILIUM(ORE)", 14, 0)]
    [InlineData("SAV?ILIUM(ORE)", "SAVRILIUM(ORE)", 13, 0)]
    [InlineData("??????????????", "SAVRILIUM(ORE)", 0, 0)]
    [InlineData("SAV?LIUM(ORE)", "SAVRILIUM(ORE)", 12, 0)]   // two letters joined into one doubtful piece
    [InlineData("GOLD(ORE)", "BOLD(ORE)", 8, 1)]
    public void TemplateLetters_AlignWithTheName(string template, string name, int confirmed, int contradicted) =>
        Assert.Equal((confirmed, contradicted), PanelNames.Agreement(template, name));

    [Fact]
    public void TwoReaders_OcrNameWithTooFewConfirmingTemplateLetters_ReadsUnclear()
    {
        // The GOLD row's name smudged whole: the template letters confirm nothing, so OCR alone would name the ore.
        var rowY = 60 + 34 + 4 * SyntheticPanel.LineStep + 30 + 4 * SyntheticPanel.GlyphHeight + 2 * SyntheticPanel.LineStep;
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default(),
            paint: s => s.Fill(300 + 90, rowY, SyntheticPanel.TextWidth("GOLD"), SyntheticPanel.GlyphHeight, SyntheticPanel.White));

        Assert.Null(p!.TotalScu);
        Assert.Empty(p.Rows);
        Assert.Contains("confirmed by the template letters", reader.LastUnclearReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OcrUnavailable_IsRecordedAsAHealthWarning_AndExposed()
    {
        var health = new ReaderHealth();
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, SyntheticPanel.Default());

        var reader = new TemplatePanelReader(Trained.Value, new TemplateSet(), new FakeOcr(p) { Available = false }, health);

        Assert.NotNull(reader.OcrWarning);
        Assert.Contains("fake OCR off", reader.OcrWarning, StringComparison.Ordinal);
        Assert.Contains("v1", reader.OcrWarning, StringComparison.Ordinal);
        Assert.Contains("panel OCR unavailable", health.Snapshot().Warning, StringComparison.Ordinal);
        Assert.Null(new TemplatePanelReader(Trained.Value, new TemplateSet(), new FakeOcr(p)).OcrWarning);
        Assert.Null(new TemplatePanelReader(Trained.Value).OcrWarning);
    }

    [Fact]
    public void MediumBadgeText_IsMedium()
    {
        var (reader, _, p) = TwoReaders(SyntheticPanel.Default() with { BadgeFill = SyntheticPanel.YellowFill, BadgeText = "MEDIUM" });

        Assert.Equal(Badge.Medium, p!.Badge);
        Assert.True(p.TotalScu is not null, reader.LastUnclearReason);
    }

    [Fact]
    public void TouchingGlyphs_AreCutByTemplate()
    {
        // "3" and "4" of the second percent drawn flush, so they are one piece of ink.
        var p = Read(SyntheticPanel.Default() with { TouchRow = 1, TouchIndex = 1 })!;

        Assert.Equal(14.74, p.TotalScu);
        Assert.Equal(34.66, p.Rows[1].Percent);
    }
}

/// <summary>Two panel readings field for field (rows by value: <see cref="PanelReading"/>'s record equality compares the row list by reference).</summary>
internal static class SameReading
{
    public static void Assert(PanelReading? expected, PanelReading? actual, string what)
    {
        Xunit.Assert.True((expected is null) == (actual is null), $"{what}: expected {(expected is null ? "no panel" : "a panel")}, got {(actual is null ? "no panel" : "a panel")}");
        if (expected is null) return;
        Xunit.Assert.True(expected with { Rows = Array.Empty<CompositionRow>() } == actual! with { Rows = Array.Empty<CompositionRow>() }, $"{what}: expected {expected}, got {actual}");
        Xunit.Assert.True(expected.Rows.SequenceEqual(actual.Rows), $"{what}: expected rows {string.Join("; ", expected.Rows)}, got {string.Join("; ", actual.Rows)}");
    }
}
