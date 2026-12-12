using System.Text;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

/// <summary>Each ore comes in a few set qualities; a reading that is none of them is held back until it has stood for eight looks.</summary>
public class OreQualitiesTests
{
    private static readonly PixelRect Box = new(0, 0, 10, 10);

    private static OreQualities Table() => OreQualities.Load(new MemoryStream(Encoding.UTF8.GetBytes(
        """{ "source": "test", "ores": { "Gold": [359, 553, 644, 1000, 0, 5000], "Aluminum": [318, 511] } }""")));

    private static PanelReading Rock(string ore, int quality) =>
        new(Box, 5000, 30, 20, Badge.Easy, Box, 10, [new CompositionRow(50, ore, quality, Box), new CompositionRow(50, "INERT MATERIALS", 0, Box)], 0.9);

    [Fact]
    public void A_quality_fits_when_it_is_one_of_the_ores_values()
    {
        var t = Table();
        Assert.True(t.Fits("Gold", 553));
        Assert.True(t.Fits("gold", 1000));
        Assert.False(t.Fits("Gold", 303));
        Assert.Equal([359, 553, 644, 1000], t.ValuesOf("Gold")); // 0 and 5000 are not qualities
    }

    [Fact]
    public void An_ore_the_table_does_not_know_is_not_checked_and_names_match_loosely()
    {
        var t = Table();
        Assert.False(t.Knows("Quantainium"));
        Assert.True(t.Fits("Quantainium", 123));
        Assert.True(t.Fits("Aluminium", 318));
        Assert.False(t.Fits("Aluminium", 319));
        Assert.True(OreQualities.Empty.Fits("Gold", 303));
    }

    [Fact]
    public void An_off_band_quality_is_found_in_a_panels_rows_but_inert_is_not_checked()
    {
        var t = Table();
        Assert.False(RockChecks.QualityOffBand(Rock("GOLD (ORE)", 553), OreCatalog.Default, t));
        Assert.True(RockChecks.QualityOffBand(Rock("GOLD (ORE)", 303), OreCatalog.Default, t));
        Assert.False(RockChecks.QualityOffBand(Rock("INERT MATERIALS", 303), OreCatalog.Default, t));
    }

    [Fact]
    public void An_off_band_reading_waits_for_eight_identical_looks_and_a_good_one_is_not_held()
    {
        var check = new LookCheck(OreCatalog.Default, Table());
        Assert.True(check.Accept(Rock("GOLD (ORE)", 553)));
        for (var n = 1; n <= 7; n++) Assert.False(check.Accept(Rock("GOLD (ORE)", 303)));
        Assert.True(check.Accept(Rock("GOLD (ORE)", 303)));
        Assert.True(check.Accept(Rock("GOLD (ORE)", 644)));
    }

    [Fact]
    public void Without_a_table_nothing_is_held_for_its_quality()
    {
        var check = new LookCheck(OreCatalog.Default, OreQualities.Empty);
        Assert.True(check.Accept(Rock("GOLD (ORE)", 303)));
        Assert.True(new LookCheck().Accept(Rock("GOLD (ORE)", 303)));
    }

    [Theory]
    [InlineData(590, 553)]   // 37 below 553, 54 above
    [InlineData(600, 644)]   // 47 above 553, 44 below 644
    [InlineData(553, 553)]   // a value of the ore stays
    [InlineData(456, 359)]   // half way between 359 and 553: the lower one
    [InlineData(0, 359)]     // below the lowest
    [InlineData(-40, 359)]
    [InlineData(5000, 1000)] // above the highest
    public void A_quality_snaps_to_the_nearest_value_the_ore_comes_in(int typed, int expected)
    {
        Assert.Equal(expected, Table().Snap("Gold", typed));
    }

    [Fact]
    public void An_ore_the_table_does_not_know_is_left_as_typed()
    {
        Assert.Equal(123, Table().Snap("Quantainium", 123));
        Assert.Equal(456, OreQualities.Empty.Snap("Gold", 456));
        Assert.False(Table().Knows(""));
    }

    [Fact]
    public void A_snap_never_lands_below_the_least_quality_the_blueprint_takes()
    {
        var t = Table();
        Assert.Equal(553, t.Snap("Gold", 400, atLeast: 500));   // 359 is nearer, but too low
        Assert.Equal(644, t.Snap("Gold", 600, atLeast: 554));
        Assert.Equal(1000, t.Snap("Gold", 100, atLeast: 1000));
        Assert.Equal(359, t.Snap("Gold", 400, atLeast: 0));
    }

