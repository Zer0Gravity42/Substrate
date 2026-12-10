namespace Mining.Core.Loadout;

/// <summary>How the break verdict is worked out: one head on its own, or the whole crew together.</summary>
public enum BreakMode { Solo, Crew }

/// <summary>
/// The verdict for one rock and the heads that make it. <paramref name="Seats"/> are indexes into the rig's heads, in seat order.
/// <paramref name="WithoutActive"/> is the same heads with their active modules taken out, when active modules are counted and
/// some of those heads have one; null otherwise. <paramref name="Alone"/> is every head's own result on its own, in seat order, so
/// the Scan page can say what each head would need whether or not it was picked. <paramref name="HoldsTo"/> is how far off, in
/// metres, the picked heads still hold the break at full throttle (<see cref="BreakDistance.HoldsTo"/>), when it breaks;
/// <paramref name="BackOff"/> is where to stand when one head holds it below its lowest throttle.
/// </summary>
public sealed record BreakPlan(BreakMode Mode, BreakResult Result, IReadOnlyList<int> Seats, BreakResult? WithoutActive, IReadOnlyList<HeadResult> Alone,
    double? HoldsTo = null, BackOffAdvice? BackOff = null)
{
    /// <summary>True when the rock breaks only with active modules fired (Surge and the like).</summary>
    public bool NeedsActive => Result.Verdict == BreakVerdict.Yes && WithoutActive is { Verdict: not BreakVerdict.Yes };
}

/// <summary>
/// Picks the heads that break a rock. Solo: of the heads that break it on their own, the one with the best mining zone, which is
/// its optimal charge window weighed by how near its hold is to 60 %. Crew: the heads added strongest first until the crew breaks
/// it, or all of them when none does; between heads as strong, the wider window first. On a tie the middle seat of a three-seat
/// ship goes first, then seat order. The model itself is <see cref="BreakCalc"/>.
/// </summary>
public static class BreakPlanner
{
    /// <summary>The hold the solo pick aims for: a throttle in the middle of the usable range.</summary>
    public const double PreferredHold = 60;

    public static BreakPlan? Plan(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget, BreakMode mode, bool countActive)
    {
        ArgumentNullException.ThrowIfNull(heads);
        if (heads.Count == 0)
            return null;
        var usable = countActive ? heads : heads.Select(h => h.WithoutActive()).ToList();
        if (BreakCalc.Evaluate(massKg, resistancePct, usable, gadget) is null)
            return null;

        var (seats, result) = mode == BreakMode.Solo
            ? Solo(massKg, resistancePct, usable, gadget)
            : Crew(massKg, resistancePct, usable, gadget);

        BreakResult? without = null;
        if (countActive && seats.Any(i => heads[i].Modules.Any(m => m.IsActive)))
            without = BreakCalc.Evaluate(massKg, resistancePct, seats.Select(i => heads[i].WithoutActive()).ToList(), gadget);
        var alone = usable.Select(h => BreakCalc.Evaluate(massKg, resistancePct, [h], gadget)!.Heads[0]).ToList();
        var picked = seats.Select(i => usable[i]).ToList();
        double? holdsTo = null;
        BackOffAdvice? backOff = null;
        if (result is { Verdict: BreakVerdict.Yes, HoldPercent: { } hold })
        {
            holdsTo = BreakDistance.HoldsTo(result, picked);
            if (picked.Count == 1)
                backOff = BreakDistance.BackOff(picked[0], hold);
        }
        return new BreakPlan(mode, result, seats, without, alone, holdsTo, backOff);
    }

    /// <summary>
    /// How good a head's mining zone is for a rock it holds alone: its optimal charge window, times a half for holding at all and up
    /// to another half the nearer its hold is to <see cref="PreferredHold"/>. Higher is better.
    /// </summary>
    public static double ZoneScore(HeadSetup head, double holdPercent)
    {
        ArgumentNullException.ThrowIfNull(head);
        var centred = Math.Max(0, 1 - Math.Abs(holdPercent - PreferredHold) / PreferredHold);
        return head.WindowFactor * (0.5 + 0.5 * centred);
    }

    private static (List<int> Seats, BreakResult Result) Solo(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget)
    {
        var singles = Enumerable.Range(0, heads.Count)
            .Select(i => (Index: i, Result: BreakCalc.Evaluate(massKg, resistancePct, [heads[i]], gadget)!))
            .ToList();
        var middle = SeatNames.Middle(heads.Count);

        // A head that breaks the rock alone, the best mining zone first; else an unsure one, else the most power through.
        var breaking = singles.Where(c => c.Result.Verdict == BreakVerdict.Yes)
            .OrderByDescending(c => Level(ZoneScore(heads[c.Index], c.Result.HoldPercent ?? double.MaxValue)))
            .ThenBy(c => c.Index == middle ? 0 : 1).ThenBy(c => c.Index)
            .ToList();
        var pick = breaking.Count > 0
            ? breaking[0]
            : singles.OrderBy(c => c.Result.Verdict == BreakVerdict.Unsure ? 0 : 1).ThenByDescending(c => c.Result.Through).ThenBy(c => c.Index).First();
        return ([pick.Index], pick.Result);
    }

    private static (List<int> Seats, BreakResult Result) Crew(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget)
    {
        var middle = SeatNames.Middle(heads.Count);
        var strongest = Enumerable.Range(0, heads.Count)
            .OrderByDescending(i => Level(BreakCalc.Evaluate(massKg, resistancePct, [heads[i]], gadget)!.Through))
            .ThenByDescending(i => Level(heads[i].WindowFactor))
            .ThenBy(i => i == middle ? 0 : 1)
            .ThenBy(i => i)
            .ToList();

        // The shortest run of the strongest heads that breaks the rock; all of them when none does.
        for (var k = 1; k <= strongest.Count; k++)
        {
            var seats = strongest.Take(k).OrderBy(i => i).ToList();
            var result = BreakCalc.Evaluate(massKg, resistancePct, seats.Select(i => heads[i]).ToList(), gadget)!;
            if (result.Verdict == BreakVerdict.Yes || k == strongest.Count)
                return (seats, result);
        }
        throw new InvalidOperationException("Unreachable: the crew has at least one head.");
    }

    /// <summary>A figure rounded so that two heads alike compare as equal however the sums fall.</summary>
    private static double Level(double value) => Math.Round(value, 6);
}
