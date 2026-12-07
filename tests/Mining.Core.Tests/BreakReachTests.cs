using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakReachTests
{
    private static HeadSetup Head(double power, double resistancePct) =>
        new(new LaserHead("Test head", 2, 2, power, power / 20, resistancePct, 60, 180), []);

    private static readonly HeadSetup Mh2 = Head(2900, 25);
    private static readonly HeadSetup Helix = Head(3900, -30);

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    public void The_reach_is_the_heaviest_rock_the_planner_still_calls_a_break(double resistance)
    {
        foreach (var mode in new[] { BreakMode.Solo, BreakMode.Crew })
        {
            IReadOnlyList<HeadSetup> heads = [Mh2, Mh2, Helix];
            var max = BreakReach.MaxMass(heads, resistance, mode);
            Assert.True(max > 0, $"{mode} at {resistance} %");
            Assert.Equal(BreakVerdict.Yes, BreakPlanner.Plan(max * 0.995, resistance, heads, null, mode, true)!.Result.Verdict);
            Assert.NotEqual(BreakVerdict.Yes, BreakPlanner.Plan(max * 1.01, resistance, heads, null, mode, true)!.Result.Verdict);
        }
    }

    [Fact]
    public void One_head_on_a_clear_rock_breaks_five_times_its_power_in_kilograms()
    {
        Assert.Equal(14500, BreakReach.MaxMass([Mh2], 0, BreakMode.Solo), 0);
    }

    [Fact]
    public void A_resistance_that_stops_every_head_reaches_nothing()
    {
        Assert.Equal(0, BreakReach.MaxMass([Mh2], 90, BreakMode.Crew));
        Assert.Equal(0, BreakReach.MaxMass([], 10, BreakMode.Crew));
    }
}
