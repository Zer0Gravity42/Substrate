using Mining.Core.Ores;

namespace Mining.Core.Tests;

public class SignatureMatcherTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;

    private static void AssertSingle(int number, string ore, int count)
    {
        var result = SignatureMatcher.Match(Catalog, number);
        var candidate = Assert.Single(result);
        Assert.Equal(ore, candidate.Ore.Name);
        Assert.Equal(count, candidate.Count);
    }

    [Fact]
    public void Match_3200_IsSavriliumTimes1() => AssertSingle(3200, "Savrilium", 1);

    [Fact]
    public void Match_6400_IsSavriliumTimes2() => AssertSingle(6400, "Savrilium", 2);

    [Fact]
    public void Match_7200_IsBexaliteTimes2() => AssertSingle(7200, "Bexalite", 2);

    [Fact]
    public void Match_12900_IsIceTimes3() => AssertSingle(12900, "Ice", 3);

    [Fact]
    public void Legendary_stops_at_two_rocks()
    {
        Assert.Empty(SignatureMatcher.Match(Catalog, 3200 * 3));
        AssertSingle(3200 * 2, "Savrilium", 2);
    }

    [Fact]
    public void Each_rarity_stops_at_its_own_limit()
    {
        Assert.Equal([2, 3, 4, 5, 6], new[] { Rarity.Legendary, Rarity.Epic, Rarity.Rare, Rarity.Uncommon, Rarity.Common }.Select(Catalog.MaxRocksFor));
        Assert.Equal(6, Catalog.MaxRocks);
        AssertSingle(4300 * 6, "Ice", 6);                          // Common holds six
        Assert.Empty(SignatureMatcher.Match(Catalog, 4300 * 7));   // not seven
        AssertSingle(3400 * 3, "Lindinium", 3);                    // Epic holds three
        Assert.Empty(SignatureMatcher.Match(Catalog, 3400 * 4));   // not four
    }

    [Fact]
    public void No_two_ores_make_the_same_number_under_the_limits()
    {
        var all = Catalog.Ores.SelectMany(o => Enumerable.Range(1, Catalog.MaxRocksFor(o.Rarity)).Select(n => o.Signature * n)).ToList();

        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void An_old_catalog_file_with_only_maxRocks_gives_every_rarity_that_limit()
    {
        var old = OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            """{ "maxRocks": 12, "ores": [ { "name": "Gold", "signature": 100, "rarity": "legendary" } ] }""")));

        Assert.Equal(12, old.MaxRocksFor(Rarity.Legendary));
        Assert.Equal(12, old.MaxRocksFor(Rarity.Common));
        Assert.Equal(12, old.MaxRocks);
    }

    [Theory]
    [InlineData("""{ "ores": [] }""")]
    [InlineData("""{ "maxRocks": 0, "ores": [] }""")]
    [InlineData("""{ "maxRocksByRarity": { "legendary": 2 }, "ores": [] }""")]
    [InlineData("""{ "maxRocksByRarity": { "mythic": 2 }, "maxRocks": 6, "ores": [] }""")]
    public void A_catalog_without_a_usable_limit_for_every_rarity_is_refused(string json)
    {
        Assert.Throws<InvalidDataException>(() => OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))));
    }

    [Fact]
    public void Match_20100_ReturnsEmpty()
    {
        Assert.Empty(SignatureMatcher.Match(Catalog, 20100));
    }

    [Fact]
    public void Match_0AndNegative_ReturnEmpty()
    {
        Assert.Empty(SignatureMatcher.Match(Catalog, 0));
        Assert.Empty(SignatureMatcher.Match(Catalog, -3200));
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        var ore = Catalog.Find("savrilium");

        Assert.NotNull(ore);
        Assert.Equal("Savrilium", ore.Name);
        Assert.Equal(3200, ore.Signature);
    }

    [Fact]
    public void Find_Unknown_ReturnsNull()
    {
        Assert.Null(Catalog.Find("Unobtainium"));
    }

    [Fact]
    public void Default_Has26OresAndTheCarriedClusterLimits()
    {
        Assert.Equal(6, Catalog.MaxRocks);
        Assert.Equal(250_000, Catalog.MaxSignature);
        Assert.Equal(["ROC", "Hand", "Salvage"], Catalog.Ground.Select(g => g.Name));
        Assert.Equal(26, Catalog.Ores.Count);
        Assert.Equal("Quantainium", Catalog.Ores[0].Name);
        Assert.Equal(3170, Catalog.Ores[0].Signature);
        Assert.Equal("Ice", Catalog.Ores[^1].Name);
        Assert.Equal(4300, Catalog.Ores[^1].Signature);
    }
}
