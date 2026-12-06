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
        Assert.True(vm.BreakSolo);

        vm.BreakCrew = true;
        Assert.Equal(BreakMode.Crew, _settings.BreakMode);
        Assert.False(vm.BreakSolo);
        Assert.True(vm.BreakCrew);

        vm.CountActiveModules = false;
        Assert.False(_settings.CountActiveModules);
    }

    [Fact]
    public void Crew_mode_marks_the_heads_the_crew_does_not_need()
    {
        var vm = Vm();
        vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
        vm.BreakCrew = true;
        vm.RockMassText = "8000";
        vm.RockResistanceText = "30";

        var rows = vm.HeadSummaries;

        Assert.StartsWith("Requires", rows[0].RequiresText, StringComparison.Ordinal);
        Assert.Equal("Not needed", rows[1].RequiresText);
        Assert.Equal("Not needed", rows[2].RequiresText);

        vm.BreakSolo = true;
        Assert.All(vm.HeadSummaries, r => Assert.StartsWith("Requires", r.RequiresText, StringComparison.Ordinal));
    }
}
