using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Analysis;

/// <summary>One ore a signature can be: so many rocks of it, and whether it is one of the player's target ores.</summary>
public sealed record ScanMatch(Ore Ore, int Count, bool IsTarget);

/// <summary>One step of a cluster chart: how many rocks, the signature they make together, and whether it is the one read.</summary>
public sealed record ClusterStep(int Count, int Signature, bool Matched);

/// <summary>
/// What the Scan page shows of a radar signature: the number, every ore and rock count it can be (rarest first, then fewest
/// rocks), and the cluster chart of the first match: the signatures 1 up to the most rocks a cluster of that ore's rarity holds
/// (<see cref="OreCatalog.MaxRocksFor"/>) make, the one read marked.
/// </summary>
public sealed record ScanSummary(int Signature, IReadOnlyList<ScanMatch> Matches, Ore? ChartOre, IReadOnlyList<ClusterStep> Cluster)
{
    /// <summary>The summary of a ping, or null when it has no number (a ship, an unclear read).</summary>
    public static ScanSummary? From(PingResult ping, OreCatalog catalog, IReadOnlySet<string> targets)
    {
        ArgumentNullException.ThrowIfNull(ping);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(targets);
        if (ping.Number is not { } number || number <= 0)
            return null;
        var matches = ping.Candidates
            .Select(c => new ScanMatch(c.Ore, c.Count, targets.Contains(c.Ore.Name)))
            .OrderByDescending(m => m.Ore.Rarity).ThenBy(m => m.Count)
            .ToList();
        if (matches.Count == 0)
            return new ScanSummary(number, matches, null, []);
        var first = matches[0];
        var steps = Math.Max(catalog.MaxRocksFor(first.Ore.Rarity), first.Count);
        var cluster = Enumerable.Range(1, steps)
            .Select(n => new ClusterStep(n, first.Ore.Signature * n, n == first.Count))
            .ToList();
        return new ScanSummary(number, matches, first.Ore, cluster);
    }
}
