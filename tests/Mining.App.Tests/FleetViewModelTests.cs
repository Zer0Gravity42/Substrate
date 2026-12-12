using System.Text;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public class FleetViewModelTests
{
    private readonly Settings _settings = new() { LoadoutShip = "Prospector" };
    private int _saves;

    private MainViewModel Vm(Settings? settings = null)
    {
        var s = settings ?? _settings;
        return new MainViewModel(() => s, _ => _saves++, OreCatalog.Default)
        {
            Gear = GearCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(LoadoutTests.Gear))),
        };
    }

    [Fact]
    public void The_saved_ship_is_the_whole_fleet_at_first()
    {
        var vm = Vm();

        var ship = Assert.Single(vm.FleetShips);
        Assert.Equal("Prospector", ship.DisplayName);
        Assert.True(ship.IsActive);
        Assert.True(vm.HasFleet);
        Assert.Equal(ship.Id, vm.ActiveShipId);
    }

    [Fact]
    public void A_saved_loadout_is_kept_as_the_first_ship()
    {
        var saved = new Settings { LoadoutShip = "MOLE", LoadoutHeads = ["Helix I|Rieger-C3|", "", ""] };

        var vm = Vm(saved);

        Assert.Equal("MOLE", Assert.Single(vm.FleetShips).DisplayName);
        Assert.Equal("MOLE", vm.LoadoutShip);
    }

    [Fact]
    public void Adding_a_named_ship_shows_the_nickname_then_the_type_in_brackets_and_makes_it_active()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.NewShipName = "The banana";

        vm.AddShip();

        Assert.Equal(2, vm.FleetShips.Count);
        Assert.Equal("The banana (MOLE)", vm.ActiveShipTitle);
        Assert.Equal("MOLE", vm.LoadoutShip);
        Assert.Equal(3, vm.HeadSlots.Count);
        Assert.False(vm.AddingShip);
    }

    [Fact]
    public void Two_moles_keep_their_own_heads()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.NewShipName = "One";
        vm.AddShip();
        vm.HeadSlots[0].Head = "Helix I"; // not a size 2 head: refused, so it stays the default
        vm.NewShipType = "MOLE";
        vm.NewShipName = "Two";
        vm.AddShip();
        vm.LoadoutGadget = "Sabir";

        var one = vm.FleetShips.Single(f => f.DisplayName == "One (MOLE)");
        var two = vm.FleetShips.Single(f => f.DisplayName == "Two (MOLE)");
        Assert.Equal(two.Id, vm.ActiveShipId);

        vm.ActiveShipId = one.Id;
        Assert.Equal("", _settings.LoadoutGadget);
        Assert.Equal("One (MOLE)", vm.ActiveShipTitle);

        vm.ActiveShipId = two.Id;
        Assert.Equal("Sabir", _settings.LoadoutGadget);
    }

    [Fact]
    public void Editing_a_ship_is_stored_in_its_fleet_entry()
    {
        var vm = Vm();
        vm.HeadSlots[0].Head = "Helix I";
        vm.HeadSlots[0].ModuleSlots[0].Selected = "Rieger-C3";

        Assert.Equal("Helix I|Rieger-C3|", Fleet.Active(_settings)!.Heads[0]);
    }

    [Fact]
    public void Renaming_the_active_ship_changes_the_label_and_saves()
    {
        var vm = Vm();
        var before = _saves;

        vm.ActiveShipName = "Rocky";

        Assert.Equal("Rocky (Prospector)", vm.ActiveShipTitle);
        Assert.Equal("Rocky (Prospector)", vm.FleetShips[0].DisplayName);
        Assert.True(_saves > before);
    }

    [Fact]
    public void Removing_the_active_ship_hands_over_to_another()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.AddShip();

        vm.RemoveActiveShip();

        Assert.Equal("Prospector", Assert.Single(vm.FleetShips).DisplayName);
        Assert.Equal("Prospector", vm.LoadoutShip);
    }

    [Fact]
    public void The_add_row_opens_and_closes()
    {
        var vm = Vm();

        vm.ShowAddShipCommand.Execute(null);
        Assert.True(vm.AddingShip);
        Assert.False(vm.NotAddingShip);

        vm.CancelAddShipCommand.Execute(null);
        Assert.False(vm.AddingShip);
        Assert.True(vm.NotAddingShip);
    }

    [Fact]
    public void Each_seat_of_the_mole_has_a_marker_and_left_is_the_bottom_of_the_picture()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.AddShip();

        var markers = vm.SeatMarkers;

        Assert.True(vm.HasOutline);
        Assert.Equal(3, markers.Count);
        Assert.Equal(["Left", "Right", "Middle"], markers.Select(m => m.Seat));
        Assert.True(markers[0].Y > 280, "left (port) is the bottom with the nose to the left");
        Assert.True(markers[1].Y < 280);
        Assert.True(markers[2].X < markers[0].X, "the middle turret is nearer the front");
        Assert.Single(markers, m => m.IsSelected);
    }

    [Fact]
    public void Clicking_a_marker_selects_that_seat_and_its_head_shows_in_the_parts_list()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.AddShip();

        vm.SeatMarkers[1].Select.Execute(null);

        Assert.True(vm.SeatMarkers[1].IsSelected);
        Assert.StartsWith("2", vm.EditSeatTitle, StringComparison.Ordinal);
        Assert.Contains(vm.EditParts, p => p.IsFitted && p.Name == "Arbor MH2");
        Assert.Equal(["HEAD", "MODULE 1", "MODULE 2"], vm.EditSegments.Select(s => s.Label));
    }

    [Fact]
    public void Choosing_a_module_in_the_list_fits_it_and_lifts_the_final_power()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.AddShip();
        var basePower = vm.EditStats[0].Final;
        vm.SelectSegment(0);

        vm.EditParts.Single(p => p.Name == "Rieger-C3").Pick.Execute(null);

        Assert.Equal("Rieger-C3", vm.HeadSlots[0].ModuleSlots[0].Selected);
        Assert.Contains(vm.EditParts, p => p.IsFitted && p.Name == "Rieger-C3");
        Assert.NotEqual(basePower, vm.EditStats[0].Final);
        Assert.True(vm.EditStats[0].Changed);
        Assert.Contains("Rieger-C3", Fleet.Active(_settings)!.Heads[0], StringComparison.Ordinal);
    }

    // ---- the parts list has a search box: type to find a laser or a module ----

    // The real shipped gear, so the lists are as long as a player sees them (the small test catalog has one laser and one module).
    private MainViewModel MoleVm()
    {
        var s = new Settings { LoadoutShip = "Prospector" };
        var vm = new MainViewModel(() => s, _ => _saves++, OreCatalog.Default) { Gear = GearCatalog.Default };
        vm.NewShipType = "MOLE";
        vm.AddShip();
        return vm;
    }

    [Fact]
    public void A_module_in_the_parts_list_shows_its_power_and_resistance_arrows()
    {
        var vm = MoleVm();
        vm.SelectSegment(0);

        var brandt = vm.EditParts.Single(p => p.Name.StartsWith("Brandt", StringComparison.Ordinal));

        Assert.Equal(["↑ Power (more)", "↑ Resistance (more)"], brandt.Ups.Select(e => e.Arrow + " " + e.Label));
        Assert.Empty(brandt.Downs);
    }

    [Fact]
    public void A_laser_in_the_parts_list_shows_its_arrows_as_a_gadget_does()
    {
        var vm = MoleVm();
        vm.SelectSegment(-1);

        var arbor = vm.EditParts.Single(p => p.Name.StartsWith("Arbor MH2", StringComparison.Ordinal));

        Assert.Equal(["↑ Resistance (more)", "↑ Charge window (more)"], arbor.Ups.Select(e => e.Arrow + " " + e.Label));
        Assert.Equal(["↓ Instability (less)"], arbor.Downs.Select(e => e.Arrow + " " + e.Label));
    }

    [Fact]
    public void The_modules_are_listed_alphabetically_with_empty_first()
    {
        var vm = MoleVm();
        vm.SelectSegment(0);

        var names = vm.EditParts.Select(p => p.Name).ToList();

        Assert.Equal("Empty", names[0]);
        var rest = names.Skip(1).ToList();
        Assert.True(rest.Count > 2, "the Mole's module list should have several modules");
        Assert.Equal(rest.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), rest);
    }

    [Fact]
    public void Typing_in_the_search_box_narrows_the_lasers_to_the_ones_that_match_in_any_case()
    {
        var vm = MoleVm();
        var all = vm.EditParts.Count;

        vm.PartSearch = "hElIx";

        Assert.NotEmpty(vm.EditParts);
        Assert.True(vm.EditParts.Count < all);
        Assert.All(vm.EditParts, p => Assert.Contains("Helix", p.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_search_works_on_the_modules_of_the_selected_slot_too()
    {
        var vm = MoleVm();
        vm.SelectSegment(0);

        vm.PartSearch = "rieger";

        Assert.NotEmpty(vm.EditParts);
        Assert.All(vm.EditParts, p => Assert.Contains("Rieger", p.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_word_typed_has_to_match_so_a_longer_search_is_narrower()
    {
        var vm = MoleVm();
        vm.SelectSegment(0);
        vm.PartSearch = "rieger";
        var one = vm.EditParts.Count;

        vm.PartSearch = "rieger c3";

        Assert.True(vm.EditParts.Count is > 0 && vm.EditParts.Count < one);
        Assert.Contains(vm.EditParts, p => p.Name == "Rieger-C3");
    }

    [Fact]
    public void A_search_with_no_match_says_so_and_clearing_it_brings_the_list_back()
    {
        var vm = MoleVm();
        var all = vm.EditParts.Count;

        vm.PartSearch = "zzzz";
        Assert.Empty(vm.EditParts);
        Assert.True(vm.PartSearchNoMatch);

        vm.PartSearch = "";
        Assert.Equal(all, vm.EditParts.Count);
        Assert.False(vm.PartSearchNoMatch);
    }

    [Fact]
    public void Picking_a_part_from_a_search_fits_it_and_clears_the_search()
    {
        var vm = MoleVm();
        vm.SelectSegment(0);
        vm.PartSearch = "rieger c3";

        vm.EditParts.Single(p => p.Name == "Rieger-C3").Pick.Execute(null);

        Assert.Equal("Rieger-C3 Module", vm.HeadSlots[0].ModuleSlots[0].Selected);
        Assert.Equal("", vm.PartSearch);
    }

    [Fact]
    public void Choosing_another_slot_or_seat_starts_with_an_empty_search_and_the_hint_names_what_is_searched()
    {
        var vm = MoleVm();
        Assert.Equal("Search lasers", vm.PartSearchHint);
        vm.PartSearch = "helix";

        vm.SelectSegment(0);
        Assert.Equal("", vm.PartSearch);
        Assert.Equal("Search modules", vm.PartSearchHint);

        vm.PartSearch = "rieger";
        vm.SeatMarkers[1].Select.Execute(null);
        Assert.Equal("", vm.PartSearch);
        Assert.Equal("Search lasers", vm.PartSearchHint);
    }

    [Fact]
    public void Choosing_another_head_rebuilds_the_module_slots_and_goes_back_to_the_head()
    {
        var vm = Vm();
        vm.SeatMarkers[0].Select.Execute(null);
        vm.SelectSegment(0);

        vm.SelectSegment(-1);
        vm.EditParts.Single(p => p.Name == "Helix I").Pick.Execute(null);

        Assert.Equal("Helix I", vm.EditHeadName);
        Assert.Equal(["HEAD", "MODULE 1", "MODULE 2"], vm.EditSegments.Select(s => s.Label)); // the Helix has two slots
    }

    [Fact]
    public void Switching_ships_goes_back_to_the_first_seat()
    {
        var vm = Vm();
        vm.NewShipType = "MOLE";
        vm.AddShip();
        vm.SeatMarkers[2].Select.Execute(null);

        vm.ActiveShipId = vm.FleetShips.First(f => f.DisplayName == "Prospector").Id;

        Assert.Single(vm.SeatMarkers);
        Assert.True(vm.SeatMarkers[0].IsSelected);
    }

    [Fact]
    public void Changing_the_active_ships_type_keeps_the_nickname()
    {
        var vm = Vm();
        vm.ActiveShipName = "Rocky";

        vm.LoadoutShip = "MOLE";

        Assert.Equal("Rocky (MOLE)", vm.ActiveShipTitle);
        Assert.Equal(3, vm.HeadSlots.Count);
    }
}
