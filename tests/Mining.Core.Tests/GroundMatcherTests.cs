using Mining.Core.Ores;

namespace Mining.Core.Tests;

public class GroundMatcherTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;

    private static IEnumerable<string> Kinds(int number) => GroundMatcher.Match(Catalog, number).Select(g => $"{g.Kind.Name} x{g.Count}");

    [Fact]
    public void Twelve_thousand_fits_ROC_3_Hand_4_and_Salvage_6() =>
        Assert.Equal(["ROC x3", "Hand x4", "Salvage x6"], Kinds(12000));

    [Fact]
    public void Four_thousand_fits_ROC_1_and_Salvage_2() =>
        Assert.Equal(["ROC x1", "Salvage x2"], Kinds(4000));

    [Fact]
    public void Three_thousand_fits_Hand_1_only() =>
        Assert.Equal(["Hand x1"], Kinds(3000));

    [Fact]
    public void Each_kind_stops_at_its_own_largest_field()
    {
        Assert.Equal(["ROC x15", "Hand x20", "Salvage x30"], Kinds(60000));
        Assert.Empty(Kinds(62000));                                  // salvage x31 is past 30
        Assert.Equal(["ROC x30", "Hand x40"], Kinds(120000));       // salvage x60 is past 30
        Assert.Equal(["Hand x50"], Kinds(150000));                  // hand holds up to 50
        Assert.Empty(Kinds(153000));                                 // hand x51 is past it
    }

    [Fact]
    public void A_number_that_is_nobodys_multiple_fits_nothing()
    {
        Assert.Empty(Kinds(3001));
        Assert.Empty(Kinds(0));
        Assert.Empty(Kinds(-4000));
    }

    [Fact]
    public void An_old_file_without_a_ground_list_gets_the_default_kinds()
    {
        var old = OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{ "maxRocks": 6, "ores": [] }""")));

        Assert.Equal(["ROC", "Hand", "Salvage"], old.Ground.Select(g => g.Name));
        Assert.Equal(250_000, old.MaxSignature);
    }

    [Fact]
    public void Only_the_salvage_kind_is_salvage()
    {
        Assert.Equal([false, false, true], Catalog.Ground.Select(g => g.IsSalvage));
    }

    [Fact]
    public void Describe_and_TagText_say_the_kinds()
    {
        Assert.Equal("ROC ×3 / Hand ×4 / Salvage ×6", GroundMatcher.Describe(GroundMatcher.Match(Catalog, 12000)));
        Assert.Equal("ROC / Hand / Salvage", GroundMatcher.TagText(GroundMatcher.Match(Catalog, 12000)));
        Assert.Equal("Hand ×1", GroundMatcher.TagText(GroundMatcher.Match(Catalog, 3000)));
    }

    [Theory]
    [InlineData("""{ "maxRocks": 6, "ground": [ { "name": "", "perUnit": 5, "maxCount": 2 } ], "ores": [] }""")]
    [InlineData("""{ "maxRocks": 6, "ground": [ { "name": "X", "perUnit": 0, "maxCount": 2 } ], "ores": [] }""")]
    [InlineData("""{ "maxRocks": 6, "ground": [ { "name": "X", "perUnit": 5, "maxCount": 0 } ], "ores": [] }""")]
    public void A_ground_entry_needs_a_name_a_number_and_a_count(string json)
    {
        Assert.Throws<InvalidDataException>(() => OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))));
    }
}
