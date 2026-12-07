using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class RockChecksTests
{
    private static readonly PixelRect Box = new(0, 0, 10, 10);

    private static PanelReading Rock(double mass, double scu, double res = 30, double inst = 20, string ore = "GOLD (ORE)") =>
        new(Box, mass, res, inst, Badge.Easy, Box, scu, [new CompositionRow(50, ore, 500, Box)], 0.9);

    [Theory]
    [InlineData(1000.0, 10.0, 10.0)]
    [InlineData(10.0, 10.0, null)]
    [InlineData(60000.0, 10.0, null)]
    public void Volume_of_mass_takes_50_to_5000_kg_an_scu(double kg, double shown, double? want)
    {
        var got = RockChecks.VolumeOfMass(kg, shown);
        if (want is null) Assert.Null(got);
        else Assert.Equal(want.Value, got!.Value, 6);
    }

    [Fact]
    public void Impossible_at_its_bounds()
    {
        Assert.False(RockChecks.Impossible(Rock(10000, 59.30)));
        Assert.True(RockChecks.Impossible(Rock(10000, 59.31)));
        Assert.False(RockChecks.Impossible(Rock(7072, 50)));
        Assert.True(RockChecks.Impossible(Rock(7071, 50)));
    }

    [Fact]
    public void Not_scanned_yet_is_mass_as_volume_with_nothing_else()
    {
        Assert.True(RockChecks.NotScannedYet(Rock(12, 12, 0, 0), OreCatalog.Default));
        Assert.False(RockChecks.NotScannedYet(Rock(12, 12, 0, 0, "ICE"), OreCatalog.Default));
        Assert.False(RockChecks.NotScannedYet(Rock(12, 12, 5, 0), OreCatalog.Default));
    }

    [Fact]
    public void An_impossible_reading_stands_after_eight_identical_looks()
    {
        var check = new LookCheck();
        Assert.True(check.Accept(Rock(5000, 20)));
        for (var n = 1; n <= 7; n++) Assert.False(check.Accept(Rock(5000, 80)));
        Assert.True(check.Accept(Rock(5000, 80)));
    }

    [Fact]
    public void A_mass_one_numeral_off_is_held_for_one_look()
    {
        var check = new MassCheck();
        Assert.False(check.Hold(7148));
        Assert.True(check.Hold(7149));
        Assert.False(check.Hold(7149));
        Assert.False(check.Hold(12345));
    }

    [Fact]
    public void Validation_refuses_a_rock_not_scanned_yet()
    {
        Assert.False(PanelValidator.Validate(Rock(12, 12, 0, 0) with { Rows = [new CompositionRow(100, "GOLD (ORE)", 500, Box)] }, OreCatalog.Default).IsValid);
    }
}
