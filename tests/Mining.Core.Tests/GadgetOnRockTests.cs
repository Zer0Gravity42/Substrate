using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>
/// Once a gadget sits on the rock, the game's scanner shows the rock with it: counting the gadget again would halve Sabir's rock
/// twice. The rock as it was when the gadget was applied in the app is remembered; the same rock read since with its resistance
/// lowered by the gadget is one the panel already shows with it.
/// </summary>
public class GadgetOnRockTests
{
    private static readonly Gadget Sabir = new("Sabir", -50);

    [Fact]
    public void The_same_rock_read_with_the_gadgets_resistance_already_counts_it()
    {
        Assert.True(GadgetOnRock.InFigures(Sabir, 9_500, 25, rememberedMassKg: 9_500, rememberedResistancePct: 50));
        Assert.True(GadgetOnRock.InFigures(Sabir, 9_530, 25.6, 9_500, 50)); // the mass within half a percent, the figure rounded
    }

    [Fact]
    public void The_rock_as_applied_another_rock_or_nothing_remembered_does_not()
    {
        Assert.False(GadgetOnRock.InFigures(Sabir, 9_500, 50, 9_500, 50)); // applied before placing: not on it yet
        Assert.False(GadgetOnRock.InFigures(Sabir, 12_000, 25, 9_500, 50)); // another rock
        Assert.False(GadgetOnRock.InFigures(Sabir, 9_500, 25, null, null));
        Assert.False(GadgetOnRock.InFigures(new Gadget("Okunis", 0), 9_500, 50, 9_500, 50)); // no resistance change to tell by
    }

    [Fact]
    public void The_break_plan_does_not_count_a_gadget_the_panel_already_shows()
    {
        var head = new HeadSetup(new LaserHead("Plain", 1, 0, 3000, 300, 0, 60, 180), []);
        var gear = new GearCatalog(null, [head.Head], [], [Sabir], [new MiningShip("Test Ship", [new ShipSeat("Head 1", 1, false, "Plain")])]);
        var s = new Mining.Core.Config.Settings
        {
            LoadoutShip = "Test Ship", LoadoutGadget = "Sabir", LoadoutGadgetRockMassKg = 20_000, LoadoutGadgetRockResistancePct = 50,
        };
        var placed = new Mining.Core.Reading.PanelReading(new Mining.Core.Reading.PixelRect(0, 0, 10, 10), 20_000, 25, 2,
            Mining.Core.Reading.Badge.Easy, new Mining.Core.Reading.PixelRect(0, 0, 10, 10), 38.34, [], 0.92);

        var counted = RockRig.Plan(placed, s, gear)!.Result;
        var once = BreakPlanner.Plan(20_000, 25, [head], null, BreakMode.Solo, true)!.Result;

        Assert.Equal(once.Through, counted.Through, 6);
    }
}
