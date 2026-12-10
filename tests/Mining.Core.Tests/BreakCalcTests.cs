using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakCalcTests
{
    private static readonly LaserHead ArborMh1 = new("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180);
    private static readonly LaserHead HelixI = new("Helix I", 1, 2, 3900, 780, -30, 15, 45);
    private static readonly LaserHead ArborMh2 = new("Arbor MH2", 2, 2, 2900, 145, 25, 90, 270);
    private static readonly LaserHead Pitman = new("Pitman", 1, 2, 3900, 780, 25, 40, 45);
    private static readonly Gadget Sabir = new("Sabir", -50);

    private static HeadSetup Bare(LaserHead h) => new(h, []);

    [Fact]
    public void Past_optimal_range_a_head_puts_out_its_share_of_power()
    {
        // Helix I at 30 m, halfway from its 15 m optimal range to its 45 m maximum: half its power, so twice the hold.
        var near = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI)])!;
        var far = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI)], metres: 30)!;

        Assert.Equal(1950, far.Heads[0].Power, 6);
        Assert.Equal(near.Through / 2, far.Through, 6);
        Assert.Equal(1950, far.LinearAvailable, 6);
        Assert.Null(far.HoldPercent); // about 121 %: it cannot be held from there
        Assert.Equal(BreakVerdict.No, far.Verdict);
    }

    [Fact]
    public void Inside_optimal_range_the_distance_changes_nothing()
    {
        var none = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI), Bare(ArborMh1)])!;
        var close = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI), Bare(ArborMh1)], metres: 15)!;

        Assert.Equal(none.Through, close.Through, 6);
        Assert.Equal(none.HoldPercent, close.HoldPercent);
    }

    [Fact]
    public void Each_head_falls_off_by_its_own_ranges()
    {
        // At 40 m the Helix I is at a sixth of its power; the Arbor MH1 is still inside its 60 m.
        var r = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI), Bare(ArborMh1)], metres: 40)!;

        Assert.Equal(3900 / 6.0, r.Heads[0].Power, 6);
        Assert.Equal(2340, r.Heads[1].Power, 6);
    }

    [Fact]
    public void Drain_is_a_fifth_of_the_mass_per_second()
    {
        var r = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI)])!;
        Assert.Equal(2000, r.Drain, 6);
    }

    [Fact]
    public void A_stock_prospector_head_cannot_break_a_10000_kg_30_percent_rock_but_a_helix_can()
    {
        var stock = BreakCalc.Evaluate(10_000, 30, [Bare(ArborMh1)])!;
        Assert.Equal(BreakVerdict.No, stock.Verdict);
        Assert.Equal(1626, stock.Through, 0);
        Assert.Equal(3200, stock.LinearNeeded, 0);

        var helix = BreakCalc.Evaluate(10_000, 30, [Bare(HelixI)])!;
        Assert.Equal(BreakVerdict.Yes, helix.Verdict);
        Assert.Equal(3310, helix.Through, 0);
        Assert.Equal(2532, helix.LinearNeeded, 0);
        Assert.InRange(helix.HoldPercent!.Value, 55, 65);
    }

    [Fact]
    public void A_gadget_on_the_rock_can_turn_a_no_into_an_unsure_or_yes()
    {
        // Arbor MH1 with Sabir (rock resistance 30 -> 15): the main model just breaks it, the linear one does not.
        var r = BreakCalc.Evaluate(10_000, 30, [Bare(ArborMh1)], Sabir)!;
        Assert.Equal(2031, r.Through, 0);
        Assert.True(r.Through >= r.Drain);
        Assert.False(r.LinearCanBreak);
        Assert.Equal(BreakVerdict.Unsure, r.Verdict);
    }

    [Fact]
    public void A_mole_needs_all_three_heads_for_a_20000_kg_40_percent_rock()
    {
        var two = BreakCalc.Evaluate(20_000, 40, [Bare(ArborMh2), Bare(ArborMh2)])!;
        Assert.False(two.Through >= two.Drain);
        var three = BreakCalc.Evaluate(20_000, 40, [Bare(ArborMh2), Bare(ArborMh2), Bare(ArborMh2)])!;
        Assert.Equal(4939, three.Through, 0);
        Assert.True(three.Through >= three.Drain);
        // The linear model says no even with three: the models disagree, so the verdict is unsure.
        Assert.Equal(18286, three.LinearNeeded, 0);
        Assert.Equal(BreakVerdict.Unsure, three.Verdict);
        Assert.Equal(3, three.HeadsNeeded);
    }

    [Fact]
    public void Modules_multiply_power_and_resistance()
    {
        var focus = new MiningModule("Focus III", "passive", 0.95, 0, null);
        var rieger = new MiningModule("Rieger-C3", "passive", 1.25, 0, null);
        var setup = new HeadSetup(Pitman, [focus, rieger]);
        Assert.Equal(3900 * 0.95 * 1.25, setup.Power, 6); // 4631, as the HUD shows
        var brandt = new MiningModule("Brandt", "active", 1.35, 15.5, 5);
        Assert.Equal(1.25 * 1.155, new HeadSetup(Pitman, [brandt]).ResistanceFactor, 6);
    }

    [Fact]
    public void A_rock_too_hard_for_the_head_lets_nothing_through_and_needs_no_count()
    {
        var r = BreakCalc.Evaluate(1_000, 90, [Bare(ArborMh1)])!;
        Assert.Equal(0, r.Through);
        Assert.Equal(BreakVerdict.No, r.Verdict);
        Assert.Null(r.HeadsNeeded);
        Assert.Null(r.HoldPercent);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(-5, 30)]
    [InlineData(double.NaN, 30)]
    public void Nonsense_rocks_give_no_verdict(double mass, double resistance) =>
        Assert.Null(BreakCalc.Evaluate(mass, resistance, [Bare(HelixI)]));

    [Fact]
    public void No_heads_give_no_verdict() => Assert.Null(BreakCalc.Evaluate(1000, 30, []));

    [Fact]
    public void The_gear_table_loads_and_gives_a_seat_its_own_size_of_head()
    {
        const string json = """
            { "source": "t", "heads": [
                { "name": "A1", "size": 1, "moduleSlots": 1, "maxPower": 100, "minPower": 10, "resistancePct": 0, "optimalRange": 10, "maxRange": 20 },
                { "name": "A2", "size": 2, "moduleSlots": 2, "maxPower": 200, "minPower": 20, "resistancePct": 5, "optimalRange": 10, "maxRange": 20 },
                { "name": "", "size": 1, "maxPower": 5 } ],
              "modules": [ { "name": "M", "kind": "passive", "powerMultiplier": 1.1, "resistancePct": 0 } ],
              "gadgets": [ { "name": "G", "resistancePct": -10 } ],
              "ships": [ { "name": "S", "seats": [ { "name": "Head", "size": 2, "swappable": true, "defaultHead": "A2" } ] } ] }
            """;
        var gear = GearCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(2, gear.Heads.Count);
        Assert.Equal(["A2"], gear.HeadsFor(gear.Ships[0].Seats[0]).Select(h => h.Name));
        Assert.NotNull(gear.FindModule("m"));
        Assert.False(gear.IsEmpty);
        Assert.True(GearCatalog.Empty.IsEmpty);
    }

    [Fact]
    public void The_default_gear_catalog_loads() => Assert.NotNull(GearCatalog.Default);

    /// <summary>The table in git (made from the game files by scripts/Update-Gear.ps1) carries every mining ship and its heads.</summary>
    [Fact]
    public void The_shipped_gear_table_has_the_mining_ships_and_their_default_heads()
    {
        using var stream = typeof(GearCatalog).Assembly.GetManifestResourceStream("Mining.Core.Data.mining-gear.json")!;
        var gear = GearCatalog.Load(stream);

        Assert.False(gear.IsEmpty);
        Assert.Contains("Cloud Imperium Games", gear.Source);
        Assert.Equal(["Argo MOLE", "Drake Golem", "Gatac Hyūn", "MISC Prospector"], gear.Ships.Select(s => s.Name).Order());
        foreach (var seat in gear.Ships.SelectMany(s => s.Seats))
            Assert.Contains(gear.FindHead(seat.DefaultHead), gear.HeadsFor(seat));
        Assert.Equal(3, gear.FindShip("Argo MOLE")!.Seats.Count);
        Assert.Equal(4930, gear.FindHead("Helix II Mining Laser")!.MaxPower);
    }

    [Fact]
    public void A_ship_is_found_whatever_its_accents()
    {
        var gear = new GearCatalog(null, [], [], [], [new MiningShip("Gatac Hyūn", [new ShipSeat("Head", 1, true, null)])]);
        Assert.Equal("Gatac Hyūn", gear.FindShip("Gatac Hyun")?.Name);
        Assert.Equal("Gatac Hyūn", gear.FindShip("gatac hyūn")?.Name);
        Assert.Null(gear.FindShip("Gatac"));
    }

    [Fact]
    public void Bonus_multiplies_power_after_the_modules()
    {
        var head = new HeadSetup(HelixI, [new MiningModule("Rieger-C3", "passive", 1.25, 0, null)], 20);

        Assert.Equal(3900 * 1.25 * 1.2, head.Power, 6);
    }

    [Fact]
    public void Bonus_leaves_resistance_alone()
    {
        var bare = new HeadSetup(HelixI, []);
        var boosted = new HeadSetup(HelixI, [], 20);

        Assert.Equal(bare.ResistanceFactor, boosted.ResistanceFactor, 9);
    }
}
