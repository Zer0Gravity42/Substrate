using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public class LoadoutTests
{
    internal const string Gear = """
        { "source": "test gear",
          "heads": [
            { "name": "Arbor MH1", "size": 1, "moduleSlots": 1, "maxPower": 2340, "minPower": 117, "resistancePct": 25, "optimalRange": 60, "maxRange": 180 },
            { "name": "Helix I", "size": 1, "moduleSlots": 2, "maxPower": 3900, "minPower": 780, "resistancePct": -30, "optimalRange": 15, "maxRange": 45 },
            { "name": "Arbor MH2", "size": 2, "moduleSlots": 2, "maxPower": 2900, "minPower": 145, "resistancePct": 25, "optimalRange": 90, "maxRange": 270 } ],
          "modules": [ { "name": "Rieger-C3", "kind": "passive", "powerMultiplier": 1.25, "resistancePct": 0 } ],
          "gadgets": [ { "name": "Sabir", "resistancePct": -50 } ],
          "ships": [
            { "name": "Prospector", "seats": [ { "name": "Head", "size": 1, "swappable": true, "defaultHead": "Arbor MH1" } ] },
            { "name": "MOLE", "seats": [ { "name": "Head 1", "size": 2, "swappable": true, "defaultHead": "Arbor MH2" },
                                          { "name": "Head 2", "size": 2, "swappable": true, "defaultHead": "Arbor MH2" },
                                          { "name": "Head 3", "size": 2, "swappable": true, "defaultHead": "Arbor MH2" } ] } ] }
        """;

    private readonly Settings _settings = new();
    private int _saves;

    private MainViewModel Vm()
    {
        var vm = new MainViewModel(() => _settings, _ => _saves++, OreCatalog.Default)
        {
            Gear = GearCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Gear))),
        };
        return vm;
    }

    [Fact]
    public void The_first_ship_comes_with_its_default_heads()
    {
        var vm = Vm();
        Assert.Equal("Prospector", vm.LoadoutShip);
        Assert.Equal("Arbor MH1", Assert.Single(vm.HeadSlots).Head);
        Assert.Single(vm.HeadSlots[0].ModuleSlots);
    }

    [Fact]
    public void A_typed_rock_gets_a_verdict_and_numbers()
    {
        var vm = Vm();
        Assert.Equal("—", vm.VerdictText);
        vm.RockMassText = "10,000";
        vm.RockResistanceText = "30";
        Assert.Equal("CANNOT BREAK", vm.VerdictText);
        Assert.Equal("Bad", vm.VerdictLevel);

        vm.HeadSlots[0].Head = "Helix I";
        Assert.Equal("CAN BREAK", vm.VerdictText);
        Assert.Equal("Good", vm.VerdictLevel);
        Assert.Equal(2, vm.HeadSlots[0].ModuleSlots.Count); // the Helix has two slots
        Assert.Contains(vm.VerdictLines, l => l.Contains("Hold the throttle", StringComparison.Ordinal));
    }

    [Fact]
    public void A_module_raises_the_power_and_the_choice_is_saved_and_restored()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.HeadSlots[0].ModuleSlots[0].Selected = "Rieger-C3";
        vm.LoadoutGadget = "Sabir";
        Assert.Equal("Helix I|Rieger-C3|", _settings.LoadoutHeads[0]);
        Assert.Equal("Sabir", _settings.LoadoutGadget);

        var again = Vm(); // a new start reads the settings
        Assert.Equal("Helix I", again.HeadSlots[0].Head);
        Assert.Equal("Rieger-C3", again.HeadSlots[0].ModuleSlots[0].Selected);
        Assert.Equal("Sabir", again.LoadoutGadget);
    }

    [Fact]
    public void Another_ship_has_its_own_seats_and_forgets_the_old_heads()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.LoadoutShip = "MOLE";
        Assert.Equal(3, vm.HeadSlots.Count);
        Assert.All(vm.HeadSlots, s => Assert.Equal("Arbor MH2", s.Head));
        Assert.Equal(["Arbor MH2"], vm.HeadSlots[0].HeadOptions); // size 2 heads only
    }

    [Fact]
    public void A_MOLE_rock_every_head_breaks_alone_is_judged_with_the_middle_head()
    {
        var vm = Vm();
        _settings.BreakMode = BreakMode.Solo;
        vm.LoadoutShip = "MOLE"; // three Arbor MH2 heads, all the same
        vm.RockMassText = "5000";
        vm.RockResistanceText = "10";

        Assert.Equal("CAN BREAK", vm.VerdictText);
        Assert.Equal("CAN BREAK SOLO · MIDDLE HEAD", vm.BreakHeadline);
    }

    [Fact]
    public void Numbered_head_seats_are_named_by_where_they_are()
    {
        var vm = Vm();
        Assert.Equal(["Head"], vm.HeadSlots.Select(s => s.Seat)); // one seat keeps its name
        vm.LoadoutShip = "MOLE";
        Assert.Equal(["Left", "Right", "Middle"], vm.HeadSlots.Select(s => s.Seat));
        Assert.Equal("Left", MainViewModel.SeatLabel("Head 1", 2, 0));
        Assert.Equal("Right", MainViewModel.SeatLabel("Head 2", 2, 1));
        Assert.Equal("Top turret", MainViewModel.SeatLabel("Top turret", 3, 0)); // other names stay
    }

    [Fact]
    public void Solo_on_a_three_head_ship_says_how_many_heads_it_would_take()
    {
        var vm = Vm();
        vm.LoadoutShip = "MOLE";
        _settings.BreakMode = BreakMode.Solo;
        vm.RockMassText = "20000"; // drains 4,000; one MH2 gets 2,900 through at 0 %
        vm.RockResistanceText = "0";
        Assert.Equal("CANNOT BREAK", vm.VerdictText);
        Assert.Contains("one head gets", vm.VerdictLines[0], StringComparison.Ordinal);
        Assert.DoesNotContain(vm.VerdictLines, l => l.Contains("One head is not enough", StringComparison.Ordinal));
        Assert.Contains(vm.VerdictLines, l => l == "It would take 2 heads like your best one.");
    }

    [Fact]
    public void A_resistance_that_shuts_every_head_out_says_so_plainly()
    {
        var vm = Vm();
        vm.LoadoutShip = "MOLE";
        _settings.BreakMode = BreakMode.Crew;
        vm.RockMassText = "95129";
        vm.RockResistanceText = "86"; // the heads' +25 % makes it 107.5 %: nothing gets through
        Assert.Contains("no power gets through", vm.VerdictLines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("by 100 %", vm.HeadsFootnote, StringComparison.Ordinal);
        Assert.Contains("108 % with your heads", vm.HeadsFootnote, StringComparison.Ordinal);
        Assert.DoesNotContain("Available power: 0", vm.BreakSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(vm.VerdictLines, l => l.Contains("gadget", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void An_unsure_rock_explains_why_in_the_two_calculations_words()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockResistanceText = "50";
        var found = false;
        for (var mass = 1_000; mass <= 40_000 && !found; mass += 250)
        {
            vm.RockMassText = mass.ToString(System.Globalization.CultureInfo.InvariantCulture);
            found = vm.VerdictText == "BORDERLINE";
        }
        Assert.True(found, "no mass between 1,000 and 40,000 kg gave an unsure rock for this head");
        Assert.Contains(vm.VerdictLines, l => l == BreakWording.UnsureExplanation);
        Assert.DoesNotContain(vm.VerdictLines, l => l.Contains("toss-up", StringComparison.Ordinal));
        Assert.StartsWith("BORDERLINE: ", vm.BreakHeadline, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_shows_the_estimated_stable_laser_power_when_the_rock_can_break()
    {
        var vm = Vm();
        vm.RockMassText = "10000";
        vm.RockResistanceText = "30";
        vm.HeadSlots[0].Head = "Helix I";
        Assert.Equal("CAN BREAK", vm.VerdictText);
        Assert.Matches(@"^Estimated stable laser power: \d+ %\.$", vm.StableLaserText);
    }

    [Fact]
    public void The_card_shows_no_stable_laser_power_when_the_rock_cannot_break()
    {
        var vm = Vm();
        vm.RockMassText = "10000";
        vm.RockResistanceText = "30";
        Assert.Equal("CANNOT BREAK", vm.VerdictText);
        Assert.Equal("", vm.StableLaserText);
    }

    [Fact]
    public void The_verdict_does_not_mention_a_second_model()
    {
        var vm = Vm();
        vm.RockMassText = "10000";
        vm.RockResistanceText = "30";
        vm.HeadSlots[0].Head = "Helix I";
        Assert.DoesNotContain(vm.VerdictLines, l => l.Contains("second model", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(vm.VerdictLines, l => l.Contains("Cross-check", StringComparison.Ordinal));
    }

    // ---- the break card's reason: the required power in white, then why, so the card is never an empty box ----

    [Fact]
    public void A_rock_the_heads_cannot_break_says_how_short_they_are()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockMassText = "60000";
        vm.RockResistanceText = "40";
        Assert.Equal("CANNOT BREAK", vm.VerdictText);
        Assert.StartsWith("Required power: 12,000", vm.BreakSummary);
        Assert.Matches(@"^Resistance 40 %.* takes \d+ % of their power, which leaves them [\d,]+ power short\.$", vm.BreakReason);
    }

    [Fact]
    public void A_rock_the_heads_break_says_how_much_power_is_to_spare()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockMassText = "5000";
        vm.RockResistanceText = "10";
        Assert.Equal("CAN BREAK", vm.VerdictText);
        Assert.Matches(@"^Resistance 10 %.* takes \d+ % of their power, which leaves [\d,]+ to spare\.$", vm.BreakReason);
    }

    [Fact]
    public void A_rock_whose_resistance_stops_every_head_says_so_without_a_shortfall()
    {
        var vm = Vm();
        vm.LoadoutShip = "MOLE";
        _settings.BreakMode = BreakMode.Crew;
        vm.RockMassText = "95129";
        vm.RockResistanceText = "86";
        Assert.EndsWith("stops all their power.", vm.BreakReason);
        Assert.DoesNotContain("short", vm.BreakReason, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unsure_rock_gives_the_reason_and_then_why_the_calculations_disagree()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockResistanceText = "50";
        var found = false;
        for (var mass = 1_000; mass <= 40_000 && !found; mass += 250)
        {
            vm.RockMassText = mass.ToString(System.Globalization.CultureInfo.InvariantCulture);
            found = vm.VerdictText == "BORDERLINE";
        }
        Assert.True(found, "no mass between 1,000 and 40,000 kg gave an unsure rock for this head");
        Assert.EndsWith(BreakWording.UnsureExplanation, vm.BreakReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_verdict_the_reason_is_empty()
    {
        Assert.Equal("", Vm().BreakReason);
    }

    [Fact]
    public void The_footnote_names_the_drain_and_the_laser_power()
    {
        var vm = Vm();
        vm.RockMassText = "10000";
        vm.RockResistanceText = "30";
        vm.HeadSlots[0].Head = "Helix I";
        Assert.Matches(@"^Drain is [\d,]+  ·  Laser power is [\d,]+  ·  Resistance 30 %", vm.HeadsFootnote);
        Assert.DoesNotContain("Effective power", vm.HeadsFootnote, StringComparison.Ordinal);
        Assert.DoesNotContain("Required power", vm.HeadsFootnote, StringComparison.Ordinal);
    }

    [Fact]
    public void The_reach_strip_says_how_heavy_a_rock_the_loadout_breaks_at_each_resistance()
    {
        var vm = Vm();
        vm.LoadoutShip = "MOLE";
        _settings.BreakMode = BreakMode.Solo;
        Assert.Equal(["0 %", "20 %", "40 %", "60 %", "80 %"], vm.ReachCells.Select(c => c.ResistanceText));
        Assert.Equal("14,500 kg", vm.ReachCells[0].MassText); // one MH2: 2,900 power over 0.2 per kg
        Assert.StartsWith("Breaks up to ", vm.ReachHeadline);
        Assert.Contains("at 40 % resistance", vm.ReachHeadline);
        Assert.True(vm.ReachCells[2].IsCurrent);

        var solo = vm.ReachCells.Select(c => c.MassText).ToList();
        _settings.BreakMode = BreakMode.Crew;
        Assert.NotEqual(solo, vm.ReachCells.Select(c => c.MassText).ToList());

        vm.RockResistanceText = "20";
        Assert.Contains("at 20 % resistance", vm.ReachHeadline);
        Assert.True(vm.ReachCells[1].IsCurrent);
    }

    [Fact]
    public void The_scanner_fills_the_rock_until_the_player_types()
    {
        var vm = Vm();
        Assert.True(vm.FollowScan);
        vm.RockMassText = "5000";
        Assert.False(vm.FollowScan);
    }

    [Fact]
    public void A_resistance_that_includes_the_laser_is_divided_back_out()
    {
        var vm = Vm();
        vm.RockMassText = "10000";
        vm.RockResistanceText = "37.5"; // 30 x 1.25 as the scanner shows it with an Arbor head
        var with = vm.VerdictLines.ToList();
        vm.ScanIncludesHead = true; // the rock is really 30 %
        var without = vm.VerdictLines.ToList();
        Assert.NotEqual(with[0], without[0]);
        Assert.Contains("1,626", without[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Without_gear_tables_the_page_says_so()
    {
        var vm = new MainViewModel(() => _settings, _ => { }, OreCatalog.Default) { Gear = GearCatalog.Empty };
        Assert.False(vm.HasGear);
        Assert.Contains("not in this build", vm.GearNote, StringComparison.Ordinal);
        Assert.Empty(vm.HeadSlots);
    }

    [Fact]
    public void A_typed_crafted_bonus_is_saved_in_the_rig()
    {
        var vm = Vm();

        vm.SetEditHeadBonus("21.72");

        Assert.Equal("+21.72", vm.EditHeadBonus);
        Assert.False(vm.EditHeadBonusInvalid);
        Assert.Equal(21.72, vm.HeadSlots[0].BonusPct, 6);
        Assert.Equal("Arbor MH1||+21.72%", _settings.LoadoutHeads[0]);
    }

    [Fact]
    public void A_decimal_comma_and_a_percent_sign_are_read_as_a_number()
    {
        var vm = Vm();

        vm.SetEditHeadBonus("21,72 %");

        Assert.Equal(21.72, vm.HeadSlots[0].BonusPct, 6);
    }

    [Fact]
    public void A_bonus_outside_the_range_or_not_a_number_is_refused_and_not_saved()
    {
        var vm = Vm();

        vm.SetEditHeadBonus("80");
        Assert.True(vm.EditHeadBonusInvalid);
        Assert.Equal(0, vm.HeadSlots[0].BonusPct);

        vm.SetEditHeadBonus("lots");
        Assert.True(vm.EditHeadBonusInvalid);
        Assert.Equal(0, vm.HeadSlots[0].BonusPct);
        Assert.Empty(_settings.LoadoutHeads.Where(h => h.Contains('%')));

        vm.SetEditHeadBonus("");
        Assert.False(vm.EditHeadBonusInvalid);
        Assert.Equal("", vm.EditHeadBonus);
    }

    [Fact]
    public void Changing_the_head_clears_the_crafted_bonus()
    {
        var vm = Vm();
        vm.SetEditHeadBonus("10");

        vm.HeadSlots[0].Head = "Helix I";

        Assert.Equal(0, vm.HeadSlots[0].BonusPct);
    }

    [Fact]
    public void The_power_tile_shows_the_boosted_power()
    {
        var vm = Vm();
        vm.SetEditHeadBonus("20");

        var power = vm.EditStats.Single(r => r.Label == "POWER");

        Assert.Equal("2,340", power.Base);
        Assert.Equal("2,808", power.Final);
        Assert.True(power.Changed);
    }

    [Fact]
    public void The_break_settings_write_through_to_the_saved_settings()
    {
        var vm = Vm();
        Assert.Equal(BreakMode.Auto, _settings.BreakMode);

        _settings.BreakMode = BreakMode.Crew;
        Assert.Equal(BreakMode.Crew, _settings.BreakMode);

        vm.CountActiveModules = false;
        Assert.False(_settings.CountActiveModules);
    }

    [Fact]
    public void The_hold_line_says_how_far_off_it_holds()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockMassText = "10000";
        vm.RockResistanceText = "30";

        Assert.Contains("Hold the throttle near 60 % inside 15 m; further off it needs more, up to full power at about 26 m. How power falls off with distance is an estimate.", vm.VerdictLines);
        Assert.Equal("Requires 60 % · to 26 m", Assert.Single(vm.HeadSummaries).RequiresText);
    }

    [Fact]
    public void A_rock_under_the_lasers_minimum_says_where_to_back_off_to()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockMassText = "1000";
        vm.RockResistanceText = "30";

        Assert.Contains("At full power it needs only 6 %, under this laser's 20 % minimum, so up close the charge climbs on its own. "
            + "Back off to about 41 m and hold near 45 %. How power falls off with distance is an estimate.", vm.VerdictLines);
    }

    [Fact]
    public void A_rock_too_small_to_back_off_from_says_so()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.RockMassText = "500";
        vm.RockResistanceText = "30";

        Assert.Contains("At full power it needs only 3 %, under this laser's 20 % minimum, so up close the charge climbs on its own, "
            + "and only the last metres of its reach would bring it down. How power falls off with distance is an estimate.", vm.VerdictLines);
    }

    [Fact]
    public void Crew_mode_marks_the_heads_the_crew_does_not_need()
    {
        var vm = Vm();
        vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
        _settings.BreakMode = BreakMode.Crew;
        vm.RockMassText = "8000";
        vm.RockResistanceText = "30";

        var rows = vm.HeadSummaries;

        // Three equal heads: the Middle one is the head the crew needs (a tie goes to the middle seat).
        Assert.Equal("Not needed", rows[0].RequiresText);
        Assert.Equal("Not needed", rows[1].RequiresText);
        Assert.StartsWith("Requires", rows[2].RequiresText, StringComparison.Ordinal);

        _settings.BreakMode = BreakMode.Solo;
        vm.CountActiveModules = true; // re-plan with the mode just set
        Assert.All(vm.HeadSummaries, r => Assert.StartsWith("Requires", r.RequiresText, StringComparison.Ordinal));
    }
}

public class SignedTests
{
    [Fact]
    public void A_negative_figure_takes_a_true_minus_sign()
    {
        Assert.Equal("+25", MainViewModel.Signed(25));
        Assert.Equal("−30", MainViewModel.Signed(-30));
        Assert.Equal("0", MainViewModel.Signed(0));
    }
}
