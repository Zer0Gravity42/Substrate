using Mining.App.Overlay;
using Mining.Core.Loadout;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>The hold under the break pill says how far off it still holds, and when the laser is too strong up close, where to back off to.</summary>
public class DistancePillTests
{
    private static readonly HeadSetup HelixI = new(new LaserHead("Helix I", 1, 2, 3900, 780, -30, 15, 45), []);
    private static readonly PixelRect Anchor = new(100, 100, 10, 10);

    private static BreakPillItem Pill(double mass) =>
        OverlayPlanner.PillFor(Anchor, BreakPlanner.Plan(mass, 30, [HelixI], null, BreakMode.Solo, true)!, null, ["Head"]);

    [Fact]
    public void The_hold_says_how_far_off_the_break_still_holds_at_full_power()
    {
        // About 60.4 % at full power; the Helix I's power falls from 15 m to none at 45 m, so 100 % is needed at 26.9 m.
        Assert.Equal("STABLE AT 61 % · HOLDS TO 26 M (EST.)", Pill(10_000).Hold);
    }

    [Fact]
    public void A_rock_under_the_lasers_minimum_says_where_to_back_off_to()
    {
        // About 6 % at full power, under the Helix I's 20 % minimum: run at 45 % from about 41 m.
        Assert.Equal("BACK OFF TO 41 M · STABLE AT 45 % (EST.)", Pill(1_000).Hold);
    }

    [Fact]
    public void A_rock_too_small_to_back_off_from_says_the_minimum_is_too_strong()
    {
        Assert.Equal("TOO STRONG EVEN AT ITS 20 % MINIMUM (EST.)", Pill(500).Hold);
    }
}
