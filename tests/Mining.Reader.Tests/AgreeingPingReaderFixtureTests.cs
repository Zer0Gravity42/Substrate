using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ocr;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// Fonts (tools/webfonts), labelled screenshots and harvested templates (fixtures/) and Windows text recognition all
/// present: the three are local only (git-ignored or part of Windows), so the test skips cleanly without any of them.
/// </summary>
public sealed class AgreementFixtureFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> WhyNoOcr = new(() =>
    {
        using var reader = new OcrTextReader();
        return reader.Available ? null : $"Windows text recognition unavailable: {reader.Warning}";
    });

    public AgreementFixtureFactAttribute()
    {
        if (new FontsAndFixturesFactAttribute().Skip is { } why) Skip = why;
        else if (!Directory.Exists(Templates("digits")) || !Directory.Exists(Templates("icons"))) Skip = "no harvested templates in fixtures/templates";
        else if (WhyNoOcr.Value is { } noOcr) Skip = noOcr;
    }

    public static string Templates(string kind) => Path.Combine(FixtureFactAttribute.ProjectRoot() ?? "", "fixtures", "templates", kind);
}

/// <summary>
/// The two-reader ping reader on the labelled screenshots: harvested ∪ font-synthesised templates (Reader A) and
/// Windows OCR (Reader B), the way ReaderEval --fonts runs it. Labels of the Gatac Hyun captures are provisional.
/// </summary>
public class AgreeingPingReaderFixtureTests(ITestOutputHelper output)
{
    private static string Screens => FixtureFactAttribute.ScreensDirectory()!;

    private static readonly Lazy<OcrTextReader> Ocr = new(() => new OcrTextReader());

    private static (TemplatePingReader Templates, IReadOnlyList<char> Untrained) TemplateReader()
    {
        var harvested = TemplateSet.Load(AgreementFixtureFactAttribute.Templates("digits"));
        var icons = TemplateSet.Load(AgreementFixtureFactAttribute.Templates("icons"));
        var untrained = TemplatePingReader.RequiredCharacters.Where(c => c != "," && !harvested.TrainedNames.Contains(c)).Select(c => c[0]).ToList();
        var union = TemplateSet.Load(AgreementFixtureFactAttribute.Templates("digits"));
        foreach (var t in FontGlyphSynth.Digits(FontsFactAttribute.FontsFolder()!).Templates) union.Add(t);
        return (new TemplatePingReader(union, icons), untrained);
    }

    private static (IReadOnlyList<PingReading> Template, IReadOnlyList<PingReading> Agreed) Read(string capture, bool gate)
    {
        var (templates, untrained) = TemplateReader();
        var frame = FrameLoader.FromPng(Path.Combine(Screens, capture + ".png"));
        // The Argo captures are 2560x1440 crops of the 2160 px screen: read them at their labelled screen height.
        var height = Expected.Load(Path.Combine(Screens, capture + ".expected.json")).ScreenHeight ?? frame.Height;
        var templateOnly = new ScaleAwarePingReader(templates, _ => height).Read(frame);
        var (templates2, _) = TemplateReader();
        var agreed = new ScaleAwarePingReader(new AgreeingPingReader(templates2, Ocr.Value, gate, untrained), _ => height).Read(frame);
        return (templateOnly, agreed);
    }

    private void Print(string label, IEnumerable<PingReading> reads) =>
        output.WriteLine($"{label}: {string.Join(", ", reads.Select(r => $"{r.Kind} {r.Number} '{r.Raw}' {r.Reason}"))}");

    /// <summary>
    /// Task 3 carried finding: the 14,000 tag on 044156 is welded to another contact's label, so its glyph cells hold
    /// that label's pixels too. Whatever the templates make of them, no wrong number may be shown.
    /// </summary>
    [AgreementFixtureFact]
    public void Hyun_welded_14000_is_never_a_wrong_number()
    {
        foreach (var gate in new[] { true, false })
        {
            var (template, agreed) = Read("capture-20261203-044156", gate);
            Print($"gate {gate} template", template);
            Print($"gate {gate} agreed", agreed);
            Assert.DoesNotContain(agreed, r => r.Kind == PingReadKind.Number && r.Number != 14000);
        }
    }

