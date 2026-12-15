using Mining.Core.Config;
using Mining.Core.Refining;

namespace Mining.Core.Pricing;

/// <summary>Where a yield figure came from.</summary>
public enum YieldSource
{
    /// <summary>The community numbers plus the station's UEX modifier; nothing of the player's own to check them against.</summary>
    Formula,

    /// <summary>The formula scaled by how far the player's own finished orders fell short of it.</summary>
    Scaled,

    /// <summary>The average of the player's own finished orders of this ore.</summary>
    Orders,
}

public sealed record YieldEstimate(double Percent, YieldSource Source);

/// <summary>
/// What the player's finished refinery orders actually returned: SCU out as a share of SCU in, per ore. An ore with orders of its
/// own uses their average (the newest <see cref="PerOre"/>); any other ore uses the formula scaled by the median shortfall of
/// all the orders, since the game's yield differs from the community numbers by a roughly steady amount. With no orders the
/// formula stands, unchecked. Immutable.
/// </summary>
public sealed class LearnedYields
{
    /// <summary>How many of an ore's newest orders are averaged.</summary>
    public const int PerOre = 5;

    /// <summary>How many of the newest orders overall set the scale for ores with none of their own.</summary>
    public const int ForScale = 30;

    private const double LowestScale = 0.2;

    public static readonly LearnedYields None = new([]);

    private readonly IReadOnlyList<Sample> _samples;

    private LearnedYields(IReadOnlyList<Sample> samples) => _samples = samples;

    private sealed record Sample(string Ore, string Station, string Method, double Percent);

    /// <summary>True when no finished order gave a usable figure.</summary>
    public bool IsEmpty => _samples.Count == 0;

    public int Count => _samples.Count;

    /// <summary>
    /// The samples are the ledger entries that show both SCU in and SCU out, with an output no larger than the input, oldest
    /// first (by day, then ledger order).
    /// </summary>
    public static LearnedYields From(IEnumerable<LedgerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var samples = entries
            .Select((e, i) => (Entry: e, Index: i))
            .Where(x => x.Entry is { ScuIn: > 0, ScuOut: >= 0 } && x.Entry.ScuOut <= x.Entry.ScuIn)
            .OrderBy(x => x.Entry.Day, StringComparer.Ordinal).ThenBy(x => x.Index)
            .Select(x => new Sample(OreKey(x.Entry.Material), x.Entry.Station ?? "", x.Entry.Method ?? "",
                x.Entry.ScuOut!.Value / x.Entry.ScuIn!.Value * 100.0))
            .Where(s => s.Ore.Length > 0 && s.Percent > 0)
            .ToList();
        return samples.Count == 0 ? None : new LearnedYields(samples);
    }

    /// <summary>The yield for the ore with the source it rests on. Never above 100 or below 0.</summary>
    public YieldEstimate Estimate(string oreName, Settings settings, StationModifiers? uex)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var formula = RefineryYield.PercentFor(oreName, settings, uex);
        var ore = OreKey(oreName);
        var own = _samples.Where(s => string.Equals(s.Ore, ore, StringComparison.OrdinalIgnoreCase)).TakeLast(PerOre).ToList();
        if (own.Count > 0)
            return new YieldEstimate(Math.Clamp(own.Average(s => s.Percent), 0, 100), YieldSource.Orders);
        if (Scale(settings, uex) is double scale)
            return new YieldEstimate(Math.Clamp(formula * scale, 0, 100), YieldSource.Scaled);
        return new YieldEstimate(formula, YieldSource.Formula);
    }

    /// <summary>The median of (what each order returned ÷ what the formula expected for its ore, station and method), or null with no orders.</summary>
    private double? Scale(Settings settings, StationModifiers? uex)
    {
        if (_samples.Count == 0)
            return null;
        var ratios = _samples.TakeLast(ForScale)
            .Select(s => (Expected: RefineryYield.PercentFor(s.Ore, settings, uex, FullStation(s.Station, uex), s.Method), s.Percent))
            .Where(x => x.Expected > 0)
            .Select(x => x.Percent / x.Expected)
            .Order().ToList();
        if (ratios.Count == 0)
            return null;
        var mid = ratios.Count / 2;
        var median = ratios.Count % 2 == 1 ? ratios[mid] : (ratios[mid - 1] + ratios[mid]) / 2;
        return Math.Clamp(median, LowestScale, 1.0);
    }

    /// <summary>The ledger names a station briefly ("Levski"); UEX's list has "Refinement Center - Levski".</summary>
    private static string? FullStation(string station, StationModifiers? uex)
    {
        station = station.Trim();
        if (station.Length == 0 || uex is null)
            return null;
        return uex.Stations.FirstOrDefault(s => string.Equals(s, station, StringComparison.OrdinalIgnoreCase))
            ?? uex.Stations.FirstOrDefault(s => s.EndsWith(" - " + station, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The ore's name without a " (Ore)" or " (Raw)" tail, trimmed.</summary>
    private static string OreKey(string? name)
    {
        var n = (name ?? "").Trim();
        foreach (var tail in new[] { " (Ore)", " (Raw)" })
            if (n.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                n = n[..^tail.Length].TrimEnd();
        return n;
    }
}
