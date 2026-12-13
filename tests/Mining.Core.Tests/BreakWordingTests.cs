using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakWordingTests
{
    private static readonly LaserHead ArborMh1 = new("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180);
    private static readonly LaserHead HelixI = new("Helix I", 1, 2, 3900, 780, -30, 15, 45);
    private static readonly string[] Three = ["Left", "Right", "Middle"];

    private static HeadSetup Bare(LaserHead h) => new(h, []);

    [Fact]
    public void Solo_with_several_seats_names_the_head_that_breaks_alone()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(ArborMh1), Bare(HelixI), Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.Equal("CAN BREAK · RIGHT", BreakWording.Pill(plan, Three));
        Assert.Equal("CAN BREAK SOLO · RIGHT HEAD", BreakWording.Headline(plan, Three));
    }

    [Fact]
    public void A_one_seat_ship_says_plain_can_break()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal("CAN BREAK", BreakWording.Pill(plan, ["Head"]));
        Assert.Equal("LASERS CAN BREAK DEPOSIT", BreakWording.Headline(plan, ["Head"]));
    }

    [Fact]
    public void Crew_that_needs_only_some_heads_says_how_many_and_which()
    {
        // 20 000 kg at 30 %: Helix I alone is short, so the crew is Helix I (Middle) and one Arbor MH1 (Left).
        var plan = BreakPlanner.Plan(20_000, 30, [Bare(ArborMh1), Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Crew, true)!;

        Assert.Equal("NEEDS 2 LASERS · LEFT + MIDDLE", BreakWording.Pill(plan, Three));
        Assert.Equal("2 LASERS REQUIRED · LEFT + MIDDLE", BreakWording.Headline(plan, Three));
    }

    [Fact]
    public void Crew_that_needs_every_head_just_says_can_break()
    {
        // 10 000 kg at 30 %: one Arbor MH1 falls short of 2 000, two of them get there.
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(ArborMh1), Bare(ArborMh1)], null, BreakMode.Crew, true)!;

        Assert.Equal("NEEDS ALL 2 LASERS", BreakWording.Pill(plan, ["Left", "Right"]));
        Assert.Equal("LASERS CAN BREAK DEPOSIT", BreakWording.Headline(plan, ["Left", "Right"]));
        Assert.True(BreakWording.NeedsMultiple(plan));
    }

    [Fact]
    public void A_single_head_break_is_not_a_multiple_laser_break()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.False(BreakWording.NeedsMultiple(plan));
        Assert.Equal("CAN BREAK · LEFT", BreakWording.Pill(plan, Three));
    }

    [Fact]
    public void A_rock_nothing_breaks_says_cannot()
    {
        var plan = BreakPlanner.Plan(30_000, 30, [Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.Equal("CANNOT BREAK", BreakWording.Pill(plan, ["Head"]));
        Assert.Equal("LASERS CANNOT BREAK DEPOSIT", BreakWording.Headline(plan, ["Head"]));
    }

    [Fact]
    public void No_plan_yet_has_no_verdict_headline()
    {
        Assert.Equal("NO VERDICT YET", BreakWording.Headline(null, ["Head"]));
    }
}
