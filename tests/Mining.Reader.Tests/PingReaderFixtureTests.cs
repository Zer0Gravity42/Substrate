using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// The template ping reader on the user's own screenshots (fixtures/screens) with templates
/// harvested from them (fixtures/templates/digits and fixtures/templates/icons). Both are
/// git-ignored, so these skip on a clean checkout.
/// <para>
/// Honest limit: the templates are harvested from the same four tags the gate scores, so the gate
/// is self-trained, not a measured accuracy. Digits 3, 4 and 9 have no sample yet.
/// </para>
/// </summary>
public class PingReaderFixtureTests(ITestOutputHelper output)
{
    private static string Screens => FixtureFactAttribute.ScreensDirectory()!;

    private static TemplatePingReader Reader()
    {
        var root = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates");
        var digits = TemplateSet.Load(Path.Combine(root, "digits"));
        var icons = TemplateSet.Load(Path.Combine(root, "icons"));
        Assert.True(digits.Templates.Count > 0 && icons.Templates.Count > 0,
            $"no templates in {root}: run ReaderEval harvest first");
        return new TemplatePingReader(digits, icons);
    }

    private static IReadOnlyList<PingReading> Read(TemplatePingReader reader, string png, int? screenHeight)
    {
        var frame = FrameLoader.FromPng(png);
        var height = screenHeight ?? frame.Height;
        return new ScaleAwarePingReader(reader, _ => height).Read(frame);
    }

    /// <summary>
    /// With a complete digit set: the 95 % gate and no wrong ore. With an incomplete one (today: no
    /// 4 or 9 sample) each Argo number must have its hand-checked interim outcome
    /// (<see cref="ExpectedInterimOutcome"/>); wrong ore stays 0. Either way the result is self-trained: templates come
    /// from these tags.
    /// </summary>
    /// <summary>
    /// The Argo labelled numbers and whether the interim check accepts them, by untrained digits (worked
    /// out by hand against the catalog; true = read as a Number). With 3, 4 and 9 untrained: 2,000 has
    /// 4,000 (salvage), 11,700 has 31,700, 17,080 has 13,480 (two substitutions), 15,600 has 13,600.
    /// With 4 and 9 untrained: 2,000 has 4,000, 11,700 has 14,400, 15,600 has 14,400; 17,080 has none.
    /// </summary>
    private static readonly Dictionary<(string Missing, int Number), bool> ExpectedInterimOutcome = new()
    {
        [("349", 2000)] = false, [("349", 11700)] = false, [("349", 17080)] = false, [("349", 15600)] = false,
        [("49", 2000)] = false, [("49", 11700)] = false, [("49", 17080)] = true, [("49", 15600)] = false,
    };

