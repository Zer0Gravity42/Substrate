using Mining.Core.Ores;

namespace Mining.Core.Career;

/// <summary>One rank of the career ladder: its number (1 to 15), its title and the XP it starts at.</summary>
public sealed record RankStep(int Number, string Title, long XpFrom);

/// <summary>Which share of the XP an amount counts in: refinery, or survey (scans and clusters, capped against refinery).</summary>
public enum XpBucket { Refinery, Survey }

/// <summary>What an achievement counts. The tracker works each one out from the career counts and the refinery ledger.</summary>
public enum Metric
{
    DistinctClusters, OreKinds, LegendaryClusters, BiggestCluster, Systems, MaxClustersInADay,
    Rocks, RocksWith4Ores, RocksOver100t, RocksOver80Inert,
    RefineryOrders, FullHolds, BigHauls, Orders900, Orders800, PerfectOrders, Pebbles, PatientOrders,
}

/// <summary>
/// One achievement. Code (a01 to a30) is what a shared summary carries, never the name. It is earned when its metric reaches
/// the threshold, and pays its XP once, into its bucket. A hidden one shows no name until earned; an optional one depends on
/// what the game spawns.
/// </summary>
public sealed record Achievement(string Code, string Name, string Group, string Ask, Metric Metric, long Threshold, int Xp,
    XpBucket Bucket, bool Hidden = false, bool Optional = false);

/// <summary>
/// The career's fixed rules: the rank ladder, the achievements and the XP constants. Pure data; the numbers are the owner's
/// (career design, 2026-12-09; XP raised 2026-12-11 so players rank up sooner).
/// </summary>
public static class CareerRules
{
    /// <summary>XP for every finished refinery order, whatever its size.</summary>
    public const int BaseOrderXp = 30;

    /// <summary>An order's SCU counts up to this (a MOLE load).</summary>
    public const double SizeCapScu = 96;

    /// <summary>A typed order earns this share of the XP a read one would.</summary>
    public const double TypedShare = 0.5;

    /// <summary>Quality bonuses for read orders: 10 at 900 and up, 5 at 700 and up.</summary>
    public const int Quality900Bonus = 10, Quality700Bonus = 5;

    /// <summary>Scanning XP (clusters and rocks) may reach this share of refinery XP, and at least <see cref="SurveyStarter"/>. Achievements are never capped.</summary>
    public const double SurveyShare = 0.6;

    public const int SurveyStarter = 800;

    /// <summary>Survey XP for a new cluster, and the extra for a legendary one.</summary>
    public const int ClusterXp = 6, LegendaryClusterBonus = 10;

    /// <summary>Survey XP for a new rock, times the tier of its rarest ore. Applied when XP is worked out, so saved rocks follow a change.</summary>
    public const int RockXp = 3;

    public static IReadOnlyList<RankStep> Ranks { get; } =
    [
        new(1, "Trainee", 0), new(2, "Rookie", 100), new(3, "Apprentice", 250), new(4, "Journeyman", 500), new(5, "Miner", 900),
        new(6, "Prospector", 1500), new(7, "Senior Miner", 2400), new(8, "Lead Miner", 3700), new(9, "Expert", 5600),
        new(10, "Veteran", 8400), new(11, "Master", 12500), new(12, "Grandmaster", 18500), new(13, "Virtuoso", 27000),
        new(14, "Paragon", 39000), new(15, "Legend", 56000),
    ];

    private const string Prospecting = "Prospecting", UpClose = "Up close", Nights = "Nights", Refinery = "Refinery",
        Quality = "Quality", Hidden = "Hidden";

