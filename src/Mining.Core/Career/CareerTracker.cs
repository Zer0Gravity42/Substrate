using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Refining;
using Mining.Core.Stats;

namespace Mining.Core.Career;

/// <summary>
/// Where the player stands: rank and XP, the next rank, the earned achievement codes (a01 to a30), the ones earned by this
/// snapshot, and the current value of every metric (for progress bars).
/// </summary>
public sealed record CareerSnapshot(int Rank, string RankTitle, long RankXpFrom, string? NextTitle, long? NextXpFrom,
    long RefineryXp, long SurveyXp, IReadOnlyList<string> Earned, IReadOnlyList<string> NewlyEarned,
    IReadOnlyDictionary<Metric, long> Progress)
{
    public long Xp => RefineryXp + SurveyXp;
}

/// <summary>
/// Feeds the career from what the app reads: clusters (pings), rocks (scan panels) and the refinery ledger. Counts are saved
/// to the store as soon as they change; an achievement, once earned, is kept with its day and never taken back. Thread-safe.
/// </summary>
public sealed class CareerTracker(CareerStore store)
{
    private readonly object _gate = new();
    private readonly ClusterMemory _clusters = new();
    private readonly RockMemory _rocks = new();

    public CareerStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    // Counts changed and could not be saved yet; the next change or snapshot tries again.
    private bool _unsaved;

    /// <summary>Why the last save failed (a locked file, a full disk), or null once a save worked.</summary>
    public string? SaveProblem { get; private set; }

    /// <summary>A rock over this mass, in kg, is a heavyweight.</summary>
    public const double HeavyKg = 100_000;

    /// <summary>A rock over this inert share, in percent, is mostly filler.</summary>
    public const double FillerPct = 80;

    /// <summary>A read order that took at least this long, in minutes, is a patient one.</summary>
    public const int PatientMinutes = 24 * 60;

    /// <summary>A ping matched to a ship ore. Counts once per number and place (see <see cref="ClusterMemory"/>); true when it counted.</summary>
    public bool ObserveCluster(string ore, string? system, int number, string? place, int rocks, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(ore)) return false;
        lock (_gate)
        {
            if (!_clusters.Add(number, place, nowUtc)) return false;
            var c = Store.Counts;
            var name = OreCatalog.Default.Find(ore)?.Name ?? ore.Trim();
            c.DistinctClusters++;
            c.OreKinds.Add(name);
            if (!string.IsNullOrWhiteSpace(system)) c.Systems.Add(system.Trim());
            var day = Day(nowUtc);
            c.ClustersByDay[day] = c.ClustersByDay.GetValueOrDefault(day) + 1;
            if (CareerRules.RarityOf(name) == Rarity.Legendary) c.LegendaryClusters++;
            c.BiggestCluster = Math.Max(c.BiggestCluster, rocks);
            TrySave();
            return true;
        }
    }

    /// <summary>A rock whose scan panel was read. <paramref name="key"/> identifies the rock, so looking at it again counts once; true when it counted.</summary>
    public bool ObserveRock(string key, int oreCount, double? massKg, double inertPct, Rarity rarest, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(key)) return false;
        lock (_gate)
        {
            if (_rocks.Seen(key, nowUtc)) return false;
            var c = Store.Counts;
            c.Rocks++;
            if (oreCount >= 4) c.RocksWith4Ores++;
            if (massKg > HeavyKg) c.RocksOver100t++;
            if (inertPct > FillerPct) c.RocksOver80Inert++;
            c.RockXpTotal += CareerRules.RockXp * CareerRules.TierMultiplier(rarest);
            TrySave();
            return true;
        }
    }

    /// <summary>
    /// Rocks scanned before the career existed (stats.json's lifetime count), counted once at common tier so a player who used
    /// older versions does not start from zero. Clusters cannot be rebuilt and start at zero.
    /// </summary>
    public void BackfillRocks(int rocksScanned)
    {
        lock (_gate)
        {
            var c = Store.Counts;
            if (c.RocksBackfilled) return;
            c.RocksBackfilled = true;
            var n = Math.Max(0, rocksScanned);
            c.Rocks += n;
            c.RockXpTotal += n * CareerRules.RockXp;
            TrySave();
        }
    }

    // Saving must never stop a read or a refresh: a failure is kept for the next try and reported.
    private void TrySave()
    {
        try
        {
            Store.Save();
            _unsaved = false;
            SaveProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _unsaved = true;
            SaveProblem = $"The career could not be saved ({e.Message}).";
        }
    }

    /// <summary>The career now. Achievements reached for the first time are recorded with today's UTC day and saved.</summary>
    public CareerSnapshot Snapshot(IReadOnlyList<LedgerEntry> ledger, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        lock (_gate)
        {
            var progress = Progress(ledger, Store.Counts);
            var newly = new List<string>();
            foreach (var a in CareerRules.Achievements)
            {
                if (Store.Unlocked.ContainsKey(a.Code) || progress[a.Metric] < a.Threshold) continue;
                Store.Unlocked[a.Code] = Day(nowUtc);
                newly.Add(a.Code);
            }
            if (newly.Count > 0 || _unsaved) TrySave();

            var earned = CareerRules.Achievements.Where(a => Store.Unlocked.ContainsKey(a.Code)).ToList();
            var totals = CareerXp.Totals(ledger, Store.Counts, earned);
            var rank = CareerRules.RankOf(totals.Total);
            var step = CareerRules.Ranks[rank - 1];
            var next = rank < CareerRules.Ranks.Count ? CareerRules.Ranks[rank] : null;
            return new CareerSnapshot(rank, step.Title, step.XpFrom, next?.Title, next?.XpFrom, totals.Refinery, totals.Survey,
                earned.Select(a => a.Code).ToList(), newly, progress);
        }
    }

    /// <summary>Every metric's value: counts from the store, refinery ones from the ledger (typed orders never count for quality or patience).</summary>
    public static Dictionary<Metric, long> Progress(IReadOnlyList<LedgerEntry> ledger, CareerCounts counts)
    {
        var orders = CareerXp.Orders(ledger).ToList();
        var read = orders.Where(o => !o.Any(e => e.Typed)).ToList();
        long Best(int min) => read.Count(o => o.Max(e => e.Quality) >= min);

        var result = new Dictionary<Metric, long>();
        foreach (var m in Enum.GetValues<Metric>())
        {
            result[m] = counts.Value(m) ?? m switch
            {
                Metric.RefineryOrders => orders.Count,
                Metric.FullHolds => orders.Count(o => CareerXp.OrderScu(o) >= 32),
                Metric.BigHauls => orders.Count(o => CareerXp.OrderScu(o) >= 90),
                Metric.Orders900 => Best(900),
                Metric.Orders800 => Best(800),
                Metric.PerfectOrders => Best(1000),
                Metric.Pebbles => orders.Count(o => CareerXp.OrderScu(o) is > 0 and < 1),
                Metric.PatientOrders => read.Count(o => o.Max(e => e.Minutes) >= PatientMinutes),
                _ => 0,
            };
        }
        return result;
    }

    private static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
