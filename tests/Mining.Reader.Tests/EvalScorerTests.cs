using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader.Eval;

namespace Mining.Reader.Tests;

public class EvalScorerTests
{
    private static readonly PixelRect Box = new(0, 0, 10, 10);

    // The shipped catalog has no ore at 3500, so a 3500 read would be NoMatch there.
    // This catalog adds one so a misread 3200 -> 3500 lands on a real (wrong) ore.
    private static readonly OreCatalog Catalog = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes("""
        { "maxRocks": 12, "ores": [
            { "name": "Savrilium", "signature": 3200 },
            { "name": "Lindinium", "signature": 3400 },
            { "name": "Kaenite", "signature": 3500 },
            { "name": "Bexalite", "signature": 3600 } ] }
        """)));

    private static ExpectedPing Num(int n) => new("number", n);
    private static ExpectedPing Ship() => new("ship", null);
    private static PingReading ReadNum(int n) => new(PingReadKind.Number, Box, n);
    private static PingReading ReadShip() => new(PingReadKind.Ship, Box);
    private static PingReading ReadUnclear() => new(PingReadKind.Unclear, Box, Raw: "32?0");

    private static (Expected, IReadOnlyList<PingReading>, PanelReading?) PingCase(ExpectedPing[] expected, params PingReading[] reads) =>
        (new Expected(expected, null), reads, null);

    /// <summary>n frames, each with one 3200 ping read exactly.</summary>
    private static List<(Expected, IReadOnlyList<PingReading>, PanelReading?)> ExactPings(int n) =>
        Enumerable.Range(0, n).Select(_ => PingCase([Num(3200)], ReadNum(3200))).ToList();

    [Fact]
    public void All_exact_passes_the_gate()
    {
        var cases = ExactPings(3);
        cases.Add(PingCase([Num(6400), Ship()], ReadShip(), ReadNum(6400)));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(5, r.PingsExpected);
        Assert.Equal(5, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Empty(r.Misses);
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Unclear_misread_is_a_miss_but_not_wrong_ore_and_19_of_20_passes()
    {
        var cases = ExactPings(19);
        cases.Add(PingCase([Num(3200)], ReadUnclear()));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(20, r.PingsExpected);
        Assert.Equal(19, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Single(r.Misses);
        Assert.Contains("case 20", r.Misses[0]);
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Two_misses_in_20_fail_the_gate()
    {
        var cases = ExactPings(18);
        cases.Add(PingCase([Num(3200)], ReadUnclear()));
        cases.Add(PingCase([Num(3200)]));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(18, r.PingsExact);
        Assert.False(r.GatePassed);
    }

    [Fact]
    public void Number_read_as_another_ore_is_wrong_ore_and_fails_the_gate()
    {
        var cases = ExactPings(99);
        cases.Add(PingCase([Num(3200)], ReadNum(3500)));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(99, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.Contains(r.Misses, m => m.Contains("3500") && m.Contains("Kaenite"));
        Assert.False(r.GatePassed);
    }

    [Fact]
    public void Misread_count_of_the_same_ore_is_not_wrong_ore()
    {
        // 6400 = Savrilium x2 read as 3200 = Savrilium x1: wrong count, right ore.
        var cases = ExactPings(19);
        cases.Add(PingCase([Num(6400)], ReadNum(3200)));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(19, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Ship_read_as_an_ore_number_is_wrong_ore_and_fails_the_gate()
    {
        var cases = ExactPings(99);
        cases.Add(PingCase([Ship()], ReadNum(3400)));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(99, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.False(r.GatePassed);
    }

    [Fact]
    public void Missed_ship_is_a_miss_but_not_wrong_ore()
    {
        var cases = ExactPings(19);
        cases.Add(PingCase([Ship()]));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(19, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Contains(r.Misses, m => m.Contains("case 20") && m.Contains("ship"));
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Paired_ping_does_not_excuse_a_wrong_ore_for_another_ping()
    {
        // 3400 (Lindinium) is read as a second 3200 (Savrilium); the first 3200 is paired already.
        var cases = ExactPings(98);
        cases.Add(PingCase([Num(3200), Num(3400)], ReadNum(3200), ReadNum(3200)));

        var r = EvalScorer.Score(cases, Catalog);

        Assert.Equal(99, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.False(r.GatePassed);
    }

    [Fact]
    public void Extra_ore_read_beside_a_fully_paired_frame_is_wrong_ore()
    {
        var r = EvalScorer.Score([PingCase([Num(3200)], ReadNum(3200), ReadNum(3200))], Catalog);

        Assert.Equal(1, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.False(r.GatePassed);
    }

    [Fact]
    public void Real_catalog_3500_read_for_3200_is_a_miss_not_wrong_ore()
    {
        // No ore in the shipped catalog has a signature multiple equal to 3500.
        var r = EvalScorer.Score([PingCase([Num(3200)], ReadNum(3500))], OreCatalog.Default);

        Assert.Equal(0, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Contains(r.Misses, m => m.Contains("expected 3200") && m.Contains("NoMatch"));
    }

    [Fact]
    public void Real_catalog_other_ore_read_for_3200_is_wrong_ore()
    {
        // Savrilium 3200 read as Lindinium 3400.
        var cases = Enumerable.Range(0, 99)
            .Select(_ => PingCase([Num(3200)], ReadNum(3200)))
            .Append(PingCase([Num(3200)], ReadNum(3400)))
            .ToList();

        var r = EvalScorer.Score(cases, OreCatalog.Default);

        Assert.Equal(99, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.Contains(r.Misses, m => m.Contains("WRONG ORE") && m.Contains("Lindinium"));
        Assert.False(r.GatePassed);
    }

    // ---- Salvage ----

    private static ExpectedPing Salvage(int n, string kind = "salvage") => new(kind, n);

    [Theory]
    [InlineData("salvage")]
    [InlineData("SALVAGE")]
    public void Salvage_read_as_salvage_with_that_number_is_exact(string kind)
    {
        // Hand-built read: 2000 interprets as Salvage in both catalogs.
        Assert.Equal(PingState.Salvage, PingInterpreter.Interpret(ReadNum(2000), OreCatalog.Default).State);

        var r = EvalScorer.Score([PingCase([Salvage(2000, kind)], ReadNum(2000))], OreCatalog.Default);

        Assert.Equal(1, r.PingsExpected);
        Assert.Equal(1, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Empty(r.Misses);
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Salvage_read_as_a_different_salvage_number_is_a_miss()
    {
        var r = EvalScorer.Score([PingCase([Salvage(2000)], ReadNum(4000))], OreCatalog.Default);

        Assert.Equal(0, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Contains(r.Misses, m => m.Contains("expected salvage 2000"));
    }

    [Fact]
    public void Salvage_read_as_unclear_is_a_miss_not_wrong_ore()
    {
        var r = EvalScorer.Score([PingCase([Salvage(2000)], ReadUnclear())], OreCatalog.Default);

        Assert.Equal(0, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.Single(r.Misses);
    }

    [Fact]
    public void Salvage_expectation_whose_number_reads_as_complex_is_a_miss()
    {
        // Made-up ores: 4000 = Alpha x4 and Beta x2 is Complex (ores are tried before ground), so a "salvage" label for it is never exact.
        var overlap = OreCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(
            """{ "maxRocks": 6, "ores": [ { "name": "Alpha", "signature": 1000 }, { "name": "Beta", "signature": 2000 } ] }""")));
        var r = EvalScorer.Score([PingCase([Salvage(4000)], ReadNum(4000))], overlap);

        Assert.Equal(0, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.False(r.GatePassed);
        Assert.Contains(r.Misses, m => m.Contains("expected salvage 4000"));
    }

    [Fact]
    public void Salvage_read_as_a_single_ore_match_is_wrong_ore()
    {
        // 17080 = Iron x4 is a single-ore Match; a salvage marker drawn as ore is wrong ore.
        Assert.Equal(PingState.Match, PingInterpreter.Interpret(ReadNum(17080), OreCatalog.Default).State);

        var r = EvalScorer.Score([PingCase([Salvage(2000)], ReadNum(17080))], OreCatalog.Default);

        Assert.Equal(0, r.PingsExact);
        Assert.Equal(1, r.WrongOre);
        Assert.False(r.GatePassed);
        Assert.Contains(r.Misses, m => m.Contains("expected salvage 2000"));
        Assert.Contains(r.Misses, m => m.Contains("WRONG ORE") && m.Contains("Iron"));
    }

    [Fact]
    public void Leftover_salvage_read_is_not_wrong_ore()
    {
        var r = EvalScorer.Score([PingCase([Num(3200)], ReadNum(3200), ReadNum(2000))], OreCatalog.Default);

        Assert.Equal(1, r.PingsExact);
        Assert.Equal(0, r.WrongOre);
        Assert.True(r.GatePassed);
    }

    [Fact]
    public void Expected_loads_salvage_kind()
    {
        var path = Path.Combine(Path.GetTempPath(), $"evl-{Guid.NewGuid():N}.expected.json");
        File.WriteAllText(path, """{ "pings": [ { "kind": "Salvage", "number": 2000 } ] }""");
        try
        {
            var e = Expected.Load(path);

            Assert.Equal([new ExpectedPing("Salvage", 2000)], e.Pings);
            var r = EvalScorer.Score([(e, [ReadNum(2000)], null)], OreCatalog.Default);
            Assert.Equal(1, r.PingsExact);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static CompositionRow Row(double pct, string text, int q) => new(pct, text, q, Box);

    private static PanelReading Panel(params CompositionRow[] rows) =>
        new(Box, 12000, 20, 1.5, Badge.Easy, Box, 30.5, rows, 1.0);

    private static ExpectedPanel ExpPanel(params ExpectedRow[] rows) => new(12000, 30.5, "easy", rows);

    [Fact]
    public void Panel_rows_compare_percent_resolved_ore_and_quality()
    {
        var expected = new Expected([], ExpPanel(
            new ExpectedRow(40.00, "Bexalite", 512),
            new ExpectedRow(59.99, "Inert Materials", 0)));

        var exact = EvalScorer.Score([(expected, [], Panel(
            Row(40.005, "BEXALITE (RAW)", 512),
            Row(59.99, "INERT MATERIALS", 0)))], Catalog);

        Assert.Equal(1, exact.PanelsExpected);
        Assert.Equal(2, exact.PanelRowsExpected);
        Assert.Equal(2, exact.PanelRowsExact);
        Assert.True(exact.GatePassed);

        var off = EvalScorer.Score([(expected, [], Panel(
            Row(40.02, "BEXALITE (RAW)", 512),
            Row(59.99, "LINDINIUM (ORE)", 0)))], Catalog);

        Assert.Equal(0, off.PanelRowsExact);
        Assert.Equal(1, off.PanelWrongValue); // row 1: the right ore with a wrong percent
        Assert.Equal(3, off.Misses.Count);
        Assert.False(off.GatePassed);
    }

    [Fact]
    public void Panel_wrong_values_fail_the_gate_but_unclear_readings_count_none()
    {
        var expected = new Expected([], ExpPanel(
            new ExpectedRow(40.00, "Bexalite", 512),
            new ExpectedRow(60.00, "Inert Materials", 0)));
        var rows = new[] { Row(40.00, "BEXALITE (RAW)", 512), Row(60.00, "INERT MATERIALS", 0) };

        var exact = EvalScorer.Score([(expected, [], Panel(rows))], Catalog);
        var wrongMass = EvalScorer.Score([(expected, [], Panel(rows) with { MassKg = 1200 })], Catalog);
        var wrongScu = EvalScorer.Score([(expected, [], Panel(rows) with { TotalScu = 3.05 })], Catalog);
        var wrongQuality = EvalScorer.Score([(expected, [], Panel(Row(40.00, "BEXALITE (RAW)", 52), rows[1]))], Catalog);
        var unclear = Panel() with { TotalScu = null, MassKg = null };

        Assert.Equal(0, exact.PanelWrongValue);
        Assert.True(exact.GatePassed);
        Assert.Equal(1, wrongMass.PanelWrongValue);
        Assert.Equal(2, wrongMass.PanelRowsExact);
        Assert.False(wrongMass.GatePassed);
        Assert.Equal(1, wrongScu.PanelWrongValue);
        Assert.False(wrongScu.GatePassed);
        Assert.Equal(1, wrongQuality.PanelWrongValue);
        Assert.Equal(0, EvalScorer.PanelWrongValue(expected.Panel!, unclear, Catalog));
        Assert.Equal(0, EvalScorer.PanelWrongValue(expected.Panel!, null, Catalog));
    }

    [Fact]
    public void Missing_panel_or_rows_count_as_row_misses()
    {
        var expected = new Expected([], ExpPanel(
            new ExpectedRow(50, "Bexalite", 500),
            new ExpectedRow(50, "Lindinium", 500)));

        var none = EvalScorer.Score([(expected, [], null)], Catalog);
        var shortRead = EvalScorer.Score([(expected, [], Panel(Row(50, "BEXALITE (RAW)", 500)))], Catalog);

        Assert.Equal(0, none.PanelRowsExact);
        Assert.Equal(2, none.Misses.Count);
        Assert.Equal(1, shortRead.PanelRowsExact);
        Assert.False(shortRead.GatePassed);
    }

    [Fact]
    public void Nothing_expected_passes_but_a_phantom_ore_does_not()
    {
        var empty = new Expected([], null);

        Assert.True(EvalScorer.Score([(empty, [], null)], Catalog).GatePassed);

        var phantom = EvalScorer.Score([(empty, [ReadNum(3600)], null)], Catalog);
        Assert.Equal(1, phantom.WrongOre);
        Assert.False(phantom.GatePassed);
    }

    [Fact]
    public void Expected_loads_case_insensitive_json()
    {
        var path = Path.Combine(Path.GetTempPath(), $"evl-{Guid.NewGuid():N}.expected.json");
        File.WriteAllText(path, """
            { "Pings": [ { "kind": "number", "NUMBER": 3200 }, { "kind": "ship" } ],
              "panel": { "massKg": 12000, "totalScu": 30.5, "badge": "easy",
                         "rows": [ { "percent": 40, "ore": "Bexalite", "quality": 512 } ] } }
            """);
        try
        {
            var e = Expected.Load(path);

            Assert.Equal([new ExpectedPing("number", 3200), new ExpectedPing("ship", null)], e.Pings);
            Assert.NotNull(e.Panel);
            Assert.Equal(new ExpectedRow(40, "Bexalite", 512), Assert.Single(e.Panel.Rows));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class FrameLoaderTests
{
    [Fact]
    public void FromPng_gives_top_down_bgra()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"evl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "tiny.png");
        try
        {
            using (var bmp = new Bitmap(3, 2, PixelFormat.Format32bppArgb))
            {
                bmp.SetPixel(0, 0, Color.FromArgb(255, 255, 0, 0));
                bmp.SetPixel(1, 0, Color.FromArgb(255, 0, 255, 0));
                bmp.SetPixel(2, 0, Color.FromArgb(255, 0, 0, 255));
                bmp.SetPixel(0, 1, Color.FromArgb(255, 10, 20, 30));
                bmp.SetPixel(1, 1, Color.FromArgb(255, 255, 255, 255));
                bmp.SetPixel(2, 1, Color.FromArgb(255, 0, 0, 0));
                bmp.Save(path, ImageFormat.Png);
            }

            var f = FrameLoader.FromPng(path);

            Assert.Equal(3, f.Width);
            Assert.Equal(2, f.Height);
            Assert.Equal(new byte[]
            {
                0, 0, 255, 255,   0, 255, 0, 255,   255, 0, 0, 255,
                30, 20, 10, 255,  255, 255, 255, 255, 0, 0, 0, 255,
            }, f.Bgra);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