    public static IReadOnlyList<Achievement> Achievements { get; } =
    [
        new("a01", "Blip", Prospecting, "Find 12 clusters", Metric.DistinctClusters, 12, 40, XpBucket.Survey),
        new("a02", "Bearing", Prospecting, "Find 40 clusters", Metric.DistinctClusters, 40, 100, XpBucket.Survey),
        new("a03", "Survey Line", Prospecting, "Find 150 clusters", Metric.DistinctClusters, 150, 240, XpBucket.Survey),
        new("a04", "Deep Survey", Prospecting, "Find 500 clusters", Metric.DistinctClusters, 500, 600, XpBucket.Survey),
        new("a05", "Long Range", Prospecting, "Find 1,500 clusters", Metric.DistinctClusters, 1500, 1600, XpBucket.Survey),
        new("a06", "Full Spectrum", Prospecting, "Find clusters of 12 different ores", Metric.OreKinds, 12, 240, XpBucket.Survey),
        new("a07", "Stuff of Legend", Prospecting, "Find 5 legendary clusters", Metric.LegendaryClusters, 5, 600, XpBucket.Survey, Optional: true),
        new("a08", "Cluster Miner", Prospecting, "Find a cluster of 6 or more rocks", Metric.BiggestCluster, 6, 100, XpBucket.Survey),
        new("a09", "Mapmaker", Prospecting, "Find clusters in 3 systems", Metric.Systems, 3, 240, XpBucket.Survey),
        new("a10", "Close Look", UpClose, "Scan 5 rocks", Metric.Rocks, 5, 40, XpBucket.Survey),
        new("a11", "Hand Lens", UpClose, "Scan 25 rocks", Metric.Rocks, 25, 100, XpBucket.Survey),
        new("a12", "Core Sample", UpClose, "Scan 300 rocks", Metric.Rocks, 300, 600, XpBucket.Survey),
        new("a13", "Rock Library", UpClose, "Scan 1,000 rocks", Metric.Rocks, 1000, 1600, XpBucket.Survey),
        new("a14", "Assay", UpClose, "Scan a rock with 4 or more ores", Metric.RocksWith4Ores, 1, 100, XpBucket.Survey),
        new("a15", "Heavyweight", UpClose, "Scan a rock over 100 t", Metric.RocksOver100t, 1, 100, XpBucket.Survey),
        new("a16", "Busy Night", Nights, "Find 10 clusters in one day", Metric.MaxClustersInADay, 10, 100, XpBucket.Survey),
        new("a17", "Long Shift", Nights, "Find 30 clusters in one day", Metric.MaxClustersInADay, 30, 240, XpBucket.Survey),
        new("a18", "First Batch", Refinery, "Finish 1 refinery order in total", Metric.RefineryOrders, 1, 40, XpBucket.Refinery),
        new("a19", "Regular", Refinery, "Finish 12 refinery orders in total", Metric.RefineryOrders, 12, 100, XpBucket.Refinery),
        new("a20", "Standing Order", Refinery, "Finish 60 refinery orders in total", Metric.RefineryOrders, 60, 600, XpBucket.Refinery),
        new("a21", "Throughput", Refinery, "Finish 250 refinery orders in total", Metric.RefineryOrders, 250, 1600, XpBucket.Refinery),
        new("a22", "Full Hold", Refinery, "Finish 10 orders of 32 SCU or more", Metric.FullHolds, 10, 240, XpBucket.Refinery),
        new("a23", "Big Haul", Refinery, "Finish an order of 90 SCU or more", Metric.BigHauls, 1, 240, XpBucket.Refinery),
        new("a24", "High Grade", Quality, "Refine an order at quality 900 or more", Metric.Orders900, 1, 240, XpBucket.Refinery),
        new("a25", "Top Shelf", Quality, "Refine 10 orders at quality 900 or more", Metric.Orders900, 10, 600, XpBucket.Refinery),
        new("a26", "Clean Finish", Quality, "Refine 25 orders at quality 800 or more", Metric.Orders800, 25, 600, XpBucket.Refinery),
        new("a27", "Flawless", Quality, "Refine an order at quality 1000", Metric.PerfectOrders, 1, 4000, XpBucket.Refinery),
        new("a28", "Pebble", Hidden, "Finish an order under 1 SCU", Metric.Pebbles, 1, 100, XpBucket.Refinery, Hidden: true),
        new("a29", "Mostly Filler", Hidden, "Scan a rock that is over 80% inert", Metric.RocksOver80Inert, 1, 100, XpBucket.Survey, Hidden: true),
        new("a30", "Patient", Hidden, "Finish an order read off the terminal that took 24 hours or more", Metric.PatientOrders, 1, 240, XpBucket.Refinery, Hidden: true),
    ];

    /// <summary>The rank number (1 to 15) for an XP total: the highest step reached.</summary>
    public static int RankOf(long xp)
    {
        var rank = 1;
        foreach (var step in Ranks)
            if (xp >= step.XpFrom) rank = step.Number;
        return rank;
    }

    /// <summary>How much more a rarer ore is worth: common 1, uncommon 1.5, rare 2, epic 3, legendary 4.</summary>
    public static double TierMultiplier(Rarity rarity) => rarity switch
    {
        Rarity.Uncommon => 1.5,
        Rarity.Rare => 2,
        Rarity.Epic => 3,
        Rarity.Legendary => 4,
        _ => 1,
    };

    /// <summary>The tier of a material by the ore catalog; anything the catalog does not know counts as common.</summary>
    public static Rarity RarityOf(string? material) =>
        material is not null && OreCatalog.Default.Find(material) is { } ore ? ore.Rarity : Rarity.Common;
}
