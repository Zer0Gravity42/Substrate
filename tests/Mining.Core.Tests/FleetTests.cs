using Mining.Core.Config;
using Mining.Core.Loadout;
using Xunit;

namespace Mining.Core.Tests;

public class FleetTests
{
    [Theory]
    [InlineData("Argo MOLE", "MOLE")]
    [InlineData("MISC Prospector", "Prospector")]
    [InlineData("Prospector", "Prospector")]
    [InlineData("  Drake Golem ", "Golem")]
    [InlineData("", "")]
    public void The_short_type_drops_the_maker(string type, string expected) =>
        Assert.Equal(expected, Fleet.ShortType(type));

    [Fact]
    public void A_nickname_comes_first_with_the_type_after_it_in_brackets()
    {
        var named = new FleetShip { Name = "The banana", ShipType = "Argo MOLE" };
        var plain = new FleetShip { Name = "  ", ShipType = "Argo MOLE" };

        Assert.Equal("The banana (MOLE)", Fleet.DisplayName(named));
        Assert.Equal("Argo MOLE", Fleet.DisplayName(plain));
    }

    [Fact]
    public void A_saved_loadout_becomes_the_first_ship()
    {
        var s = new Settings { LoadoutShip = "Argo MOLE", LoadoutHeads = ["Arbor MH2 Mining Laser|Rieger Module|"], LoadoutGadget = "Sabir" };

        Assert.True(Fleet.Migrate(s, "MISC Prospector"));

        var ship = Assert.Single(s.Fleet);
        Assert.Equal("Argo MOLE", ship.ShipType);
        Assert.Equal(["Arbor MH2 Mining Laser|Rieger Module|"], ship.Heads);
        Assert.Equal("Sabir", ship.Gadget);
        Assert.Equal(ship.Id, s.ActiveShipId);
        Assert.False(Fleet.Migrate(s, "MISC Prospector"));
    }

    [Fact]
    public void A_saved_type_spelt_another_way_takes_the_gear_table_spelling()
    {
        // "Hyun" is the easy way to type the Hyūn; the table's spelling wins.
        var s = new Settings { LoadoutShip = "Gatac Hyun", LoadoutHeads = ["Helix I Mining Laser||"] };
        Fleet.Migrate(s, null);
        s.Fleet.Add(new FleetShip { Id = "other", ShipType = "argo mole" });

        Assert.True(Fleet.MatchTypes(s, t => t is null ? null : new[] { "Gatac Hyūn", "Argo MOLE" }.FirstOrDefault(n => GearCatalog.SameName(n, t))));

        Assert.Equal("Gatac Hyūn", s.LoadoutShip);
        Assert.Equal(["Gatac Hyūn", "Argo MOLE"], s.Fleet.Select(f => f.ShipType));
        Assert.Equal(["Helix I Mining Laser||"], s.LoadoutHeads);
        Assert.False(Fleet.MatchTypes(s, t => t));
    }

    [Fact]
    public void With_nothing_saved_the_fallback_type_is_the_first_ship()
    {
        var s = new Settings();

        Fleet.Migrate(s, "MISC Prospector");

        Assert.Equal("MISC Prospector", Assert.Single(s.Fleet).ShipType);
        Assert.Equal("MISC Prospector", s.LoadoutShip);
    }

    [Fact]
    public void Nothing_is_made_without_a_saved_ship_or_a_fallback()
    {
        var s = new Settings();

        Assert.False(Fleet.Migrate(s, null));
        Assert.Empty(s.Fleet);
    }

    [Fact]
    public void Two_ships_of_one_type_keep_their_own_rigs()
    {
        var s = new Settings();
        Fleet.Migrate(s, "Argo MOLE");
        var first = s.Fleet[0];
        s.LoadoutHeads = ["Arbor MH2 Mining Laser|Rieger Module|"];

        var second = Fleet.Add(s, "Argo MOLE", "Banana");
        s.LoadoutHeads = ["Helix II Mining Laser|Focus Module||"];
        s.LoadoutGadget = "OptiMax";

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(second.Id, s.ActiveShipId);
        Assert.True(Fleet.Select(s, first.Id));
        Assert.Equal(["Arbor MH2 Mining Laser|Rieger Module|"], s.LoadoutHeads);
        Assert.Equal("", s.LoadoutGadget);
        Assert.True(Fleet.Select(s, second.Id));
        Assert.Equal(["Helix II Mining Laser|Focus Module||"], s.LoadoutHeads);
        Assert.Equal("OptiMax", s.LoadoutGadget);
    }

