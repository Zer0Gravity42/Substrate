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
        Assert.Equal(45, RefineryMethods.DefaultBaseYields[RefineryMethods.Dinyx]);
        Assert.Equal(45, RefineryMethods.DefaultBaseYields[RefineryMethods.Ferron]);
        Assert.Equal(45, RefineryMethods.DefaultBaseYields[RefineryMethods.Pyrometric]);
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

    // ---- PercentFor: base yield x (1 + station bonus / 100) ----

    [Theory]
    [InlineData("Savrilium", 45.45)] // 45 x 1.01
    [InlineData("Gold", 47.25)]      // 45 x 1.05
    [InlineData("Ice", 49.5)]        // 45 x 1.10
    [InlineData("Bexalite", 48.6)]   // 45 x 1.08, the owner's Levski order
    [InlineData("Unobtainium", 45)]
    public void PercentFor_Levski_WithFixture(string ore, double expected)
    {
        Assert.Equal(expected, RefineryYield.PercentFor(ore, new Settings(), Fixture()), 6);
    }

    [Fact]
    public void PercentFor_MatchesTheOwnersLevskiIronOrder()
    {
        // 6.5 SCU of Iron through Ferron Exchange at Levski came out as 3.16 SCU. 6.5 x 0.45 x 1.08 = 3.159.
        var uex = StationModifiers.FromUexJson("""{"status":"ok","data":[{"commodity_name":"Iron (Ore)","terminal_name":"Refinement Center - Levski","value":8}]}""", Now);

        var percent = RefineryYield.PercentFor("Iron", new Settings(), uex, Levski, "Ferron Exchange");

        Assert.Equal(3.16, 6.5 * percent / 100, 2);
    }

    [Theory]
    [InlineData("Electrostarolysis", 38.25)]
    [InlineData("Gaskin Process", 38.25)]
    [InlineData("Thermonatic Deposition", 38.25)]
    [InlineData("Cormack Method", 31.5)]
    [InlineData("Kazen Winnowing", 31.5)]
    [InlineData("XCR Reaction", 31.5)]
    public void Every_method_has_its_tier_base(string method, double expected)
    {
        Assert.Equal(expected, RefineryMethods.DefaultBaseYields[method], 6);
    }

    [Fact]
    public void A_moderate_method_at_Levski_uses_its_own_base()
    {
        // Iron at Levski is +8. 38.25 x 1.08 = 41.31 %, so 6.5 SCU in gives 2.685 SCU out.
        var uex = StationModifiers.FromUexJson("""{"status":"ok","data":[{"commodity_name":"Iron (Ore)","terminal_name":"Refinement Center - Levski","value":8}]}""", Now);

        var percent = RefineryYield.PercentFor("Iron", new Settings(), uex, Levski, "Gaskin Process");

        Assert.Equal(41.31, percent, 6);
    }

    [Fact]
    public void A_low_method_uses_its_own_base_even_when_a_high_one_would_be_better()
    {
        Assert.Equal(31.5, RefineryYield.PercentFor("Unobtainium", new Settings(), null, null, "Cormack Method"), 6);
    }

    [Fact]
    public void No_method_still_means_the_best_high_method()
    {
        Assert.Equal(45, RefineryYield.PercentFor("Unobtainium", new Settings(), null, null, null), 6);
    }

    [Fact]
    public void PercentFor_NoUexData_IsBestDefault()
    {
        Assert.Equal(45, RefineryYield.PercentFor("Savrilium", new Settings(), null));
    }

    [Fact]
    public void PercentFor_UserOverride_WinsOverUex()
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["Savrilium"] = 3 };

        Assert.Equal(46.35, RefineryYield.PercentFor("Savrilium", s, Fixture()), 6);
        Assert.Equal(47.25, RefineryYield.PercentFor("Gold", s, Fixture()), 6); // other ores still use UEX
    }

    [Fact]
    public void PercentFor_UserBaseYield_CanMakeAnotherMethodBest()
    {
        var s = new Settings();
        s.MethodBaseYields[RefineryMethods.Ferron] = 50;

        Assert.Equal(50.5, RefineryYield.PercentFor("Savrilium", s, Fixture()), 6);
    }

    [Fact]
    public void PercentFor_UserBaseYield_LowerThanDefault_IsUsed()
    {
        var s = new Settings();
        s.MethodBaseYields[RefineryMethods.Dinyx] = 30;
        s.MethodBaseYields[RefineryMethods.Ferron] = 30;
        s.MethodBaseYields[RefineryMethods.Pyrometric] = 38.25;

        Assert.Equal(38.25, RefineryYield.PercentFor("Unobtainium", s, null)); // Pyrometric is now best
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

        Assert.Equal(45.45, RefineryYield.PercentFor("Savrilium", s, Fixture()), 6);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void PercentFor_NonFiniteOverride_FallsBackToUexThenZero(double bad)
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double> { ["Savrilium"] = bad, ["Unobtainium"] = bad };

        Assert.Equal(45.45, RefineryYield.PercentFor("Savrilium", s, Fixture()), 6);
        Assert.Equal(45, RefineryYield.PercentFor("Unobtainium", s, Fixture()), 6);
    }

    [Theory]
    [InlineData(-500, 0)]
    [InlineData(500, 100)]
    [InlineData(-100, 0)]
    [InlineData(-10, 40.5)]
    public void PercentFor_NeverLeavesZeroToHundred(double modifier, double expected)
    {
        var s = new Settings();
        s.StationModifierOverrides[Levski] = new Dictionary<string, double> { ["Gold"] = modifier };

        Assert.Equal(expected, RefineryYield.PercentFor("Gold", s, Fixture()), 6);
    }

    [Fact]
    public void PercentFor_UserPickedStation()
    {
        var s = new Settings { RefineryStation = MicL5 };

        Assert.Equal(47.7, RefineryYield.PercentFor("Savrilium", s, Fixture()), 6); // 45 x 1.06
        Assert.Equal(45, RefineryYield.PercentFor("Gold", s, Fixture()), 6);        // no MIC-L5 Gold row
    }

    [Fact]
    public void PercentFor_NegativeStationModifier()
    {
        var s = new Settings { RefineryStation = MicL2 };

        Assert.Equal(41.4, RefineryYield.PercentFor("Beryl", s, Fixture()), 6); // 45 x 0.92
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void PercentFor_BlankStation_IsLevski(string? station)
    {
        var s = new Settings { RefineryStation = station! };

        Assert.Equal(47.25, RefineryYield.PercentFor("Gold", s, Fixture()), 6);
    }

    [Fact]
    public void PercentFor_NullCollections_UseDefaults()
    {
        var s = new Settings { MethodBaseYields = null!, StationModifierOverrides = null! };

        Assert.Equal(47.25, RefineryYield.PercentFor("Gold", s, Fixture()), 6);
    }

    [Fact]
    public void PercentFor_CaseInsensitive_AfterJsonRoundTrip()
    {
        var s = new Settings { RefineryStation = "  refinement center - LEVSKI " };
        s.MethodBaseYields["FERRON EXCHANGE"] = 50;
        s.StationModifierOverrides["REFINEMENT CENTER - levski"] =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["SAVRILIUM"] = 3 };

        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;

        Assert.Equal(51.5, RefineryYield.PercentFor("savrilium", loaded, Fixture()), 6); // Ferron 50 x 1.03 override
        Assert.Equal(52.5, RefineryYield.PercentFor("gold", loaded, Fixture()), 6);      // 50 x 1.05 UEX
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
