namespace Mining.Core.Loadout;

/// <summary>
/// A rock that needs less than the laser's lowest throttle: up close the charge climbs on its own even at the minimum, and
/// standing further off is the one control left. <paramref name="Metres"/> is about where it holds at <paramref name="ThrottlePct"/>,
/// or null when so little power is needed that only the last metres of the laser's reach would do.
/// </summary>
public sealed record BackOffAdvice(double FloorPct, double ThrottlePct, double? Metres);

/// <summary>
/// What distance does to a break: the hold figures assume every head is inside its optimal range, and past it a head's power
/// falls off (<see cref="RangeFalloff"/>). Estimates only, as good as the straight-line falloff.
/// </summary>
public static class BreakDistance
{
    /// <summary>Below a tenth of the power is the last few metres before nothing: a little drift there decides the break.</summary>
    private const double LeastShare = 0.10;

    /// <summary>
    /// How far off the heads still hold the break at full throttle: the furthest distance where the power that gets through,
    /// each head's falling off by its own ranges, still meets the rock's drain. Null when the break cannot be held at all.
    /// <paramref name="heads"/> line up with <paramref name="result"/>'s heads.
    /// </summary>
    public static double? HoldsTo(BreakResult result, IReadOnlyList<HeadSetup> heads)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(heads);
        if (result.HoldPercent is null || heads.Count != result.Heads.Count || heads.Count == 0)
            return null;
        double Through(double metres) => heads.Select((h, i) => result.Heads[i].PowerThrough * RangeFalloff.Share(h.Head, metres)).Sum();

        // The power through only falls with distance, so the edge is found by halving.
        double near = heads.Min(h => h.Head.OptimalRange), far = heads.Max(h => h.Head.MaxRange);
        if (Through(far) >= result.Drain) return far;
        for (var i = 0; i < 50 && far - near > 0.001; i++)
        {
            var mid = (near + far) / 2;
            if (Through(mid) >= result.Drain) near = mid;
            else far = mid;
        }
        return near;
    }

    /// <summary>
    /// For a rock one head holds below that head's lowest throttle (its minimum power over its maximum): where to stand so the
    /// laser runs near the minimum plus a quarter, kept between 35 and 60 %. Null when the hold is at or above the minimum.
    /// </summary>
    public static BackOffAdvice? BackOff(HeadSetup head, double holdPercent)
    {
        ArgumentNullException.ThrowIfNull(head);
        if (head.Head.MaxPower <= 0 || holdPercent <= 0) return null;
        var floor = head.Head.MinPower / head.Head.MaxPower * 100;
        if (holdPercent >= floor) return null;
        var throttle = Math.Clamp(floor + 25, 35, 60);
        var share = holdPercent / throttle;
        return new BackOffAdvice(floor, throttle, share < LeastShare ? null : RangeFalloff.MetresFor(head.Head, share));
    }
}
