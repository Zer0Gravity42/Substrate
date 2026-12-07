using Mining.App.Overlay;
using Mining.Core.Loadout;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>The break pill carries the gadget advice: needed (instead of CANNOT BREAK) or advised (over the hold).</summary>
public class GadgetPillTests
{
    private static readonly HeadSetup Head = new(new LaserHead("Plain", 1, 0, 3000, 300, 0, 60, 180), []);
    private static readonly Gadget[] Gadgets = [new("OptiMax", -25, 0, -30, 0, 60), new("Sabir", -50, 15, 50, 0, 0)];
    private static readonly PixelRect Anchor = new(100, 100, 10, 10);

    private static BreakPillItem Pill(double mass)
    {
        var plan = BreakPlanner.Plan(mass, 50, [Head], null, BreakMode.Solo, true)!;
        var advice = GadgetAdvisor.Advise(mass, 50, 2, [Head], Gadgets, BreakMode.Solo, true);
        return OverlayPlanner.PillFor(Anchor, plan, advice, ["Head 1"]);
    }

    [Fact]
    public void A_rock_a_gadget_brings_into_reach_says_which_with_the_hold_it_gives()
    {
        var pill = Pill(9_500);
        Assert.Equal("NEEDS SABIR", pill.Text);
        Assert.Equal("Unsure", pill.Level);
        Assert.Equal("STABLE AT 78 % WITH IT (EST.)", pill.Hold);
    }

    [Fact]
    public void A_rock_held_near_full_power_keeps_its_verdict_and_names_the_advised_gadget()
    {
        var pill = Pill(8_000);
        Assert.DoesNotContain("NEEDS", pill.Text); // the verdict as the break model gives it
        Assert.StartsWith("SABIR ADVISED", pill.Hold);
    }

    [Fact]
    public void An_easy_rock_keeps_the_plain_pill()
    {
        var pill = Pill(2_000);
        Assert.DoesNotContain("NEEDS", pill.Text); // the verdict as the break model gives it
        Assert.DoesNotContain("OPTIMAX", pill.Hold ?? "");
    }
}
