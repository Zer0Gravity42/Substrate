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
        // 30 base + 32 x 4 (legendary) = 158, halved = 79; its quality is ignored
        Assert.Equal(79, CareerXp.RefineryXp([E("o1:0", "Quantainium", 32, quality: 905, typed: true)]));
    }

    [Fact]
    public void A_read_order_gets_its_quality_bonus()
    {
        Assert.Equal(168, CareerXp.RefineryXp([E("o1:0", "Stileron", 32, quality: 905)]));
        Assert.Equal(35, CareerXp.RefineryXp([E("o1:0", "Iron", null, quality: 700)]));
        Assert.Equal(30, CareerXp.RefineryXp([E("o1:0", "Iron", null, quality: 699)]));
    }

    [Fact]
    public void An_order_with_no_amount_earns_the_base_only()
    {
        Assert.Equal(30, CareerXp.RefineryXp([E("o1:0", "Gold", null)]));
    }

    [Fact]
    public void An_order_counts_at_most_96_SCU()
    {
        // 70 + 50 common SCU, capped at 96
        Assert.Equal(126, CareerXp.RefineryXp([E("o1:0", "Iron", 70), E("o1:1", "Copper", 50)]));
    }

    [Fact]
    public void The_cap_keeps_each_part_its_own_tier()
    {
        // 96 legendary + 96 common scaled by half: 48 x 4 + 48 x 1 = 240, + 30
        Assert.Equal(270, CareerXp.RefineryXp([E("o1:0", "Quantainium", 96), E("o1:1", "Iron", 96)]));
    }

    [Fact]
    public void A_multi_part_order_gets_one_base_and_one_quality_bonus()
    {
        // 30 base + 10 x 1 + 10 x 2 (Gold is rare) + 10 for its best part at 905
        Assert.Equal(70, CareerXp.RefineryXp([E("o1:0", "Iron", 10, quality: 720), E("o1:1", "Gold", 10, quality: 905)]));
    }

    [Fact]
    public void Separate_orders_add_up()
    {
        Assert.Equal(60, CareerXp.RefineryXp([E("o1:0", "Iron", null), E("o2:0", "Iron", null)]));
        Assert.Equal(0, CareerXp.RefineryXp([]));
    }

    [Fact]
    public void A_negative_amount_counts_as_none()
    {
        Assert.Equal(30, CareerXp.RefineryXp([E("o1:0", "Iron", -5)]));
    }

    [Fact]
    public void Survey_raw_counts_clusters_legendaries_and_rocks()
    {
        // 10 clusters x 6, 2 legendaries x 10 extra, 5.5 tier-weighted rocks x 3 (rounded down)
        var c = new CareerCounts { DistinctClusters = 10, LegendaryClusters = 2, RockXpTotal = 5.5 };
        Assert.Equal(10 * 6 + 2 * 10 + 16, CareerXp.SurveyRaw(c));
    }

    [Fact]
    public void Rocks_saved_before_the_boost_count_at_the_new_rate()
    {
        // A career.json from 1.3 holds tier-weighted rocks (1 XP each then); they now pay 3 each.
        var c = new CareerCounts { RockXpTotal = 520 };
        Assert.Equal(1560, CareerXp.SurveyRaw(c));
    }

    [Theory]
    [InlineData(0, 800)]
    [InlineData(100, 800)]
    [InlineData(1000, 800)]
    [InlineData(2000, 1200)]
    [InlineData(2003, 1201)]
    public void Survey_cap_is_60_percent_of_refinery_with_800_to_start(long refinery, long cap) =>
        Assert.Equal(cap, CareerXp.SurveyCap(refinery));

    [Fact]
    public void Totals_put_achievement_xp_in_its_bucket_and_cap_only_the_scanning()
    {
        var ledger = new[] { E("o1:0", "Iron", 90) }; // 120 refinery XP
        var counts = new CareerCounts { DistinctClusters = 200 }; // 1,200 scanning XP
        var earned = CareerRules.Achievements.Where(a => a.Name is "First Batch" or "Blip").ToList(); // +40 refinery, +40 survey

        var t = CareerXp.Totals(ledger, counts, earned);

        Assert.Equal(160, t.Refinery);
        Assert.Equal(840, t.Survey); // 1,200 scanning capped at the 800 start, then Blip's 40 in full
        Assert.Equal(1000, t.Total);
    }

    [Fact]
    public void A_scanner_with_no_orders_still_gets_every_achievement_in_full()
    {
        var counts = new CareerCounts { RockXpTotal = 520 };
        var earned = CareerRules.Achievements.Where(a => a.Code is "a10" or "a11" or "a14" or "a29").ToList(); // 85 x 4 = 340

        var t = CareerXp.Totals([], counts, earned);

        Assert.Equal(0, t.Refinery);
        Assert.Equal(800 + 340, t.Survey);
    }
}
