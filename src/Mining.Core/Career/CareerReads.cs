using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Stats;

namespace Mining.Core.Career;

/// <summary>
/// Turns one read of the game into career counts: every ping matched to one ship ore is a cluster, and a confirmed, valid
/// scan panel is a rock. Ground, salvage, complex and unclear pings are not counted. Nothing counts unless the reader is active.
/// </summary>
public static class CareerReads
{
    /// <summary>
    /// The place that tells clusters with the same ping number apart: the jurisdiction Game.log last named. It is always set,
    /// so the key never flips between a place and none (which would count one cluster twice).
    /// </summary>
    public static string? PlaceOf(Logging.LocationEvent? where) => where?.Jurisdiction;

    /// <summary>Counts the read. True when a new cluster or rock was counted.</summary>
    /// <param name="system">The star system Game.log names, if any.</param>
    /// <param name="place">The place Game.log names, if any (tells clusters with the same number apart).</param>
    public static bool Observe(CareerTracker tracker, OverlayState state, string? system, string? place, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active) return false;

        var changed = false;
        foreach (var view in state.Pings ?? [])
        {
            var ping = view.Result;
            if (ping.State != PingState.Match || ping.Number is not int number || ping.Candidates.Count == 0) continue;
            var top = ping.Candidates[0];
            changed |= tracker.ObserveCluster(top.Ore.Name, system, number, place, top.Count, nowUtc);
        }

        if (state.Panel is { Pending: false, Summary: { } summary, Validation.IsValid: true } panel)
        {
            var ores = summary.Rows.Where(r => !r.IsInert).ToList();
            var inert = summary.Rows.Where(r => r.IsInert).Sum(r => r.Percent);
            var rarest = ores.Select(r => CareerRules.RarityOf(r.OreName)).DefaultIfEmpty(Rarity.Common).Max();
            changed |= tracker.ObserveRock(RockMemory.KeyOf(panel.Reading, summary), ores.Count, panel.Reading.MassKg, inert, rarest, nowUtc);
        }
        return changed;
    }
}