    /// <summary>The template reading with its doubtful glyphs replaced by the template path's top-1 guess.</summary>
    private sealed class TopOneGuess(IPingReader inner, string guess) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) =>
            inner.Read(f).Select(r => r.Kind == PingReadKind.Unclear && r.Raw?.Contains('?') == true
                ? r with { Kind = PingReadKind.Number, Raw = guess, Number = int.Parse(guess.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture), Reason = null }
                : r).ToList();
    }

    /// <summary>
    /// Task 3 known miss: the bold 3 of the Hyun 3,400 (044338) is closest to the synthetic 5 (by 0.003). Measured in
    /// the reader: that is inside the ambiguity margin, so the template path reads '?,400' (Unclear), not 5,400. OCR
    /// reads 3,400. Should the 5 ever clear the margin (simulated here by forcing the top-1 guess 5,400 through as a
    /// Number), the readers disagree and the tag is Unclear, never 5,400.
    /// </summary>
    [AgreementFixtureFact]
    public void Hyun_3400_template_miss_is_refused_because_ocr_disagrees()
    {
        const string capture = "capture-20261203-044338";
        var frame = FrameLoader.FromPng(Path.Combine(Screens, capture + ".png"));
        foreach (var gate in new[] { true, false })
        {
            var (template, agreed) = Read(capture, gate);
            Print($"gate {gate} template", template);
            Print($"gate {gate} agreed", agreed);

            var t = Assert.Single(template, r => r.Kind != PingReadKind.Ship);
            Assert.Equal((PingReadKind.Unclear, "?,400"), (t.Kind, t.Raw));
            Assert.Equal("3400", AgreeingPingReader.ReadDigits(Ocr.Value, frame, t.TextBounds!.Value, t.Bounds));
            Assert.DoesNotContain(agreed, r => r.Kind == PingReadKind.Number && r.Number != 3400);

            var (templates, untrained) = TemplateReader();
            var forced = new ScaleAwarePingReader(new AgreeingPingReader(new TopOneGuess(templates, "5,400"), Ocr.Value, gate, untrained)).Read(frame);
            Print($"gate {gate} forced 5,400", forced);
            var a = Assert.Single(forced, r => r.Kind != PingReadKind.Ship);
            Assert.Equal((PingReadKind.Unclear, (int?)null, AgreeingPingReader.ReadersDisagree), (a.Kind, a.Number, a.Reason));
        }
    }

    /// <summary>The unlabelled captures (all known to hold no numeric tag, native scale of the 2160 px screen) give no number, gate off.</summary>
    [AgreementFixtureFact]
    public void Unlabelled_tagless_captures_give_no_number()
    {
        var (templates, untrained) = TemplateReader();
        var reader = new ScaleAwarePingReader(new AgreeingPingReader(templates, Ocr.Value, keepUniquenessGate: false, untrained), _ => 2160);
        var checkedFrames = 0;
        foreach (var png in Directory.EnumerateFiles(Screens, "*.png").Where(p => !File.Exists(Path.ChangeExtension(p, ".expected.json"))))
        {
            var reads = reader.Read(FrameLoader.FromPng(png));
            Print(Path.GetFileName(png), reads);
            Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Number);
            checkedFrames++;
        }
        output.WriteLine($"{checkedFrames} unlabelled captures");
        Assert.True(checkedFrames > 0);
    }

    /// <summary>
    /// Wrong ore 0 and wrong value 0 on every labelled fixture. Read with the gate off only: the gate can only refuse
    /// more (AgreeingPingReaderTests), so the gate-on numbers are a subset of these. The per-gate scorecard is
    /// ReaderEval scorecard.
    /// </summary>
    [AgreementFixtureFact]
    public void Labelled_fixtures_show_no_wrong_ore_and_no_wrong_value()
    {
        var (templates, untrained) = TemplateReader();
        var reader = new AgreeingPingReader(templates, Ocr.Value, keepUniquenessGate: false, untrained);
        var cases = new List<(Expected, IReadOnlyList<PingReading>, PanelReading?)>();
        var wrongValues = 0;
        foreach (var json in Directory.EnumerateFiles(Screens, "*.expected.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var expected = Expected.Load(json);
            var name = Path.GetFileName(json)[..^".expected.json".Length];
            var frame = FrameLoader.FromPng(Path.Combine(Screens, name + ".png"));
            var agreed = new ScaleAwarePingReader(reader, _ => expected.ScreenHeight ?? frame.Height).Read(frame);
            cases.Add((expected with { Panel = null }, agreed, null));
            var labelled = expected.Pings.Where(p => p.Number is not null).Select(p => p.Number!.Value).ToList();
            foreach (var r in agreed.Where(r => r.Kind == PingReadKind.Number))
            {
                if (labelled.Remove(r.Number!.Value)) continue;
                wrongValues++;
                output.WriteLine($"{name}: WRONG VALUE {r.Number} (labelled {string.Join(",", expected.Pings.Select(p => p.Number))})");
            }
            Print(name, agreed);
        }
        var report = EvalScorer.Score(cases, OreCatalog.Default);
        output.WriteLine($"gate off: pings exact {report.PingsExact}/{report.PingsExpected}, wrong ore {report.WrongOre}, wrong value {wrongValues}");
        Assert.Equal(0, report.WrongOre);
        Assert.Equal(0, wrongValues);
        Assert.True(report.PingsExpected > 0);
    }
}
