using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakPlannerTests
{
    private static readonly LaserHead ArborMh1 = new("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180);
    private static readonly LaserHead HelixI = new("Helix I", 1, 2, 3900, 780, -30, 15, 45);
    private static readonly MiningModule Rieger = new("Rieger-C3", "passive", 1.25, 0, null);
    private static readonly MiningModule Surge = new("Surge", "active", 1.5, -15.5, 7);

    private static HeadSetup Bare(LaserHead h) => new(h, []);

    [Fact]
    public void Solo_picks_the_head_that_breaks_alone()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal([1], plan.Seats);
        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
    }

    [Fact]
    public void Solo_prefers_a_hold_nearer_60_percent()
    {
        // Bare Helix I holds at about 60 %; with a passive module its hold drops to about 48 %, so the bare one is picked.
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), new HeadSetup(HelixI, [Rieger])], null, BreakMode.Solo, true)!;

        Assert.Equal([0], plan.Seats);
    }

    [Fact]
    public void Solo_with_every_head_too_weak_is_No_with_the_first_strongest()
    {
        var plan = BreakPlanner.Plan(30_000, 30, [Bare(ArborMh1), Bare(ArborMh1), Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.Equal(BreakVerdict.No, plan.Result.Verdict);
        Assert.Equal([0], plan.Seats);
    }

    [Fact]
    public void Crew_adds_heads_strongest_first_until_it_breaks()
    {
        // 20 000 kg at 30 %: Helix I alone (3 310 through) falls short of 4 000; with one Arbor MH1 (1 626 more) it breaks.
        var plan = BreakPlanner.Plan(20_000, 30, [Bare(ArborMh1), Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Crew, true)!;

        Assert.Equal([0, 2], plan.Seats);
        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
    }

    [Fact]
    public void Crew_with_no_prefix_breaking_uses_every_head_like_BreakCalc()
    {
        var heads = new[] { Bare(ArborMh1), Bare(ArborMh1), Bare(ArborMh1) };

        var plan = BreakPlanner.Plan(30_000, 30, heads, null, BreakMode.Crew, true)!;
        var all = BreakCalc.Evaluate(30_000, 30, heads)!;

        Assert.Equal([0, 1, 2], plan.Seats);
        Assert.Equal(all.Verdict, plan.Result.Verdict);
        Assert.Equal(all.Through, plan.Result.Through, 6);
    }

    [Fact]
    public void A_one_head_ship_gives_the_same_answer_in_both_modes()
    {
        var solo = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;
        var crew = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Crew, true)!;

        Assert.Equal([0], solo.Seats);
        Assert.Equal(solo.Result.Verdict, crew.Result.Verdict);
        Assert.Equal(solo.Result.Through, crew.Result.Through, 6);
    }

    [Fact]
    public void Turning_active_modules_off_drops_Surge()
    {
        var plan = BreakPlanner.Plan(20_000, 30, [new HeadSetup(HelixI, [Surge])], null, BreakMode.Solo, false)!;

        Assert.Equal(BreakCalc.Evaluate(20_000, 30, [Bare(HelixI)])!.Through, plan.Result.Through, 6);
        Assert.Null(plan.WithoutActive);
        Assert.False(plan.NeedsActive);
    }

    [Fact]
    public void Surge_is_needed_when_only_it_makes_the_break()
    {
        var plan = BreakPlanner.Plan(20_000, 30, [new HeadSetup(HelixI, [Surge])], null, BreakMode.Solo, true)!;

        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
        Assert.True(plan.NeedsActive);
    }

    // A passive module that only widens the optimal charge window: the same power, so the same hold.
    private static readonly MiningModule Wider = new("Wider", "passive", 1.0, 0, null, WindowPct: 40);

    // A passive module that widens the window a little but costs power, so the hold climbs to near 90 %.
    private static readonly MiningModule WiderButWeaker = new("WiderButWeaker", "passive", 0.65, 0, null, WindowPct: 10);

    [Fact]
    public void Solo_with_three_heads_that_all_break_the_same_picks_the_middle_seat()
    {
        // Seats are in ship order: Left, Right, Middle.
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), Bare(HelixI), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal(BreakVerdict.Yes, plan.Result.Verdict);
        Assert.Equal([2], plan.Seats);
    }

    [Fact]
    public void Solo_picks_another_head_when_its_mining_window_is_better()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), new HeadSetup(HelixI, [Wider]), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal([1], plan.Seats);
    }

    [Fact]
    public void Solo_keeps_the_middle_when_it_ties_with_the_best_head()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [new HeadSetup(HelixI, [Wider]), Bare(HelixI), new HeadSetup(HelixI, [Wider])], null, BreakMode.Solo, true)!;

        Assert.Equal([2], plan.Seats);
    }

    [Fact]
    public void Solo_takes_the_first_of_two_tied_side_heads_when_the_middle_is_worse()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [new HeadSetup(HelixI, [Wider]), new HeadSetup(HelixI, [Wider]), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal([0], plan.Seats);
    }

    [Fact]
    public void Solo_does_not_leave_the_middle_for_a_slightly_wider_window_with_a_much_higher_hold()
    {
        var plan = BreakPlanner.Plan(9_500, 30, [new HeadSetup(HelixI, [WiderButWeaker]), Bare(HelixI), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal(BreakVerdict.Yes, BreakCalc.Evaluate(9_500, 30, [new HeadSetup(HelixI, [WiderButWeaker])])!.Verdict);
        Assert.Equal([2], plan.Seats);
    }

    [Fact]
    public void Solo_with_two_heads_that_tie_still_picks_the_first()
    {
        // Two seats have no middle one.
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal([0], plan.Seats);
    }

    [Fact]
    public void Solo_on_a_one_head_ship_is_unchanged_by_its_window()
    {
        var plain = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;
        var wider = BreakPlanner.Plan(10_000, 30, [new HeadSetup(HelixI, [Wider])], null, BreakMode.Solo, true)!;

        Assert.Equal([0], plain.Seats);
        Assert.Equal([0], wider.Seats);
        Assert.Equal(plain.Result.Verdict, wider.Result.Verdict);
        Assert.Equal(plain.Result.Through, wider.Result.Through, 6);
    }

    [Fact]
    public void Crew_of_one_among_three_same_heads_is_the_middle_seat()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), Bare(HelixI), Bare(HelixI)], null, BreakMode.Crew, true)!;

        Assert.Equal([2], plan.Seats);
    }

    [Fact]
    public void Crew_of_one_among_three_same_heads_takes_the_wider_window_first()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI), new HeadSetup(HelixI, [Wider]), Bare(HelixI)], null, BreakMode.Crew, true)!;

        Assert.Equal([1], plan.Seats);
    }

    [Fact]
    public void A_shut_out_head_is_never_the_solo_pick()
    {
        // At 100 % resistance Arbor MH1 (+25 %) is shut out; Helix I still gets power through.
        var plan = BreakPlanner.Plan(1_000, 100, [Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal([1], plan.Seats);
    }
}
