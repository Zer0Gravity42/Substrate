namespace Mining.Core.Loadout;

/// <summary>How the break verdict is worked out: one head on its own, or the whole crew together.</summary>
public enum BreakMode { Solo, Crew }

/// <summary>
/// The verdict for one rock and the heads that make it. <paramref name="Seats"/> are indexes into the rig's heads, in seat order.
/// <paramref name="WithoutActive"/> is the same heads with their active modules taken out, when active modules are counted and
/// some of those heads have one; null otherwise. <paramref name="Alone"/> is every head's own result on its own, in seat order, so
/// the Scan page can say what each head would need whether or not it was picked.
/// </summary>
public sealed record BreakPlan(BreakMode Mode, BreakResult Result, IReadOnlyList<int> Seats, BreakResult? WithoutActive, IReadOnlyList<HeadResult> Alone)
{
    /// <summary>True when the rock breaks only with active modules fired (Surge and the like).</summary>
    public bool NeedsActive => Result.Verdict == BreakVerdict.Yes && WithoutActive is { Verdict: not BreakVerdict.Yes };
}

/// <summary>
/// Picks the heads that break a rock. Solo: the one head that breaks it on its own, the hold closest to 60 % first. Crew: the
/// heads added strongest first until the crew breaks it, or all of them when none does. Our own rule; the model itself is
/// <see cref="BreakCalc"/>.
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
        return new BreakPlan(mode, result, seats, without, alone);
    }

    private static (List<int> Seats, BreakResult Result) Solo(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget)
    {
        var singles = Enumerable.Range(0, heads.Count)
            .Select(i => (Index: i, Result: BreakCalc.Evaluate(massKg, resistancePct, [heads[i]], gadget)!))
            .ToList();

        // A head that breaks the rock alone, the hold nearest the preferred one first; else an unsure one, else the most power through.
        var breaking = singles.Where(c => c.Result.Verdict == BreakVerdict.Yes)
            .OrderBy(c => Math.Abs((c.Result.HoldPercent ?? double.MaxValue) - PreferredHold)).ThenBy(c => c.Index)
            .ToList();
        var pick = breaking.Count > 0
            ? breaking[0]
            : singles.OrderBy(c => c.Result.Verdict == BreakVerdict.Unsure ? 0 : 1).ThenByDescending(c => c.Result.Through).ThenBy(c => c.Index).First();
        return ([pick.Index], pick.Result);
    }

    private static (List<int> Seats, BreakResult Result) Crew(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget)
    {
        var strongest = Enumerable.Range(0, heads.Count)
            .OrderByDescending(i => BreakCalc.Evaluate(massKg, resistancePct, [heads[i]], gadget)!.Through)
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
}