    [FixtureFact]
    public void Fixtures_PingGate()
    {
        var reader = Reader();
        var root = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", "digits");
        output.WriteLine($"SELF-TRAINED: templates were harvested from the scored tags; trained characters: {string.Join(" ", TemplateSet.Load(root).TrainedNames.Order(StringComparer.Ordinal))}");
        output.WriteLine(reader.IncompleteWarning ?? "digit set complete");

        // The gate is scored on the Argo HUD the templates come from. Gatac Hyun captures ("ship": "hyun",
        // provisional labels) are reported as their own group, asserted only for safety: no wrong ore.
        var argo = new List<(Expected, IReadOnlyList<PingReading>, PanelReading?)>();
        var hyun = new List<(Expected, IReadOnlyList<PingReading>, PanelReading?)>();
        foreach (var json in Directory.EnumerateFiles(Screens, "*.expected.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var expected = Expected.Load(json);
            var isHyun = IsHyun(expected);
            var png = json[..^".expected.json".Length] + ".png";
            var reads = Read(reader, png, expected.ScreenHeight);
            // Pings only: panels are scored by PanelReaderFixtureTests.
            (isHyun ? hyun : argo).Add((expected with { Panel = null }, reads, null));
            output.WriteLine($"{(isHyun ? "[hyun]" : "[argo]")} {Path.GetFileName(png)}: {string.Join(", ", reads.Select(r => $"{r.Kind} '{r.Raw}'"))}");

            // Argo, incomplete digit set: each labelled number has a hand-checked outcome under the interim
            // uniqueness check (see ExpectedInterimOutcome): read exactly, or kept Unclear with its exact
            // characters and the "possible untrained digit" reason.
            if (isHyun || reader.MissingCharacters.Count == 0) continue;
            var missing = string.Concat(reader.MissingCharacters.Where(c => c != ","));
            foreach (var e in expected.Pings.Where(p => p.Number is not null))
            {
                var n = e.Number!.Value;
                var text = n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
                if (!ExpectedInterimOutcome.TryGetValue((missing, n), out var accepted))
                    continue; // a digit set with no hand-checked outcomes: only the wrong-ore assertion below applies
                if (accepted)
                    Assert.Contains(reads, r => r.Kind == PingReadKind.Number && r.Number == n);
                else
                    Assert.Contains(reads, r => r.Kind == PingReadKind.Unclear && r.Raw == text && r.Reason == TemplatePingReader.PossibleUntrainedDigit);
            }
        }

        var hyunReport = EvalScorer.Score(hyun, OreCatalog.Default);
        output.WriteLine($"[hyun] pings exact {hyunReport.PingsExact}/{hyunReport.PingsExpected}, wrong ore {hyunReport.WrongOre} (not gated)");
        foreach (var miss in hyunReport.Misses) output.WriteLine($"[hyun]   {miss}");
        var report = EvalScorer.Score(argo, OreCatalog.Default);
        output.WriteLine($"[argo] pings exact {report.PingsExact}/{report.PingsExpected}, wrong ore {report.WrongOre}");
        foreach (var miss in report.Misses) output.WriteLine($"[argo]   {miss}");

        Assert.Equal(0, hyunReport.WrongOre);
        Assert.True(report.PingsExpected > 0);
        Assert.Equal(0, report.WrongOre);

        // A ship group is read as Ship whatever the digit set holds: every Argo frame reads exactly as many
        // Ships as it has labelled ship pings (no more, no fewer).
        var ships = 0;
        var shipsRead = 0;
        for (var i = 0; i < argo.Count; i++)
        {
            var want = argo[i].Item1.Pings.Count(p => string.Equals(p.Kind, "ship", StringComparison.OrdinalIgnoreCase));
            var got = argo[i].Item2.Count(r => r.Kind == PingReadKind.Ship);
            ships += want;
            shipsRead += got;
            Assert.True(want == got, $"Argo case {i + 1}: {got} Ship readings, {want} ship pings labelled");
        }
        output.WriteLine($"[argo] ships read as Ship {shipsRead}/{ships}");

        if (reader.MissingCharacters.Count == 0)
            Assert.True(report.PingsExact * 100 >= EvalScorer.GatePercent * report.PingsExpected,
                $"pings exact {report.PingsExact}/{report.PingsExpected}: {string.Join("; ", report.Misses)}");
    }

    private static bool IsHyun(Expected e) => string.Equals(e.Ship?.Trim(), "hyun", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Unlabelled captures known to hold no numeric ping tag (Iron-ore close-ups), all native-scale
    /// images of the 3840x2160 screen. Listed by name: later captures in the folder may show tags.
    /// </summary>
    private static readonly string[] KnownTaglessCaptures =
    [
        "035817", "035835", "035852", "040011", "040022", "040045", "040114", "040121", "040133",
        "040153", "040203", "040222", "040225", "040235", "040239", "041155", "041658",
    ];

    [FixtureFact]
    public void Fixtures_NoTags()
    {
        // Iron close-ups and panel shots ("pings": []): the in-world rock name ("SAVRILIUM (ORE) 55.2m"),
        // contact labels and HUD readouts must not be read as tags.
        var reader = Reader();
        var frames = KnownTaglessCaptures.Select(n => Path.Combine(Screens, $"capture-20261203-{n}.png"))
            .Concat(Directory.EnumerateFiles(Screens, "*.expected.json")
                .Where(j => Expected.Load(j).Pings.Count == 0)
                .Select(j => j[..^".expected.json".Length] + ".png"))
            .Where(File.Exists)
            .ToList();
        var checkedFrames = 0;
        foreach (var png in frames)
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var screenHeight = File.Exists(json) ? Expected.Load(json).ScreenHeight : 2160;
            var reads = Read(reader, png, screenHeight ?? 2160);

            Assert.True(reads.Count == 0, $"{Path.GetFileName(png)}: read {string.Join(", ", reads.Select(r => $"{r.Kind} '{r.Raw}'"))}");
            checkedFrames++;
        }
        Assert.True(checkedFrames > 0);
    }

    /// <summary>
    /// Argo MOLE frames whose only numeric tags are the targeted-ship strip at the top centre of the HUD:
    /// three dark-violet boxes (IR bars, EM lightning, CS diamond) with white digits. The strip's numbers
    /// are ignored (user ruling): nothing here asserts a ship number.
    /// </summary>
    private static readonly string[] ShipStripCaptures = ["045521", "045729", "045747"];

    /// <summary>The ship-strip frames that are present, with their labelled screen height.</summary>
    private static List<(string Name, string Png, int Height)> ShipStripFrames()
    {
        var frames = new List<(string, string, int)>();
        foreach (var n in ShipStripCaptures)
        {
            var png = Path.Combine(Screens, $"capture-20261203-{n}.png");
            if (!File.Exists(png)) continue;
            var json = Path.ChangeExtension(png, ".expected.json");
            frames.Add((n, png, (File.Exists(json) ? Expected.Load(json).ScreenHeight : null) ?? 2160));
        }
        return frames;
    }

    /// <summary>
    /// The strip's tags as the finder sees them at reference scale, in the strip's region (top centre of a
    /// 2160 px frame): every one must lie inside the Ship reading.
    /// </summary>
    private static List<PixelRect> StripTags(string png)
    {
        var frame = FrameLoader.FromPng(png);
        Assert.Equal(2160, frame.Height);
        var tags = PingTagFinder.FindShipStripTags(PingTagFinder.Analyse(frame));
        return tags.Select(t => t.Bounds)
            .Where(b => b.Y > 700 && b.Y + b.Height < 950 && b.X > 1600 && b.X + b.Width < 2240)
            .OrderBy(b => b.X)
            .ToList();
    }

    /// <summary>
    /// Hand-measured on the three captures (4x crops): from inside the IR box's bars icon (x 1787-1802) to
    /// the end of the CS value (x 2063-2065), across the digit rows (y 815-829). The Ship must cover it all.
    /// </summary>
    private static readonly PixelRect StripSpan = new(1795, 818, 2062 - 1795, 826 - 818);

    private static bool Contains(PixelRect outer, PixelRect inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y
        && inner.X + inner.Width <= outer.X + outer.Width
        && inner.Y + inner.Height <= outer.Y + outer.Height;

    /// <summary>
    /// The real three-tag ship strip is one Ship reading whose Bounds covers all three tags, whatever the
    /// digit set holds: the digit-completeness gate never stops a ship group being reported as Ship.
    /// </summary>
    [FixtureFact]
    public void Fixtures_ShipPairIsShip()
    {
        var reader = Reader();
        var frames = ShipStripFrames();
        Assert.True(frames.Count > 0, "no ship-strip captures in fixtures/screens");

        foreach (var (name, png, height) in frames)
        {
            var tags = StripTags(png);
            var reads = Read(reader, png, height);
            output.WriteLine($"{name}: strip tags {string.Join(" ", tags)}; read {string.Join(", ", reads.Select(r => $"{r.Kind} {r.Bounds}"))}");

            Assert.True(tags.Count == 3, $"{name}: expected the strip's three tags, found {tags.Count}");
            var ship = Assert.Single(reads, r => r.Kind == PingReadKind.Ship);
            foreach (var tag in tags)
                Assert.True(Contains(ship.Bounds, tag), $"{name}: Ship bounds {ship.Bounds} do not contain tag {tag}");
            Assert.True(Contains(ship.Bounds, StripSpan), $"{name}: Ship bounds {ship.Bounds} do not cover the strip {StripSpan}");
        }
    }

    /// <summary>
    /// Several signature tags side by side on a real frame (the ship strip) stay one contact: exactly one
    /// reading in all, a Ship, never a Number and never one reading per tag.
    /// </summary>
    [FixtureFact]
    public void Fixtures_SeveralContacts()
    {
        var reader = Reader();
        var frames = ShipStripFrames();
        Assert.True(frames.Count > 0, "no ship-strip captures in fixtures/screens");

        foreach (var (name, png, height) in frames)
        {
            var reads = Read(reader, png, height);
            Assert.True(reads.Count == 1, $"{name}: read {string.Join(", ", reads.Select(r => $"{r.Kind} '{r.Raw}' {r.Bounds}"))}");
            Assert.Equal(PingReadKind.Ship, reads[0].Kind);
            Assert.DoesNotContain(reads, r => r.Kind == PingReadKind.Number);
        }
    }
}
