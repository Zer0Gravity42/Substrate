using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakOptionsTests
{
    private static readonly LaserHead ArborMh1 = new("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180);
    private static readonly LaserHead HelixI = new("Helix I", 1, 2, 3900, 780, -30, 15, 45);
    private static readonly Gadget Sabir = new("Sabir", -40);

    private static HeadSetup Bare(LaserHead h) => new(h, []);

    [Fact]
    public void Auto_headline_is_solo_when_one_head_breaks_the_rock_alone()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Auto, true)!;

        Assert.Equal(BreakOptionKind.Solo, plan.Headline!.Kind);
        Assert.Equal(BreakMode.Solo, plan.Mode);
        Assert.Equal([1], plan.Seats);
    }

    [Fact]
    public void Auto_also_lists_the_crew_when_solo_already_breaks()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Auto, true)!;

        var alternative = Assert.Single(plan.Options!.Skip(1));
        Assert.Contains(alternative.Kind, new[] { BreakOptionKind.Multiple, BreakOptionKind.All });
        Assert.Equal(2, alternative.Seats.Count);
    }

    [Fact]
    public void Auto_headline_is_the_crew_when_no_head_breaks_alone()
    {
        var plan = BreakPlanner.Plan(20_000, 30, [Bare(ArborMh1), Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Auto, true)!;

        Assert.Equal(BreakOptionKind.Multiple, plan.Headline!.Kind);
        Assert.Equal(BreakMode.Crew, plan.Mode);
        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
    }

    [Fact]
    public void Auto_offers_a_single_head_with_a_gadget_before_the_crew()
    {
        // Helix I alone is too weak for this rock; with Sabir (which lowers resistance) it breaks.
        var plan = BreakPlanner.Plan(12_000, 60, [Bare(HelixI)], null, BreakMode.Auto, true, [Sabir])!;

        var headline = plan.Headline!;
        Assert.Equal(BreakOptionKind.SoloWithGadget, headline.Kind);
        Assert.Same(Sabir, headline.Gadget);
        Assert.Equal([0], headline.Seats);
        Assert.NotEqual(BreakVerdict.Yes, plan.Result.Verdict); // the plain verdict does not count the gadget
    }

    [Fact]
    public void A_gadget_is_never_offered_when_a_head_already_breaks_alone()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Auto, true, [Sabir])!;

        Assert.DoesNotContain(plan.Options!, o => o.Kind == BreakOptionKind.SoloWithGadget);
    }

    [Fact]
    public void Auto_with_no_way_to_break_has_no_options_and_a_No_verdict()
    {
        var plan = BreakPlanner.Plan(30_000, 90, [Bare(HelixI)], null, BreakMode.Auto, true, [])!;

        Assert.Empty(plan.Options!);
        Assert.Null(plan.Headline);
        Assert.Equal(BreakVerdict.No, plan.Result.Verdict);
    }

    [Fact]
    public void The_gadget_headline_is_named_in_the_headline_and_pill()
    {
        var plan = BreakPlanner.Plan(12_000, 60, [Bare(HelixI)], null, BreakMode.Auto, true, [Sabir])!;
        var labels = new[] { "Front" };

        Assert.Equal("POSSIBLE TO BREAK SOLO WITH SABIR", BreakWording.Headline(plan, labels));
        Assert.Equal("SOLO WITH SABIR", BreakWording.Pill(plan, labels));
        Assert.True(BreakWording.NeedsGadget(plan));
    }

    [Fact]
    public void Describe_names_each_way_in_plain_words()
    {
        var labels = new[] { "Front", "Port", "Rear" };
        var r = BreakCalcResult();

        Assert.Equal("Breaks solo with the Front head", BreakWording.Describe(new BreakOption(BreakOptionKind.Solo, [0], null, r), labels));
        Assert.Equal("Breaks solo with the Port head and Sabir", BreakWording.Describe(new BreakOption(BreakOptionKind.SoloWithGadget, [1], Sabir, r), labels));
        Assert.Equal("Needs 2 lasers: Front + Port", BreakWording.Describe(new BreakOption(BreakOptionKind.Multiple, [0, 1], null, r), labels));
        Assert.Equal("Needs all 3 lasers: Front + Port + Rear", BreakWording.Describe(new BreakOption(BreakOptionKind.All, [0, 1, 2], null, r), labels));
    }

    private static BreakResult BreakCalcResult() => BreakCalc.Evaluate(10_000, 30, [Bare(HelixI)], null)!;
}