    [Fact]
    public void A_new_ship_starts_with_default_heads_and_a_trimmed_nickname()
    {
        var s = new Settings();
        Fleet.Migrate(s, "MISC Prospector");

        var ship = Fleet.Add(s, "Drake Golem", "  Rocky  ");

        Assert.Equal("Rocky", ship.Name);
        Assert.Empty(ship.Heads);
        Assert.Equal("Drake Golem", s.LoadoutShip);
        Assert.Empty(s.LoadoutHeads);
    }

    [Fact]
    public void A_long_nickname_is_cut()
    {
        var s = new Settings();

        var ship = Fleet.Add(s, "Argo MOLE", new string('x', 100));

        Assert.Equal(Fleet.MaxNameLength, ship.Name.Length);
    }

    [Fact]
    public void Renaming_changes_only_the_nickname()
    {
        var s = new Settings();
        var ship = Fleet.Add(s, "Argo MOLE", "Old");

        Assert.True(Fleet.Rename(s, ship.Id, " New "));
        Assert.False(Fleet.Rename(s, "nope", "x"));

        Assert.Equal("New (MOLE)", Fleet.DisplayName(ship));
        Assert.Equal("Argo MOLE", s.LoadoutShip);
    }

    [Fact]
    public void Removing_the_active_ship_hands_over_to_the_first_left()
    {
        var s = new Settings();
        var a = Fleet.Add(s, "MISC Prospector", "A");
        var b = Fleet.Add(s, "Argo MOLE", "B");

        Assert.True(Fleet.Remove(s, b.Id));

        Assert.Equal(a.Id, s.ActiveShipId);
        Assert.Equal("MISC Prospector", s.LoadoutShip);
    }

    [Fact]
    public void Removing_another_ship_leaves_the_active_one_alone()
    {
        var s = new Settings();
        var a = Fleet.Add(s, "MISC Prospector", "A");
        var b = Fleet.Add(s, "Argo MOLE", "B");

        Assert.True(Fleet.Remove(s, a.Id));

        Assert.Equal(b.Id, s.ActiveShipId);
        Assert.Equal("Argo MOLE", s.LoadoutShip);
    }

    [Fact]
    public void Removing_the_last_ship_clears_the_loadout()
    {
        var s = new Settings();
        var a = Fleet.Add(s, "MISC Prospector", null);
        s.LoadoutHeads = ["x|y"];
        s.LoadoutGadget = "Sabir";

        Assert.True(Fleet.Remove(s, a.Id));

        Assert.Empty(s.Fleet);
        Assert.Equal("", s.ActiveShipId);
        Assert.Equal("", s.LoadoutShip);
        Assert.Empty(s.LoadoutHeads);
        Assert.Equal("", s.LoadoutGadget);
        Assert.False(Fleet.Remove(s, a.Id));
    }

    [Fact]
    public void Changing_the_type_resets_the_heads()
    {
        var s = new Settings();
        Fleet.Add(s, "Argo MOLE", "B");
        s.LoadoutHeads = ["Arbor MH2 Mining Laser|Rieger Module|"];

        Assert.True(Fleet.ChangeType(s, "Drake Golem"));

        Assert.Equal("Drake Golem", s.LoadoutShip);
        Assert.Empty(s.LoadoutHeads);
        Assert.Equal("B (Golem)", Fleet.DisplayName(Fleet.Active(s)!));
    }

    [Fact]
    public void A_stale_active_id_points_at_the_first_ship()
    {
        var s = new Settings();
        Fleet.Add(s, "Argo MOLE", "B");
        s.ActiveShipId = "gone";

        Assert.True(Fleet.Migrate(s, null));

        Assert.Equal(s.Fleet[0].Id, s.ActiveShipId);
    }
}
