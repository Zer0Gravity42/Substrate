using Mining.Core.Career;
using Mining.Core.Ores;

namespace Mining.Core.Tests;

public class CareerRulesTests
{
    [Fact]
    public void Fifteen_ranks_with_the_spec_names_and_thresholds()
    {
        Assert.Equal(
            ["Trainee", "Rookie", "Apprentice", "Journeyman", "Miner", "Prospector", "Senior Miner", "Lead Miner", "Expert", "Veteran",
             "Master", "Grandmaster", "Virtuoso", "Paragon", "Legend"],
            CareerRules.Ranks.Select(r => r.Title));
        Assert.Equal([0, 100, 250, 500, 900, 1500, 2400, 3700, 5600, 8400, 12500, 18500, 27000, 39000, 56000],
            CareerRules.Ranks.Select(r => r.XpFrom));
        Assert.Equal(Enumerable.Range(1, 15), CareerRules.Ranks.Select(r => r.Number));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(55999, 14)]
    [InlineData(56000, 15)]
    [InlineData(10_000_000, 15)]
    [InlineData(-5, 1)]
    public void Rank_of_is_the_highest_step_reached(long xp, int rank) => Assert.Equal(rank, CareerRules.RankOf(xp));

    [Fact]
    public void Thirty_achievements_with_codes_a01_to_a30_in_order()
    {
        Assert.Equal(30, CareerRules.Achievements.Count);
        Assert.Equal(Enumerable.Range(1, 30).Select(i => $"a{i:00}"), CareerRules.Achievements.Select(a => a.Code));
        Assert.Equal(30, CareerRules.Achievements.Select(a => a.Name).Distinct().Count());
    }

    [Fact]
    public void Achievement_xp_totals_match_the_spec()
    {
        // Four times the 1.3 amounts (owner, 2026-12-11).
        Assert.Equal(8600, CareerRules.Achievements.Where(a => a.Bucket == XpBucket.Refinery).Sum(a => a.Xp));
        Assert.Equal(6740, CareerRules.Achievements.Where(a => a.Bucket == XpBucket.Survey).Sum(a => a.Xp));
        Assert.Equal(4000, Find("Flawless").Xp);
        Assert.Equal(40, Find("Blip").Xp);
        Assert.Equal(1600, Find("Long Range").Xp);
    }

    [Fact]
    public void Xp_rates_are_the_boosted_ones()
    {
        Assert.Equal(30, CareerRules.BaseOrderXp);
        Assert.Equal(6, CareerRules.ClusterXp);
        Assert.Equal(10, CareerRules.LegendaryClusterBonus);
        Assert.Equal(3, CareerRules.RockXp);
        Assert.Equal(800, CareerRules.SurveyStarter);
        Assert.Equal(0.6, CareerRules.SurveyShare);
    }

    [Fact]
    public void Thresholds_follow_the_owner_changes()
    {
        Assert.Equal(5, Find("Close Look").Threshold);
        Assert.Equal(10, Find("Busy Night").Threshold);
        Assert.Equal(30, Find("Long Shift").Threshold);
        Assert.Equal(Metric.Orders800, Find("Clean Finish").Metric);
        Assert.Equal(25, Find("Clean Finish").Threshold);
        Assert.DoesNotContain(CareerRules.Achievements, a => a.Name == "Lucky Seven");
    }

    [Fact]
    public void Rock_Library_asks_for_a_thousand_rocks_and_Cluster_Miner_keeps_the_big_cluster_ask()
    {
        Assert.Equal(1000, Find("Rock Library").Threshold);
        Assert.Equal("Scan 1,000 rocks", Find("Rock Library").Ask);
        Assert.Equal(Metric.BiggestCluster, Find("Cluster Miner").Metric);
        Assert.Equal(6, Find("Cluster Miner").Threshold);
    }

    [Fact]
    public void Hidden_ones_are_Pebble_Mostly_Filler_and_Patient()
    {
        Assert.Equal(["Pebble", "Mostly Filler", "Patient"], CareerRules.Achievements.Where(a => a.Hidden).Select(a => a.Name));
    }

    [Fact]
    public void Stuff_of_Legend_is_the_only_optional_one()
    {
        Assert.Equal(["Stuff of Legend"], CareerRules.Achievements.Where(a => a.Optional).Select(a => a.Name));
    }

    [Theory]
    [InlineData(Rarity.Common, 1.0)]
    [InlineData(Rarity.Uncommon, 1.5)]
    [InlineData(Rarity.Rare, 2.0)]
    [InlineData(Rarity.Epic, 3.0)]
    [InlineData(Rarity.Legendary, 4.0)]
    public void Tier_multipliers(Rarity rarity, double multiplier) => Assert.Equal(multiplier, CareerRules.TierMultiplier(rarity));

    [Fact]
    public void Rarity_of_a_material_uses_the_ore_catalog_and_falls_back_to_common()
    {
        Assert.Equal(Rarity.Legendary, CareerRules.RarityOf("Quantainium"));
        Assert.Equal(Rarity.Rare, CareerRules.RarityOf("Gold"));
        Assert.Equal(Rarity.Common, CareerRules.RarityOf("Not an ore"));
        Assert.Equal(Rarity.Common, CareerRules.RarityOf(null));
    }

    private static Achievement Find(string name) => CareerRules.Achievements.Single(a => a.Name == name);
}
