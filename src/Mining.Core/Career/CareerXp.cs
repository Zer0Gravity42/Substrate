using Mining.Core.Refining;

namespace Mining.Core.Career;

/// <summary>Refinery, survey and total XP. Each includes the achievements of its bucket; survey has its scanning part capped.</summary>
public sealed record XpTotals(long Refinery, long Survey)
{
    public long Total => Refinery + Survey;
}

/// <summary>
/// The career's XP maths. Pure. Refinery XP comes from the ledger: each finished order earns a base, plus its SCU in times
/// the tier of each material (an order counts up to <see cref="CareerRules.SizeCapScu"/>), plus a quality bonus when it was
/// read off the terminal; a typed order earns half. Scanning XP (clusters and rocks) counts up to 60% of refinery XP, and
/// at least 800, so a player who only scans still ranks up. Achievement XP always counts in full.
/// </summary>
public static class CareerXp
{
    /// <summary>The XP of every order in the ledger. Entries of one order share the part of their Id before the last ':'.</summary>
    public static long RefineryXp(IEnumerable<LedgerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Orders(entries).Sum(OrderXp);
    }

    /// <summary>The ledger's entries grouped by order, in first-seen order.</summary>
    public static IEnumerable<IReadOnlyList<LedgerEntry>> Orders(IEnumerable<LedgerEntry> entries) =>
        entries.Where(e => e is not null).GroupBy(e => OrderId(e.Id)).Select(g => (IReadOnlyList<LedgerEntry>)g.ToList());

    /// <summary>The order an entry belongs to: its Id up to the last ':'.</summary>
    public static string OrderId(string id)
    {
        var i = id.LastIndexOf(':');
        return i > 0 ? id[..i] : id;
    }

    /// <summary>The SCU in of an order (unknown and negative amounts count as none).</summary>
    public static double OrderScu(IReadOnlyList<LedgerEntry> order) => order.Sum(e => e.ScuIn is > 0 ? e.ScuIn.Value : 0);

    /// <summary>One order's XP: base, plus size by tier (capped), plus the quality bonus of its best read part; half if typed.</summary>
    public static long OrderXp(IReadOnlyList<LedgerEntry> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Count == 0) return 0;
        var scu = OrderScu(order);
        var scale = scu > CareerRules.SizeCapScu ? CareerRules.SizeCapScu / scu : 1.0;
        var size = order.Sum(e => (e.ScuIn is > 0 ? e.ScuIn.Value : 0) * scale * CareerRules.TierMultiplier(CareerRules.RarityOf(e.Material)));
        var typed = order.Any(e => e.Typed);
        var best = typed ? null : order.Max(e => e.Quality);
        var quality = best switch
        {
            >= 900 => CareerRules.Quality900Bonus,
            >= 700 => CareerRules.Quality700Bonus,
            _ => 0,
        };
        var total = CareerRules.BaseOrderXp + size + quality;
        return (long)Math.Floor(typed ? total * CareerRules.TypedShare : total);
    }

    /// <summary>Survey XP before the cap: clusters, the legendary extra, and rocks by tier.</summary>
    public static long SurveyRaw(CareerCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return (long)counts.DistinctClusters * CareerRules.ClusterXp + (long)counts.LegendaryClusters * CareerRules.LegendaryClusterBonus
            + (long)Math.Floor(Math.Max(0, counts.RockXpTotal) * CareerRules.RockXp);
    }

    /// <summary>The most scanning XP that counts: 60% of refinery XP, and at least <see cref="CareerRules.SurveyStarter"/>.</summary>
    public static long SurveyCap(long refineryXp) =>
        Math.Max(CareerRules.SurveyStarter, (long)Math.Floor(Math.Max(0, refineryXp) * CareerRules.SurveyShare));

    /// <summary>Refinery and survey XP, each with the XP of the earned achievements in its bucket; only the scanning part is capped.</summary>
    public static XpTotals Totals(IEnumerable<LedgerEntry> ledger, CareerCounts counts, IEnumerable<Achievement> earned)
    {
        ArgumentNullException.ThrowIfNull(earned);
        var list = earned.ToList();
        var refinery = RefineryXp(ledger) + list.Where(a => a.Bucket == XpBucket.Refinery).Sum(a => (long)a.Xp);
        var scanning = Math.Min(SurveyRaw(counts), SurveyCap(refinery));
        return new XpTotals(refinery, scanning + list.Where(a => a.Bucket == XpBucket.Survey).Sum(a => (long)a.Xp));
    }
}
