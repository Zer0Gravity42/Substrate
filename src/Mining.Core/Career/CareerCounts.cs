namespace Mining.Core.Career;

/// <summary>
/// The career's own permanent counts, kept in career.json. They start at zero on the first version that has them and cannot
/// be rebuilt for the past. Refinery numbers are not here: they come from the refinery ledger, which is kept for good.
/// </summary>
public sealed class CareerCounts
{
    /// <summary>Clusters found, each counted once (see <see cref="ClusterMemory"/>).</summary>
    public int DistinctClusters { get; set; }

    /// <summary>The ore kinds (catalog names) seen as clusters.</summary>
    public HashSet<string> OreKinds { get; set; } = new(StringComparer.Ordinal);

    public int LegendaryClusters { get; set; }

    /// <summary>The most rocks one cluster has read as.</summary>
    public int BiggestCluster { get; set; }

    /// <summary>The star systems a cluster was found in.</summary>
    public HashSet<string> Systems { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Clusters found per UTC day (yyyy-MM-dd).</summary>
    public Dictionary<string, int> ClustersByDay { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Rocks scanned up close, each counted once.</summary>
    public int Rocks { get; set; }

    public int RocksWith4Ores { get; set; }
    public int RocksOver100t { get; set; }
    public int RocksOver80Inert { get; set; }

    /// <summary>Rocks so far, each weighted by the tier of its rarest ore (1 to 4). XP is this times <see cref="CareerRules.RockXp"/>.
    /// The name is kept so career.json files from 1.3 still load: they held the same number.</summary>
    public double RockXpTotal { get; set; }

    /// <summary>The rocks scanned before the career existed were added (once, on the first run with a career).</summary>
    public bool RocksBackfilled { get; set; }

    /// <summary>The best day's clusters.</summary>
    public int MaxClustersInADay() => ClustersByDay.Count == 0 ? 0 : ClustersByDay.Values.Max();

    /// <summary>The count a metric measures, or null for one that comes from the refinery ledger.</summary>
    public long? Value(Metric metric) => metric switch
    {
        Metric.DistinctClusters => DistinctClusters,
        Metric.OreKinds => OreKinds.Count,
        Metric.LegendaryClusters => LegendaryClusters,
        Metric.BiggestCluster => BiggestCluster,
        Metric.Systems => Systems.Count,
        Metric.MaxClustersInADay => MaxClustersInADay(),
        Metric.Rocks => Rocks,
        Metric.RocksWith4Ores => RocksWith4Ores,
        Metric.RocksOver100t => RocksOver100t,
        Metric.RocksOver80Inert => RocksOver80Inert,
        _ => null,
    };
}
