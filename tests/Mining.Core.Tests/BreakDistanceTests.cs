using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>How a head's power falls off past its optimal range, and what that means for how far off a break still holds.</summary>
public class BreakDistanceTests
{
    private static readonly LaserHead ArborMh1 = new("Arbor MH1", 1, 1, 2340, 117, 25, 60, 180);
    private static readonly LaserHead HelixI = new("Helix I", 1, 2, 3900, 780, -30, 15, 45);

    private static HeadSetup Bare(LaserHead h) => new(h, []);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(15, 1)]
    [InlineData(30, 0.5)]
    [InlineData(39, 0.2)]
    [InlineData(45, 0)]
    [InlineData(80, 0)]
    public void Power_is_full_to_optimal_range_and_falls_in_a_line_to_none_at_max_range(double metres, double share)
    {
        Assert.Equal(share, RangeFalloff.Share(HelixI, metres), 6);
    }

    [Theory]
    [InlineData(1, 15)]
    [InlineData(1.5, 15)]
    [InlineData(0.5, 30)]
    [InlineData(0, 45)]
    public void The_distance_for_a_share_undoes_the_falloff(double share, double metres)
    {
        Assert.Equal(metres, RangeFalloff.MetresFor(HelixI, share), 6);
    }

    [Fact]
    public void A_head_with_no_span_between_its_ranges_is_full_to_optimal_and_none_past_it()
    {
        var odd = new LaserHead("Odd", 1, 0, 1000, 100, 0, 40, 40);
        Assert.Equal(1, RangeFalloff.Share(odd, 40));
        Assert.Equal(0, RangeFalloff.Share(odd, 40.5));
    }

    [Fact]
    public void One_head_holds_out_to_where_its_falloff_meets_the_hold()
    {
        // Bare Helix I on 10 000 kg at 30 %: hold about 60 % at full power, so 100 % is reached where the share is 0.6.
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Equal(45 - 30 * plan.Result.HoldPercent!.Value / 100, plan.HoldsTo!.Value, 1);
    }

    [Fact]
    public void A_crew_holds_out_to_where_the_heads_together_still_meet_the_drain()
    {
        // 20 000 kg at 30 %: Helix I and one Arbor MH1 break it. The Arbor is at full power out to 60 m, so the Helix falls off
        // until it gives only what the Arbor leaves short.
        var plan = BreakPlanner.Plan(20_000, 30, [Bare(ArborMh1), Bare(ArborMh1), Bare(HelixI)], null, BreakMode.Crew, true)!;
        var arbor = plan.Result.Heads[0].PowerThrough;
        var helix = plan.Result.Heads[1].PowerThrough;

        var expected = 45 - 30 * (plan.Result.Drain - arbor) / helix;
        Assert.Equal(expected, plan.HoldsTo!.Value, 1);
    }

    [Fact]
    public void A_rock_that_cannot_be_held_has_no_reach()
    {
        var plan = BreakPlanner.Plan(30_000, 30, [Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.Null(plan.HoldsTo);
    }

    [Fact]
    public void A_rock_needing_less_than_the_lasers_minimum_says_how_far_to_back_off()
    {
        // 1 000 kg at 30 % on a bare Helix I: about 6 % holds it at full power, under the head's 20 % minimum. Backing off to
        // run it at 45 % (minimum plus 25) takes the share 0.134, about 41 m out.
        var plan = BreakPlanner.Plan(1_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;
        var hold = plan.Result.HoldPercent!.Value;

        var back = plan.BackOff!;
        Assert.Equal(20, back.FloorPct, 6);
        Assert.Equal(45, back.ThrottlePct, 6);
        Assert.Equal(45 - 30 * (hold / 45), back.Metres!.Value, 6);
    }

    [Fact]
    public void A_rock_so_small_only_the_last_metres_of_reach_would_do_gets_no_distance()
    {
        var plan = BreakPlanner.Plan(500, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.NotNull(plan.BackOff);
        Assert.Null(plan.BackOff!.Metres);
    }

    [Fact]
    public void A_hold_above_the_lasers_minimum_needs_no_backing_off()
    {
        var plan = BreakPlanner.Plan(10_000, 30, [Bare(HelixI)], null, BreakMode.Solo, true)!;

        Assert.Null(plan.BackOff);
    }

    [Fact]
    public void The_back_off_throttle_stays_between_35_and_60_percent()
    {
        // Arbor MH1's minimum is 5 %: minimum plus 25 is 30, raised to 35.
        var plan = BreakPlanner.Plan(100, 0, [Bare(ArborMh1)], null, BreakMode.Solo, true)!;

        Assert.Equal(35, plan.BackOff!.ThrottlePct, 6);
    }
}
