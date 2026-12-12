using Mining.Core.Config;
using Mining.Core.Loadout;
using Xunit;

namespace Mining.Core.Tests;

public class FleetFromLogTests
{
    private static readonly string[] Types = ["Argo MOLE", "Drake Golem", "Gatac Hyūn", "MISC Prospector"];

    [Theory]
    [InlineData("ARGO_MOLE", "Argo MOLE")]
    [InlineData("DRAK_Golem", "Drake Golem")]
    [InlineData("GAMA_Hyun", "Gatac Hyūn")]
    [InlineData("MISC_Prospector", "MISC Prospector")]
    [InlineData("argo_mole_teach", "Argo MOLE")]
    [InlineData("Gatac Hyun", "Gatac Hyūn")] // the crew channel's name for the ship
    [InlineData("Argo MOLE", "Argo MOLE")]
    public void A_logged_class_names_the_ship_type_it_is(string logClass, string expected) =>
        Assert.Equal(expected, Fleet.TypeOfLogClass(logClass, Types));

    [Theory]
    [InlineData("ANVL_Gladiator")]
    [InlineData("RSI_Constellation_Andromeda")]
    [InlineData("MISC_Freelancer_MAX")]
    [InlineData("")]
    [InlineData(null)]
    public void A_ship_the_table_does_not_have_names_none(string? logClass) =>
        Assert.Null(Fleet.TypeOfLogClass(logClass, Types));

    private static Settings TwoShips()
    {
        var s = new Settings
        {
            Fleet =
            [
                new FleetShip { Id = "mole", ShipType = "Argo MOLE", Heads = ["Helix II Mining Laser|||"] },
                new FleetShip { Id = "hyun", ShipType = "Gatac Hyūn", Heads = ["Helix I Mining Laser|Rieger-C3 Module|Rieger-C3 Module"] },
            ],
            ActiveShipId = "mole",
            LoadoutShip = "Argo MOLE",
            LoadoutHeads = ["Helix II Mining Laser|||"],
        };
        return s;
    }

    [Fact]
    public void The_saved_ship_of_that_type_becomes_the_active_one()
    {
        var s = TwoShips();

        Assert.True(Fleet.SelectForType(s, "Gatac Hyūn"));

        Assert.Equal("hyun", s.ActiveShipId);
        Assert.Equal("Gatac Hyūn", s.LoadoutShip);
        Assert.Equal(["Helix I Mining Laser|Rieger-C3 Module|Rieger-C3 Module"], s.LoadoutHeads);
    }

    [Fact]
    public void The_active_ship_already_of_that_type_is_left_alone()
    {
        var s = TwoShips();
        s.LoadoutHeads = ["Helix II Mining Laser|Rieger Module||"]; // an edit not yet stored in the fleet

        Assert.False(Fleet.SelectForType(s, "argo mole"));

        Assert.Equal("mole", s.ActiveShipId);
        Assert.Equal(["Helix II Mining Laser|Rieger Module||"], s.LoadoutHeads);
    }

    [Fact]
    public void Leaving_a_ship_keeps_its_edits()
    {
        var s = TwoShips();
        s.LoadoutHeads = ["Helix II Mining Laser|Rieger Module||"];

        Fleet.SelectForType(s, "Gatac Hyūn");

        Assert.Equal(["Helix II Mining Laser|Rieger Module||"], s.Fleet!.Single(f => f.Id == "mole").Heads);
    }

    [Fact]
    public void A_type_with_no_saved_ship_is_added_with_stock_gear()
    {
        var s = TwoShips();

        Assert.True(Fleet.SelectForType(s, "MISC Prospector"));

        Assert.Equal(3, s.Fleet!.Count);
        var added = s.Fleet.Single(f => f.ShipType == "MISC Prospector");
        Assert.Equal(added.Id, s.ActiveShipId);
        Assert.Empty(added.Heads);
        Assert.Equal("MISC Prospector", s.LoadoutShip);
        Assert.Empty(s.LoadoutHeads!);
    }

    [Fact]
    public void An_empty_type_changes_nothing()
    {
        var s = TwoShips();

        Assert.False(Fleet.SelectForType(s, " "));

        Assert.Equal("mole", s.ActiveShipId);
    }
}
