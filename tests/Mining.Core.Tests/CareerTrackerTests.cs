using Mining.Core.Career;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.Core.Tests;

public sealed class CareerTrackerTests : IDisposable
{
    private static readonly DateTime T = new(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "career-tracker-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static LedgerEntry E(string order, string material, double? scuIn, int? quality = null, bool typed = false, int minutes = 60) =>
        new(order + ":0", "2026-12-09", "Levski", "Dinyx Solventation", material, quality, scuIn, null, null, null, minutes, typed);

    private static List<LedgerEntry> Orders(int n, Func<int, LedgerEntry> make) => Enumerable.Range(0, n).Select(make).ToList();

    [Fact]
    public void The_second_sighting_of_a_cluster_counts_once()
    {
        var t = new CareerTracker(new CareerStore(null));
        t.ObserveCluster("Gold", "Stanton", 7170, "Yela", 2, T);
        t.ObserveCluster("Gold", "Stanton", 7170, "Yela", 2, T.AddMinutes(5));
        Assert.Equal(1, t.Store.Counts.DistinctClusters);
    }

    [Fact]
    public void A_new_cluster_fills_kinds_systems_day_legendary_and_size()
    {
        var t = new CareerTracker(new CareerStore(null));
        t.ObserveCluster("Quantainium", "Pyro", 6340, "Bloom", 2, T);
        t.ObserveCluster("Iron", "Stanton", 25620, "Yela", 6, T.AddMinutes(1));

        var c = t.Store.Counts;
        Assert.Equal(2, c.DistinctClusters);
        Assert.Equal(["Iron", "Quantainium"], c.OreKinds.Order());
        Assert.Equal(["Pyro", "Stanton"], c.Systems.Order());
        Assert.Equal(2, c.ClustersByDay["2026-12-09"]);
        Assert.Equal(1, c.LegendaryClusters);
        Assert.Equal(6, c.BiggestCluster);
    }

    [Fact]
    public void A_rock_counts_once_with_its_facts_and_tier_xp()
    {
        var t = new CareerTracker(new CareerStore(null));
        t.ObserveRock("rock-a", oreCount: 4, massKg: 120_000, inertPct: 85, rarest: Rarity.Legendary, T);
        t.ObserveRock("rock-a", oreCount: 4, massKg: 120_000, inertPct: 85, rarest: Rarity.Legendary, T.AddMinutes(1));
        t.ObserveRock("rock-b", oreCount: 1, massKg: 9_000, inertPct: 30, rarest: Rarity.Common, T.AddMinutes(2));

        var c = t.Store.Counts;
        Assert.Equal(2, c.Rocks);
        Assert.Equal(1, c.RocksWith4Ores);
        Assert.Equal(1, c.RocksOver100t);
        Assert.Equal(1, c.RocksOver80Inert);
        Assert.Equal(5, c.RockXpTotal);
    }

    [Fact]
    public void Snapshot_rank_comes_from_the_ledger_and_its_achievements()
    {
        var t = new CareerTracker(new CareerStore(null));
        var s = t.Snapshot([E("o1", "Stileron", 32, quality: 905)], T);

        // 168 for the order, + First Batch 40 + High Grade 240
        Assert.Equal(448, s.RefineryXp);
        Assert.Equal(3, s.Rank);
        Assert.Equal("Apprentice", s.RankTitle);
        Assert.Contains("a18", s.Earned);
        Assert.Contains("a24", s.Earned);
    }

    [Fact]
    public void An_achievement_unlocks_once_and_is_kept_on_disk()
    {
        var path = Path.Combine(_dir, "career.json");
        var ledger = Orders(12, i => E("o" + i, "Iron", 10));

        var t = new CareerTracker(new CareerStore(path));
        Assert.Contains("a19", t.Snapshot(ledger, T).NewlyEarned);
        Assert.DoesNotContain("a19", t.Snapshot(ledger, T).NewlyEarned);

        var again = new CareerStore(path);
        again.Load();
        Assert.Equal("2026-12-09", again.Unlocked["a19"]);
    }

    [Fact]
    public void An_earned_achievement_stays_earned()
    {
        var store = new CareerStore(null);
        store.Unlocked["a19"] = "2026-12-01";
        var s = new CareerTracker(store).Snapshot([], T);
        Assert.Contains("a19", s.Earned);
        Assert.Empty(s.NewlyEarned);
    }

    [Fact]
    public void Typed_orders_never_count_for_quality_or_patience()
    {
        var ledger = Orders(25, i => E("o" + i, "Gold", 10, quality: 1000, typed: true, minutes: 2000));
        var s = new CareerTracker(new CareerStore(null)).Snapshot(ledger, T);
        Assert.DoesNotContain("a26", s.Earned);
        Assert.DoesNotContain("a27", s.Earned);
        Assert.DoesNotContain("a30", s.Earned);
        Assert.Contains("a19", s.Earned); // they still count as orders
    }

    [Fact]
    public void Ledger_metrics_count_sizes_quality_pebbles_and_long_orders()
    {
        var ledger = new List<LedgerEntry>
        {
            E("o1", "Iron", 32), E("o2", "Iron", 95), E("o3", "Iron", 0.5), E("o4", "Iron", null),
            E("o5", "Gold", 10, quality: 820), E("o6", "Gold", 10, quality: 1000, minutes: 1440),
        };
        var s = new CareerTracker(new CareerStore(null)).Snapshot(ledger, T);

        Assert.Equal(6, s.Progress[Metric.RefineryOrders]);
        Assert.Equal(2, s.Progress[Metric.FullHolds]);
        Assert.Equal(1, s.Progress[Metric.BigHauls]);
        Assert.Equal(1, s.Progress[Metric.Pebbles]);
        Assert.Equal(1, s.Progress[Metric.Orders900]);
        Assert.Equal(2, s.Progress[Metric.Orders800]);
        Assert.Equal(1, s.Progress[Metric.PerfectOrders]);
        Assert.Equal(1, s.Progress[Metric.PatientOrders]);
    }

    [Fact]
    public void Snapshot_reports_the_next_rank()
    {
        var s = new CareerTracker(new CareerStore(null)).Snapshot([], T);
        Assert.Equal(1, s.Rank);
        Assert.Equal("Rookie", s.NextTitle);
        Assert.Equal(100, s.NextXpFrom);
        Assert.Equal(0, s.Xp);
    }
}

public sealed class CareerTrackerFixTests : IDisposable
{
    private static readonly DateTime T = new(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "career-fix-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static LedgerEntry E(string order) =>
        new(order + ":0", "2026-12-09", "Levski", "Dinyx Solventation", "Iron", null, 10, null, null, null, 60, false);

    // A folder where career.json should be: every save fails with an IO error.
    private string Blocked()
    {
        var path = Path.Combine(_dir, "career.json");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void A_save_that_fails_never_throws_and_is_reported()
    {
        var store = new CareerStore(Blocked());
        store.Load();
        var t = new CareerTracker(store);

        var s = t.Snapshot([E("o1")], T);
        t.ObserveCluster("Gold", "Stanton", 7170, "Yela", 2, T);

        Assert.Contains("a18", s.NewlyEarned);
        Assert.NotNull(t.SaveProblem);
        Assert.Equal(1, store.Counts.DistinctClusters);
    }

    [Fact]
    public void A_failed_save_is_tried_again_on_the_next_snapshot()
    {
        var path = Blocked();
        var store = new CareerStore(path);
        store.Load();
        var t = new CareerTracker(store);
        t.Snapshot([E("o1")], T);

        Directory.Delete(path);
        t.Snapshot([E("o1")], T);

        Assert.Null(t.SaveProblem);
        var again = new CareerStore(path);
        again.Load();
        Assert.True(again.Unlocked.ContainsKey("a18"));
    }

    [Fact]
    public void Rocks_scanned_before_the_career_are_counted_once()
    {
        var t = new CareerTracker(new CareerStore(null));
        t.BackfillRocks(26);
        t.BackfillRocks(26);

        Assert.Equal(26, t.Store.Counts.Rocks);
        Assert.Equal(26, t.Store.Counts.RockXpTotal);
        Assert.True(t.Store.Counts.RocksBackfilled);
    }
}