    [Fact]
    public void Crafting_adds_quality_zero_below_an_ores_values_but_the_reader_check_does_not()
    {
        var t = Table();
        Assert.Equal([0, 359, 553, 644, 1000], t.CraftingValuesOf("Gold"));
        Assert.Empty(t.CraftingValuesOf("Quantainium")); // not in this table: nothing to snap to
        Assert.False(t.Fits("Gold", 0)); // a rock panel reading 0 is still a misread
        Assert.Equal([359, 553, 644, 1000], t.ValuesOf("Gold"));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(100, 0, 0)]
    [InlineData(179, 0, 0)]    // 179 from 0, 180 from 359
    [InlineData(180, 0, 359)]  // 180 from 0, 179 from 359
    [InlineData(0, 1, 359)]    // a blueprint that needs 1 or more never takes 0
    [InlineData(40, 1, 359)]
    public void Quality_zero_is_a_crafting_value_unless_the_blueprint_needs_more(int typed, int atLeast, int expected)
    {
        Assert.Equal(expected, OreQualities.Snap(Table().CraftingValuesOf("Gold"), typed, atLeast));
    }

    [Fact]
    public void Nearest_works_on_any_list_of_values()
    {
        Assert.Equal(20, OreQualities.Nearest([10, 20, 30], 24));
        Assert.Equal(20, OreQualities.Nearest([30, 10, 20], 25)); // a tie goes down; order does not matter
        Assert.Equal(7, OreQualities.Nearest([], 7));
    }

    [Fact]
    public void Ingredient_names_with_an_ore_mark_find_their_ore()
    {
        var t = OreQualities.Load(new MemoryStream(Encoding.UTF8.GetBytes(
            """{ "ores": { "Saldynium": [301, 575, 1000], "Pressurized Ice": [322, 1000] } }""")));
        Assert.True(t.Knows("Saldynium ore"));  // the blueprints' name for the harvested ore
        Assert.True(t.Knows("SALDYNIUM (ORE)"));
        Assert.True(t.Knows("pressurized ice"));
        Assert.Equal(575, t.Snap("Saldynium ore", 600));
    }

    [Fact]
    public void Every_blueprint_ingredient_has_its_game_values()
    {
        var t = OreQualities.Default;
        var unknown = Mining.Core.Crafting.BlueprintBook.Default.All
            .SelectMany(b => b.Slots).Select(s => s.Ingredient).Distinct()
            .Where(i => !t.Knows(i)).ToList();
        Assert.Empty(unknown);
    }

    [Fact]
    public void The_shipped_table_is_the_game_files_values()
    {
        // From crafting/qualityquantization in the 4.10.201 game files. The wiki's 4.9 table had Gold 359, Quartz 552,
        // Corundum 318, Janalite 623 and 929, and lacked Carinite's 273.
        var t = OreQualities.Default;
        Assert.Contains("game files", t.Source);
        Assert.Equal([264, 553, 644, 786, 864, 916, 959, 1000], t.ValuesOf("Gold"));
        Assert.Equal([330, 522, 641, 710, 899, 914, 969, 1000], t.ValuesOf("Quartz"));
        Assert.Equal([309, 504, 665, 793, 886, 904, 971, 1000], t.ValuesOf("Corundum"));
        Assert.Equal([269, 596, 632, 732, 898, 926, 964, 1000], t.ValuesOf("Janalite"));
        Assert.Equal([273, 554, 647, 716, 880, 909, 959, 1000], t.ValuesOf("Carinite"));
        Assert.Equal([391, 515, 663, 794, 807, 938, 978, 1000], t.ValuesOf("Yormandi eye"));
    }

    [Fact]
    public void The_shipped_table_knows_the_qualities_seen_in_play()
    {
        var t = OreQualities.Default;
        Assert.NotNull(t.Source); // it ships with the app: a release without it checks no quality
        // From the owner's refinery terminal, 2026-12-06
        foreach (var (ore, q) in new[] { ("Stileron", 947), ("Stileron", 330), ("Stileron", 517), ("Corundum", 904), ("Taranite", 525), ("Torite", 873), ("Torite", 262), ("Quartz", 899), ("Hephaestanite", 572), ("Copper", 359) })
            Assert.True(t.Fits(ore, q), $"{ore} {q}");
        Assert.False(t.Fits("Stileron", 303));
        // Every ore in the catalog that the table covers has seven or eight values
        foreach (var ore in OreCatalog.Default.Ores.Where(o => t.Knows(o.Name)))
            Assert.InRange(t.ValuesOf(ore.Name).Count, 7, 8);
    }
}
