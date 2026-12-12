using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>
/// The arrows for a laser head and a module, the same as a gadget's: what each raises and lowers, whether that is good, and how
/// much (two arrows at 50 % or more). Power is a module's multiplier as a percentage change; a head has no power to show.
/// </summary>
public class PartEffectsTests
{
    private static string[] Lines(IEnumerable<GadgetEffect> es) => es.Select(e => $"{e.Arrow} {e.Label} {(e.Good ? "good" : "bad")}").ToArray();

    [Fact]
    public void The_shipped_lasers_keep_their_instability_and_charge_rate()
    {
        Assert.Equal(-35, GearCatalog.Default.FindHead("Arbor MH1 Mining Laser")!.InstabilityPct);
        Assert.Equal(40, GearCatalog.Default.FindHead("Lancet MH1 Mining Laser")!.RatePct);
    }

    [Fact]
    public void A_laser_shows_its_resistance_instability_window_and_rate()
    {
        var arbor = GearCatalog.Default.FindHead("Arbor MH1 Mining Laser")!;

        Assert.Equal(["↑ Resistance (more) bad", "↓ Instability (less) good", "↑ Charge window (more) good"], Lines(GadgetEffects.ForHead(arbor)));
    }

    [Fact]
    public void A_laser_with_a_narrow_window_and_a_faster_charge_shows_two_arrows_where_it_is_large()
    {
        var lancet = GearCatalog.Default.FindHead("Lancet MH1 Mining Laser")!;

        Assert.Equal(["↓ Instability (less) good", "↓↓ Charge window (less) bad", "↑ Charge rate (more) good"], Lines(GadgetEffects.ForHead(lancet)));
    }

    [Fact]
    public void A_module_shows_its_power_and_its_resistance()
    {
        var brandt = GearCatalog.Default.FindModule("Brandt Module")!;

        Assert.Equal(["↑ Power (more) good", "↑ Resistance (more) bad"], Lines(GadgetEffects.ForModule(brandt)));
    }

    [Fact]
    public void A_module_that_lowers_power_shows_a_down_arrow_that_is_bad()
    {
        var focus = new MiningModule("Focus III", "passive", 0.95, 0, null, WindowPct: 40);

        Assert.Equal(["↓ Power (less) bad", "↑ Charge window (more) good"], Lines(GadgetEffects.ForModule(focus)));
    }

    [Fact]
    public void A_module_that_multiplies_power_by_one_and_a_half_gets_two_arrows()
    {
        var surge = new MiningModule("Surge", "passive", 1.5, 0, null);

        Assert.Equal(["↑↑ Power (more) good"], Lines(GadgetEffects.ForModule(surge)));
    }

    [Fact]
    public void A_part_with_no_changes_shows_no_arrows()
    {
        Assert.Empty(GadgetEffects.ForModule(new MiningModule("Plain", "passive", 1.0, 0, null)));
        Assert.Empty(GadgetEffects.ForHead(new LaserHead("Plain", 1, 0, 3000, 300, 0, 60, 180)));
    }
}
