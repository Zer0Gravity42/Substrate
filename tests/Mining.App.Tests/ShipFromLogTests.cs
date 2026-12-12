using System.Text;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Ores;

namespace Mining.App.Tests;

/// <summary>The Loadout follows the ship Game.log says the player is in, once per ship the log names.</summary>
public class ShipFromLogTests
{
    private readonly Settings _settings = new() { LoadoutShip = "Prospector" };
    private int _saves;

    private MainViewModel Vm() => new(() => _settings, _ => _saves++, OreCatalog.Default)
    {
        Gear = GearCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(LoadoutTests.Gear))),
    };

    [Fact]
    public void The_ship_the_log_names_becomes_the_loadout()
    {
        var vm = Vm();

        vm.ShipFromLog("ARGO_MOLE");

        Assert.Equal("MOLE", vm.LoadoutShip);
        Assert.Equal(2, vm.FleetShips.Count);
        Assert.Contains(vm.Notices, n => n.Contains("MOLE", StringComparison.Ordinal));
    }

    [Fact]
    public void A_pick_by_hand_stands_until_the_log_names_another_ship()
    {
        var vm = Vm();
        var prospector = vm.ActiveShipId;
        vm.ShipFromLog("ARGO_MOLE");

        vm.ActiveShipId = prospector;
        vm.ShipFromLog("ARGO_MOLE");
        Assert.Equal("Prospector", vm.LoadoutShip);

        vm.ShipFromLog("ANVL_Gladiator");
        vm.ShipFromLog("ARGO_MOLE");
        Assert.Equal("MOLE", vm.LoadoutShip);
    }

    [Fact]
    public void The_same_ship_named_another_way_does_not_undo_a_pick_by_hand()
    {
        var vm = Vm();
        var prospector = vm.ActiveShipId;
        vm.ShipFromLog("ARGO_MOLE");
        vm.ActiveShipId = prospector;

        vm.ShipFromLog("Argo MOLE"); // the crew channel names the same ship

        Assert.Equal("Prospector", vm.LoadoutShip);
    }

    [Fact]
    public void A_ship_with_no_mining_gear_changes_nothing()
    {
        var vm = Vm();
        var saves = _saves;

        vm.ShipFromLog("ANVL_Gladiator");
        vm.ShipFromLog(null);

        Assert.Equal("Prospector", vm.LoadoutShip);
        Assert.Equal(saves, _saves);
        Assert.Empty(vm.Notices);
    }

    [Fact]
    public void Already_in_that_ship_changes_nothing()
    {
        var vm = Vm();
        var saves = _saves;

        vm.ShipFromLog("MISC_Prospector");

        Assert.Equal("Prospector", vm.LoadoutShip);
        Assert.Equal(saves, _saves);
        Assert.Empty(vm.Notices);
    }
}
