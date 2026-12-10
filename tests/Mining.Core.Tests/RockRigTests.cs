using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class RockRigTests
{
    private static readonly string[] Helix2 =
    [
        "Helix II Mining Laser|Rieger-C3 Module|Rieger-C3 Module|XTR-XL Module",
        "Helix II Mining Laser|Rieger-C3 Module|Rieger-C3 Module|Focus III Module",
        "Helix II Mining Laser|Rieger-C3 Module|XTR-XL Module|Focus III Module",
    ];

    private static PanelReading Rock(double mass, double resistance) =>
        new(new PixelRect(0, 0, 10, 10), mass, resistance, 970, Badge.Easy, new PixelRect(0, 0, 10, 10), 38.34, [], 0.92);

    // The 2026-12-09 capture: 12,458 kg at 36 %, the game's badge red IMPOSSIBLE, one Helix I with two Rieger-C3 modules that
    // breaks it at about half throttle.
    private static PanelReading ImpossibleBadge(double mass, double resistance) => Rock(mass, resistance) with { Badge = Badge.Impossible };

    private static Settings HelixI() => new()
    {
        LoadoutShip = "Argo MOLE",
        LoadoutHeads = ["Helix I Mining Laser|Rieger-C3 Module|Rieger-C3 Module", "", ""],
        BreakMode = BreakMode.Solo,
    };

    [Fact]
    public void The_verdict_is_the_maths_whatever_the_games_badge_says()
    {
        Assert.Equal(BreakVerdict.Yes, RockRig.Verdict(ImpossibleBadge(12_458, 36), HelixI(), GearCatalog.Default)!.Verdict);
        Assert.Equal(RockRig.Verdict(Rock(12_458, 36), HelixI(), GearCatalog.Default)!.Verdict,
            RockRig.Verdict(ImpossibleBadge(12_458, 36), HelixI(), GearCatalog.Default)!.Verdict);
    }

    [Fact]
    public void A_rock_far_too_heavy_for_the_rig_is_a_clear_no_and_with_no_rig_there_is_no_verdict()
    {
        Assert.Equal(BreakVerdict.No, RockRig.Verdict(Rock(400_000, 90), HelixI(), GearCatalog.Default)!.Verdict);
        Assert.Null(RockRig.Verdict(ImpossibleBadge(12_458, 36), new Settings(), GearCatalog.Default));
    }

    [Fact]
    public void The_saved_ship_gets_one_setup_per_seat_with_its_heads_and_modules()
    {
        var gear = GearCatalog.Default;
        var s = new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = [.. Helix2] };

        var setups = RockRig.Setups(s, gear);

        Assert.Equal(3, setups.Count);
        Assert.All(setups, h => Assert.Equal("Helix II Mining Laser", h.Head.Name));
        Assert.Equal(3, setups[0].Modules.Count);
        Assert.Equal("Focus III Module", setups[1].Modules[2].Name);
    }

    [Fact]
    public void A_MOLE_whose_three_same_heads_all_break_the_rock_is_judged_with_the_middle_head()
    {
        var gear = GearCatalog.Default;
        var same = "Helix II Mining Laser|Rieger-C3 Module|Rieger-C3 Module|Focus III Module";
        var s = new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = [same, same, same], BreakMode = BreakMode.Solo };

        var plan = RockRig.Plan(Rock(11_053, 6), s, gear)!;

        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
        Assert.All(plan.Alone, h => Assert.True(h.PowerThrough >= plan.Result.Drain, "every head breaks it alone"));
        Assert.Equal("Middle", RockRig.SeatLabels(s, gear)[Assert.Single(plan.Seats)]);
    }

    [Fact]
    public void A_seat_with_no_saved_head_takes_its_default_and_no_modules()
    {
        var gear = GearCatalog.Default;
        var setups = RockRig.Setups(new Settings { LoadoutShip = "Argo MOLE" }, gear);
        Assert.Equal(3, setups.Count);
        Assert.All(setups, h => Assert.All(h.Modules, _ => Assert.Fail("no modules were saved")));
    }

    [Fact]
    public void An_unknown_ship_has_no_rig_and_so_no_verdict()
    {
        var gear = GearCatalog.Default;
        Assert.Empty(RockRig.Setups(new Settings { LoadoutShip = "Not a ship" }, gear));
        Assert.Null(RockRig.Verdict(Rock(95129, 86), new Settings { LoadoutShip = "Not a ship" }, gear));
    }

    [Fact]
    public void The_reference_rig_cannot_break_the_reference_rock()
    {
        var gear = GearCatalog.Default;
        var verdict = RockRig.Verdict(Rock(95129, 86), new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = [.. Helix2] }, gear)!;
        Assert.Equal(BreakVerdict.No, verdict.Verdict);
        Assert.InRange(verdict.Drain, 19025, 19027);
    }

    [Fact]
    public void A_scanner_resistance_that_includes_the_laser_is_divided_back_out_first()
    {
        var gear = GearCatalog.Default;
        var plain = new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = [.. Helix2] };
        var includes = new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = [.. Helix2], ScanIncludesHead = true };

        var a = RockRig.Verdict(Rock(95129, 86), plain, gear)!;
        var b = RockRig.Verdict(Rock(95129, 86), includes, gear)!;

        Assert.True(b.Through < a.Through, "the figure already has the laser's factor in it, so the rock itself is more resistant than it shows");
    }

    [Fact]
    public void No_mass_or_resistance_read_means_no_verdict()
    {
        var gear = GearCatalog.Default;
        var s = new Settings { LoadoutShip = "Argo MOLE" };
        Assert.Null(RockRig.Verdict(Rock(0, 0) with { MassKg = null }, s, gear));
        Assert.Null(RockRig.Verdict(Rock(0, 0) with { ResistancePct = null }, s, gear));
    }

    [Fact]
    public void A_gadget_is_advised_only_while_none_is_applied()
    {
        var gear = new GearCatalog(null,
            [new LaserHead("Plain", 1, 0, 3000, 300, 0, 60, 180)],
            [],
            [new Gadget("Sabir", -50, 15, 50, 0, 0)],
            [new MiningShip("Test Ship", [new ShipSeat("Head 1", 1, false, "Plain")])]);
        var s = new Settings { LoadoutShip = "Test Ship" };

        var advice = RockRig.AdviseGadget(Rock(9_500, 50), s, gear)!;
        Assert.Equal(GadgetNeed.Required, advice.Need);
        Assert.Equal("Sabir", advice.Gadget!.Name);

        s.LoadoutGadget = "Sabir";
        Assert.Null(RockRig.AdviseGadget(Rock(9_500, 50), s, gear));
    }

    [Fact]
    public void A_saved_bonus_reaches_the_head_setup()
    {
        var gear = new GearCatalog(null,
            [new LaserHead("Helix I", 1, 2, 3900, 780, -30, 15, 45)],
            [],
            [],
            [new MiningShip("Test Ship", [new ShipSeat("Head 1", 1, false, "Helix I")])]);
        var s = new Settings { LoadoutShip = "Test Ship", LoadoutHeads = ["Helix I||+20%"] };

        var setup = Assert.Single(RockRig.Setups(s, gear));

        Assert.Equal(3900 * 1.2, setup.Power, 6);
    }

    [Fact]
    public void Plan_uses_the_saved_mode_and_active_setting()
    {
        var gear = new GearCatalog(null,
            [new LaserHead("Helix I", 1, 2, 3900, 780, -30, 15, 45), new LaserHead("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180)],
            [new MiningModule("Surge", "active", 1.5, -15.5, 7)],
            [],
            [new MiningShip("Test Ship", [new ShipSeat("Head 1", 1, false, "Helix I"), new ShipSeat("Head 2", 1, false, "Arbor MH1")])]);
        var s = new Settings
        {
            LoadoutShip = "Test Ship",
            LoadoutHeads = ["Helix I|Surge", "Arbor MH1|"],
            BreakMode = BreakMode.Crew,
            CountActiveModules = false,
            ScanIncludesHead = false,
        };

        var without = RockRig.Plan(Rock(20_000, 30), s, gear)!;
        Assert.Equal(BreakMode.Crew, without.Mode);
        Assert.Equal(BreakVerdict.Yes, without.Result.Verdict);
        Assert.Equal([0, 1], without.Seats);
        Assert.InRange(without.Result.Through, 4900, 4950);

        var counted = new Settings { LoadoutShip = "Test Ship", LoadoutHeads = ["Helix I|Surge", "Arbor MH1|"], BreakMode = BreakMode.Crew, CountActiveModules = true, ScanIncludesHead = false };
        var with = RockRig.Plan(Rock(20_000, 30), counted, gear)!;
        Assert.Equal([0], with.Seats);
        Assert.True(with.NeedsActive);
    }
}
