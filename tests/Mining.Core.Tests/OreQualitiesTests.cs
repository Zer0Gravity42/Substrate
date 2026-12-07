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

    [Fact]
    public void The_shipped_table_knows_the_qualities_seen_in_play_when_it_is_present()
    {
        var t = OreQualities.Default;
        if (t.Source is null) return; // the third-party table is not in this copy: nothing to check
        // From the owner's refinery terminal, 2026-12-06
        foreach (var (ore, q) in new[] { ("Stileron", 947), ("Stileron", 330), ("Stileron", 517), ("Corundum", 904), ("Taranite", 525), ("Torite", 873), ("Torite", 262), ("Quartz", 899), ("Hephaestanite", 572), ("Copper", 359) })
            Assert.True(t.Fits(ore, q), $"{ore} {q}");
        Assert.False(t.Fits("Stileron", 303));
        // Every ore in the catalog that the table covers has seven or eight values
        foreach (var ore in OreCatalog.Default.Ores.Where(o => t.Knows(o.Name)))
            Assert.InRange(t.ValuesOf(ore.Name).Count, 7, 8);
    }
}
