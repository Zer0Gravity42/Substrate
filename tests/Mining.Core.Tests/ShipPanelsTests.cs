using Mining.Core.Logging;

namespace Mining.Core.Tests;

/// <summary>A rock panel is looked for everywhere but in the seat of a ship the log names that cannot mine (the reference's panelsWanted).</summary>
public class ShipPanelsTests
{
    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, true)]
    [InlineData("", true, true)]
    [InlineData("ANVL_Asgard", true, false)]
    [InlineData("ANVL_Asgard", false, true)]
    [InlineData("RSI_Constellation_Mk5_Centaurus", true, false)]
    [InlineData("ARGO_MOLE", true, true)]
    [InlineData("MISC_Prospector", true, true)]
    [InlineData("DRAK_Golem", true, true)]
    [InlineData("GAMA_Hyun", true, true)]
    [InlineData("GRIN_ROC", true, true)]
    [InlineData("ARGO_ARRASTRA", true, true)]
    [InlineData("ORIG_Orion", true, true)]
    public void Panels_are_wanted_unless_the_player_sits_in_a_ship_that_cannot_mine(string? ship, bool inSeat, bool wanted)
    {
        Assert.Equal(wanted, ShipPanels.Wanted(ship, inSeat));
    }
}
