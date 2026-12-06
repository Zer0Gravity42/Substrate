using System.Text.Json;
using Mining.Core.Config;
using Mining.Core.Pricing;

namespace Mining.Core.Tests;

public sealed class RefineryYieldTests
{
    private const string Levski = "Refinement Center - Levski";
    private const string MicL5 = "Refinement Processing - MIC-L5";
    private const string MicL2 = "Refinement Processing - MIC-L2";

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);

    internal static string FixtureJson() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "uex-refineries-yields.json"));

    private static StationModifiers Fixture() => StationModifiers.FromUexJson(FixtureJson(), Now);

    // ---- RefineryMethods ----

    [Fact]
    public void Methods_TopYieldAndDefaults()
    {
        Assert.Equal(
            new[] { "Dinyx Solventation", "Pyrometric Chromalysis", "Ferron Exchange" }.Order(),
            RefineryMethods.TopYield.Order());
        Assert.Equal(93, RefineryMethods.DefaultBaseYields[RefineryMethods.Dinyx]);
        Assert.Equal(90, RefineryMethods.DefaultBaseYields[RefineryMethods.Ferron]);
        Assert.Equal(88, RefineryMethods.DefaultBaseYields[RefineryMethods.Pyrometric]);
        Assert.Equal(Levski, RefineryMethods.DefaultStation);
    }

    [Fact]
    public void Settings_Defaults()
    {
        var s = new Settings();

        Assert.Equal(Levski, s.RefineryStation);
        Assert.Empty(s.MethodBaseYields);
        Assert.Empty(s.StationModifierOverrides);
    }

    // ---- PercentFor ----

    [Theory]
    [InlineData("Savrilium", 94)] // 93 + 1
    [InlineData("Gold", 98)]      // 93 + 5
    [InlineData("Ice", 100)]      // 93 + 10, capped
    [InlineData("Bexalite", 100)] // 93 + 8, capped
    [InlineData("Unobtainium", 93)]
    public void PercentFor_Levski_WithFixture(string ore, double expected)
    {
        Assert.Equal(expected, RefineryYield.PercentFor(ore, new Settings(), Fixture()));
    }

    [Fact]
    public void PercentFor_NoUexData_IsBestDefault()
    {
        Assert.Equal(93, RefineryYield.PercentFor("Savrilium", new Settings(), null));
    }

    [Fact]
    public void PercentFor_UserOverride_WinsOverUex()
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["Savrilium"] = 3 };

        Assert.Equal(96, RefineryYield.PercentFor("Savrilium", s, Fixture()));
        Assert.Equal(98, RefineryYield.PercentFor("Gold", s, Fixture())); // other ores still use UEX
    }

    [Fact]
    public void PercentFor_UserBaseYield_CanMakeAnotherMethodBest()
    {
        var s = new Settings();
        s.MethodBaseYields[RefineryMethods.Ferron] = 96;

        Assert.Equal(97, RefineryYield.PercentFor("Savrilium", s, Fixture()));
    }

    [Fact]
    public void PercentFor_UserBaseYield_LowerThanDefault_IsUsed()
    {
        var s = new Settings();
        s.MethodBaseYields[RefineryMethods.Dinyx] = 80;

        Assert.Equal(90, RefineryYield.PercentFor("Unobtainium", s, null)); // Ferron 90 is now best
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-5)]
    [InlineData(150)]
    public void PercentFor_BadUserBaseYield_FallsBackToTheDefault(double bad)
    {
        var s = new Settings();
        s.MethodBaseYields[RefineryMethods.Dinyx] = bad;
        s.MethodBaseYields[RefineryMethods.Ferron] = bad;
        s.MethodBaseYields[RefineryMethods.Pyrometric] = bad;

        Assert.Equal(94, RefineryYield.PercentFor("Savrilium", s, Fixture()));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void PercentFor_NonFiniteOverride_FallsBackToUexThenZero(double bad)
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double> { ["Savrilium"] = bad, ["Unobtainium"] = bad };

        Assert.Equal(94, RefineryYield.PercentFor("Savrilium", s, Fixture()));
        Assert.Equal(93, RefineryYield.PercentFor("Unobtainium", s, Fixture()));
    }

    [Theory]
    [InlineData(-500, 0)]
    [InlineData(500, 100)]
    [InlineData(-93, 0)]
    [InlineData(-3, 90)]
    public void PercentFor_NeverLeavesZeroToHundred(double modifier, double expected)
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double> { ["Gold"] = modifier };

        Assert.Equal(expected, RefineryYield.PercentFor("Gold", s, Fixture()));
    }

    [Fact]
    public void PercentFor_UserPickedStation()
    {
        var s = new Settings { RefineryStation = MicL5 };

        Assert.Equal(99, RefineryYield.PercentFor("Savrilium", s, Fixture())); // 93 + 6
        Assert.Equal(93, RefineryYield.PercentFor("Gold", s, Fixture()));      // no MIC-L5 Gold row
    }

    [Fact]
    public void PercentFor_NegativeStationModifier()
    {
        var s = new Settings { RefineryStation = MicL2 };

        Assert.Equal(85, RefineryYield.PercentFor("Beryl", s, Fixture())); // 93 - 8
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void PercentFor_BlankStation_IsLevski(string? station)
    {
        var s = new Settings { RefineryStation = station! };

        Assert.Equal(98, RefineryYield.PercentFor("Gold", s, Fixture()));
    }

    [Fact]
    public void PercentFor_NullCollections_UseDefaults()
    {
        var s = new Settings { MethodBaseYields = null!, StationModifierOverrides = null! };

        Assert.Equal(98, RefineryYield.PercentFor("Gold", s, Fixture()));
    }

    [Fact]
    public void PercentFor_CaseInsensitive_AfterJsonRoundTrip()
    {
        var s = new Settings { RefineryStation = "  refinement center - LEVSKI " };
        s.MethodBaseYields["FERRON EXCHANGE"] = 95;
        s.StationModifierOverrides["REFINEMENT CENTER - levski"] =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["SAVRILIUM"] = 3 };

        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;

        Assert.Equal(98, RefineryYield.PercentFor("savrilium", loaded, Fixture())); // Ferron 95 + override 3
        Assert.Equal(100, RefineryYield.PercentFor("gold", loaded, Fixture()));     // 95 + UEX 5
    }

    // ---- StationModifiers ----

    [Fact]
    public void FromUexJson_ParsesTheFixture()
    {
        var m = Fixture();

        Assert.Equal(Now, m.FetchedAt);
        Assert.Equal(new[] { Levski, MicL2, MicL5 }, m.Stations);
        Assert.Equal(1, m.ModifierFor(Levski, "Savrilium"));      // "Savrilium (Ore)"
        Assert.Equal(5, m.ModifierFor(Levski, "Quantainium"));    // "Quantainium (Raw)"
        Assert.Equal(-8, m.ModifierFor(MicL2, "Beryl"));
        Assert.Equal(13, m.ModifierFor(MicL5, "Titanium"));
    }

    [Fact]
    public void ModifierFor_IsCaseInsensitive_AndTrimsTheStation()
    {
        var m = Fixture();

        Assert.Equal(10, m.ModifierFor("  refinement center - levski ", "ICE"));
        Assert.Equal(8, m.ModifierFor(Levski, " bexalite "));
    }

    [Theory]
    [InlineData(Levski, "Unobtainium")]
    [InlineData(Levski, "Construction Material")]
    [InlineData(Levski, "")]
    [InlineData("Nowhere", "Gold")]
    [InlineData("", "Gold")]
    [InlineData(MicL5, "Gold")]
    public void ModifierFor_Unknown_IsNull(string station, string ore)
    {
        Assert.Null(Fixture().ModifierFor(station, ore));
    }

    [Fact]
    public void FromUexJson_DuplicateRow_LastWins_AndBadRowsAreSkipped()
    {
        const string json = """
            {"status":"ok","data":[
              {"commodity_name":"Gold (Ore)","terminal_name":"A","value":2},
              {"commodity_name":"gold (ore)","terminal_name":"a","value":4},
              {"commodity_name":"Tin (Ore)","terminal_name":"A","value":"x"},
              {"commodity_name":null,"terminal_name":"B","value":1},
              {"terminal_name":"C","value":1},
              {"commodity_name":"Iron (Ore)","terminal_name":"","value":1},
              42
            ]}
            """;

        var m = StationModifiers.FromUexJson(json, Now);

        Assert.Equal(4, m.ModifierFor("A", "Gold"));
        Assert.Null(m.ModifierFor("A", "Tin"));
        Assert.Equal(["A"], m.Stations, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"status":"error","data":[]}""")]
    [InlineData("""{"status":"ok"}""")]
    [InlineData("""{"status":"ok","data":{}}""")]
    [InlineData("[]")]
    public void FromUexJson_Malformed_ThrowsInvalidData(string json)
    {
        Assert.Throws<InvalidDataException>(() => StationModifiers.FromUexJson(json, Now));
    }
}
