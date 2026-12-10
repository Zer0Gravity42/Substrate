using Mining.Core.Career;
using Mining.Core.Refining;

namespace Mining.Core.Tests;

public class CareerXpTests
{
    private static LedgerEntry E(string id, string material, double? scuIn, int? quality = null, bool typed = false, int minutes = 60) =>
        new(id, "2026-12-09", "Levski", "Dinyx Solventation", material, quality, scuIn, null, null, null, minutes, typed);

    [Fact]
    public void A_typed_order_earns_half_and_no_quality_bonus()
    {
        // 10 base + 32 x 4 (legendary) = 138, halved = 69; its quality is ignored
        Assert.Equal(69, CareerXp.RefineryXp([E("o1:0", "Quantainium", 32, quality: 905, typed: true)]));
    }

    [Fact]
    public void A_read_order_gets_its_quality_bonus()
    {
        Assert.Equal(148, CareerXp.RefineryXp([E("o1:0", "Stileron", 32, quality: 905)]));
        Assert.Equal(15, CareerXp.RefineryXp([E("o1:0", "Iron", null, quality: 700)]));
        Assert.Equal(10, CareerXp.RefineryXp([E("o1:0", "Iron", null, quality: 699)]));
    }

    [Fact]
    public void An_order_with_no_amount_earns_the_base_only()
    {
        Assert.Equal(10, CareerXp.RefineryXp([E("o1:0", "Gold", null)]));
    }

    [Fact]
    public void An_order_counts_at_most_96_SCU()
    {
        // 70 + 50 common SCU, capped at 96
        Assert.Equal(106, CareerXp.RefineryXp([E("o1:0", "Iron", 70), E("o1:1", "Copper", 50)]));
    }

    [Fact]
    public void The_cap_keeps_each_part_its_own_tier()
    {
        // 96 legendary + 96 common scaled by half: 48 x 4 + 48 x 1 = 240, + 10
        Assert.Equal(250, CareerXp.RefineryXp([E("o1:0", "Quantainium", 96), E("o1:1", "Iron", 96)]));
    }

    [Fact]
    public void A_multi_part_order_gets_one_base_and_one_quality_bonus()
    {
        // 10 base + 10 x 1 + 10 x 2 (Gold is rare) + 10 for its best part at 905
        Assert.Equal(50, CareerXp.RefineryXp([E("o1:0", "Iron", 10, quality: 720), E("o1:1", "Gold", 10, quality: 905)]));
    }

    [Fact]
    public void Separate_orders_add_up()
    {
        Assert.Equal(20, CareerXp.RefineryXp([E("o1:0", "Iron", null), E("o2:0", "Iron", null)]));
        Assert.Equal(0, CareerXp.RefineryXp([]));
    }

    [Fact]
    public void A_negative_amount_counts_as_none()
    {
        Assert.Equal(10, CareerXp.RefineryXp([E("o1:0", "Iron", -5)]));
    }

    [Fact]
    public void Survey_raw_counts_clusters_legendaries_and_rocks()
    {
        var c = new CareerCounts { DistinctClusters = 10, LegendaryClusters = 2, RockXpTotal = 5.5 };
        Assert.Equal(10 * 2 + 2 * 3 + 5, CareerXp.SurveyRaw(c));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(100, 30)]
    [InlineData(1000, 250)]
    [InlineData(1003, 250)]
    public void Survey_cap_is_a_quarter_of_refinery_with_30_to_start(long refinery, long cap) =>
        Assert.Equal(cap, CareerXp.SurveyCap(refinery));

    [Fact]
    public void Totals_put_achievement_xp_in_its_bucket_and_cap_the_survey_side()
    {
        var ledger = new[] { E("o1:0", "Iron", 90) }; // 100 refinery XP
        var counts = new CareerCounts { DistinctClusters = 20 }; // 40 survey XP
        var earned = CareerRules.Achievements.Where(a => a.Name is "First Batch" or "Echo").ToList(); // +10 refinery, +10 survey

        var t = CareerXp.Totals(ledger, counts, earned);

        Assert.Equal(110, t.Refinery);
        Assert.Equal(30, t.Survey); // 50 raw, capped at the 30 start
        Assert.Equal(140, t.Total);
    }
}
