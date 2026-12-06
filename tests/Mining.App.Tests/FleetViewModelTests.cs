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
