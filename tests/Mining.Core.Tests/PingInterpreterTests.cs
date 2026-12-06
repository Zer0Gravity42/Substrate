using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class PingInterpreterTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;
    private static readonly PixelRect Box = new(10, 20, 64, 24);

    private static PingResult InterpretNumber(int? number) =>
        PingInterpreter.Interpret(new PingReading(PingReadKind.Number, Box, number, number?.ToString()), Catalog);

    private static OreCatalog Load(string json) => OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));

    private static PingResult Interpret(OreCatalog catalog, int number) =>
        PingInterpreter.Interpret(new PingReading(PingReadKind.Number, Box, number, number.ToString()), catalog);

    private static IEnumerable<string> Ground(PingResult r) => r.Ground.Select(g => $"{g.Kind.Name} x{g.Count}");

    [Fact]
    public void Number3200_IsMatchSavriliumTimes1()
    {
        var result = InterpretNumber(3200);

        Assert.Equal(PingState.Match, result.State);
        Assert.Equal(3200, result.Number);
        Assert.Equal(Box, result.Bounds);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal("Savrilium", candidate.Ore.Name);
        Assert.Equal(1, candidate.Count);
    }

    [Fact]
    public void Two_ores_that_make_the_same_number_are_complex()
    {
        // Made-up ores: 200 is Alpha x2 and Beta x1. The real catalog has no such overlap under the cluster limits.
        var overlap = Load("""{ "maxRocks": 12, "ores": [ { "name": "Alpha", "signature": 100 }, { "name": "Beta", "signature": 200 } ] }""");

        var result = Interpret(overlap, 200);

        Assert.Equal(PingState.Complex, result.State);
        Assert.Equal(2, result.Candidates.Count);
    }

    [Fact]
    public void Number20100_IsNoMatch()
    {
        var result = InterpretNumber(20100);

        Assert.Equal(PingState.NoMatch, result.State);
        Assert.Empty(result.Candidates);
        Assert.Empty(result.Ground);
    }

    // ---- Cluster limits ----

    [Theory]
    [InlineData(6400)]   // Savrilium x2: a Legendary cluster holds two rocks
    [InlineData(10200)]  // Lindinium x3: Epic holds three
    [InlineData(14400)]  // Bexalite x4: Rare holds four
    [InlineData(25800)]  // Ice x6: Common holds six
    public void A_cluster_inside_its_rarity_limit_is_an_ore_match(int number)
    {
        Assert.Equal(PingState.Match, InterpretNumber(number).State);
    }

    [Theory]
    [InlineData(9600, PingState.NoMatch)]    // Savrilium x3
    [InlineData(13600, PingState.NoMatch)]   // Lindinium x4
    [InlineData(18000, PingState.Ground)]    // Bexalite x5 (once read as ore); it fits hand x6 and salvage x9 instead
    public void A_cluster_past_its_rarity_limit_is_not_ore(int number, PingState state)
    {
        var result = InterpretNumber(number);

        Assert.Equal(state, result.State);
        Assert.Empty(result.Candidates);
    }

    // ---- Ground deposits and salvage (the number alone cannot tell them apart) ----

    [Fact]
    public void A_number_only_salvage_fits_is_Salvage()
    {
        var result = InterpretNumber(2000);

        Assert.Equal(PingState.Salvage, result.State);
        Assert.Equal(2000, result.Number);
        Assert.Equal(Box, result.Bounds);
        Assert.Empty(result.Candidates);
        Assert.Equal(["Salvage x1"], Ground(result));
        Assert.Equal(PingState.Salvage, InterpretNumber(10000).State); // salvage x5, no ROC or hand count fits
    }

    [Theory]
    [InlineData(3000, new[] { "Hand x1" })]
    [InlineData(4000, new[] { "ROC x1", "Salvage x2" })]
    [InlineData(6000, new[] { "Hand x2", "Salvage x3" })]
    [InlineData(12000, new[] { "ROC x3", "Hand x4", "Salvage x6" })]
    public void A_ground_number_lists_every_kind_it_fits(int number, string[] kinds)
    {
        var result = InterpretNumber(number);

        Assert.Equal(PingState.Ground, result.State);
        Assert.Equal(number, result.Number);
        Assert.Empty(result.Candidates);
        Assert.Equal(kinds, Ground(result));
    }

    [Fact]
    public void A_number_that_fits_an_ore_is_never_read_as_ground()
    {
        var overlap = Load("""{ "maxRocks": 6, "ores": [ { "name": "Smallite", "signature": 4000 } ] }""");

        var result = Interpret(overlap, 4000);

        Assert.Equal(PingState.Match, result.State);
        Assert.Empty(result.Ground);
    }

    [Fact]
    public void A_catalog_with_its_own_ground_list_uses_it()
    {
        var own = Load("""{ "maxRocks": 6, "ground": [ { "name": "Crate", "perUnit": 500, "maxCount": 4 } ], "ores": [ { "name": "Gold", "signature": 3585 } ] }""");

        Assert.Equal(PingState.Ground, Interpret(own, 1500).State);
        Assert.Equal(["Crate x3"], Ground(Interpret(own, 1500)));
        Assert.Equal(PingState.NoMatch, Interpret(own, 3000).State); // the default kinds are not added to a list that is given
    }

    [Fact]
    public void A_number_above_the_largest_signature_is_a_misread()
    {
        var result = InterpretNumber(260000);

        Assert.Equal(PingState.Unclear, result.State);
        Assert.Empty(result.Candidates);
        Assert.Empty(result.Ground);
    }

    [Theory]
    [InlineData(11700, "Torite", 3)]
    [InlineData(15600, "Torite", 4)]
    [InlineData(17080, "Iron", 4)]
    public void NonMultipleOf2000_IsUnchangedMatch(int number, string ore, int count)
    {
        var result = InterpretNumber(number);

        Assert.Equal(PingState.Match, result.State);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(ore, candidate.Ore.Name);
        Assert.Equal(count, candidate.Count);
    }

    [Fact]
    public void ShipReading_IsShipEvenWithMatchingNumber()
    {
        var reading = new PingReading(PingReadKind.Ship, Box, Number: 3200);

        var result = PingInterpreter.Interpret(reading, Catalog);

        Assert.Equal(PingState.Ship, result.State);
        Assert.Empty(result.Candidates);
        Assert.Equal(Box, result.Bounds);
    }

    [Fact]
    public void UnclearReading_IsUnclearAndKeepsRaw()
    {
        var reading = new PingReading(PingReadKind.Unclear, Box, Raw: "3?00", Confidence: 0.4);

        var result = PingInterpreter.Interpret(reading, Catalog);

        Assert.Equal(PingState.Unclear, result.State);
        Assert.Equal("3?00", result.Raw);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public void NumberReadingWithoutNumber_IsUnclear()
    {
        var result = InterpretNumber(null);

        Assert.Equal(PingState.Unclear, result.State);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public void UnknownIconFlag_DefaultsFalseAndLeavesUnclearUnclear()
    {
        Assert.False(new PingReading(PingReadKind.Unclear, Box).UnknownIcon);
        Assert.Null(new PingReading(PingReadKind.Unclear, Box).Reason);

        var result = PingInterpreter.Interpret(new PingReading(PingReadKind.Unclear, Box, Raw: "20,100", UnknownIcon: true, Reason: "possible untrained digit"), Catalog);

        Assert.Equal(PingState.Unclear, result.State);
        Assert.Empty(result.Candidates);
    }
}
