namespace Mining.Core.Loadout;

/// <summary>How the break verdict is worked out: one head on its own, the whole crew together, or the best of both (Auto).</summary>
public enum BreakMode { Solo, Crew, Auto }

/// <summary>
/// One way to break a rock: <see cref="BreakOptionKind.Solo"/> one head alone; <see cref="BreakOptionKind.SoloWithGadget"/> one head
/// alone once <see cref="Gadget"/> is applied; <see cref="BreakOptionKind.Multiple"/> the fewest heads, strongest first, that break it
/// (fewer than all); <see cref="BreakOptionKind.All"/> every head, when that is the only crew that breaks it.
/// </summary>
public enum BreakOptionKind { Solo, SoloWithGadget, Multiple, All }

/// <summary>A way to break a rock. <paramref name="Seats"/> index the rig's heads in seat order.</summary>
public sealed record BreakOption(BreakOptionKind Kind, IReadOnlyList<int> Seats, Gadget? Gadget, BreakResult Result);

/// <summary>
/// The verdict for one rock and the heads that make it. <paramref name="Seats"/> are indexes into the rig's heads, in seat order.
/// <paramref name="WithoutActive"/> is the same heads with their active modules taken out, when active modules are counted and
/// some of those heads have one; null otherwise. <paramref name="Alone"/> is every head's own result on its own, in seat order, so
/// the Scan page can say what each head would need whether or not it was picked. <paramref name="HoldsTo"/> is how far off, in
/// metres, the picked heads still hold the break at full throttle (<see cref="BreakDistance.HoldsTo"/>), when it breaks;
/// <paramref name="BackOff"/> is where to stand when one head holds it below its lowest throttle. <paramref name="Options"/> is
/// set for <see cref="BreakMode.Auto"/> only: every way that breaks the rock, best first (the first is the headline).
/// </summary>
public sealed record BreakPlan(BreakMode Mode, BreakResult Result, IReadOnlyList<int> Seats, BreakResult? WithoutActive, IReadOnlyList<HeadResult> Alone,
    double? HoldsTo = null, BackOffAdvice? BackOff = null, IReadOnlyList<BreakOption>? Options = null)
{
    /// <summary>True when the rock breaks only with active modules fired (Surge and the like).</summary>
    public bool NeedsActive => Result.Verdict == BreakVerdict.Yes && WithoutActive is { Verdict: not BreakVerdict.Yes };

    /// <summary>The best way to break the rock, when <see cref="Options"/> is set and not empty.</summary>
    public BreakOption? Headline => Options is { Count: > 0 } o ? o[0] : null;
}

/// <summary>
/// Picks the heads that break a rock. Solo: of the heads that break it on their own, the one with the best mining zone, which is
/// its optimal charge window weighed by how near its hold is to 60 %. Crew: the heads added strongest first until the crew breaks
/// it, or all of them when none does; between heads as strong, the wider window first. On a tie the middle seat of a three-seat
/// ship goes first, then seat order. Auto: solo if a head breaks it alone, else the crew, and every other way that works is listed
/// with it. The model itself is <see cref="BreakCalc"/>.
/// </summary>
public static class BreakPlanner
{
    /// <summary>The hold the solo pick aims for: a throttle in the middle of the usable range.</summary>
    public const double PreferredHold = 60;

    /// <param name="candidates">Gadgets Auto may apply to make a single head break the rock (those that lower resistance). Ignored otherwise.</param>
    public static BreakPlan? Plan(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget, BreakMode mode, bool countActive,
        IReadOnlyList<Gadget>? candidates = null)
    {
        ArgumentNullException.ThrowIfNull(heads);
        if (heads.Count == 0)
            return null;
        if (mode == BreakMode.Auto)
            return PlanAuto(massKg, resistancePct, heads, gadget, countActive, candidates ?? []);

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

    /// <summary>
    /// Auto. The headline is the first way that works: a head alone (Solo), else a head alone with a gadget (SoloWithGadget), else
    /// the crew (Multiple, or All). The other ways that work follow it, so both can be shown. The plan's own verdict is the plain
    /// one (the headline's result, or the crew's with no gadget), so alerts and stats count a gadget as not yet applied.
    /// </summary>
    private static BreakPlan? PlanAuto(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget, bool countActive,
        IReadOnlyList<Gadget> candidates)
    {
        var usable = countActive ? heads : heads.Select(h => h.WithoutActive()).ToList();
        if (BreakCalc.Evaluate(massKg, resistancePct, usable, gadget) is null)
            return null;

        var options = new List<BreakOption>();
        var solo = Plan(massKg, resistancePct, heads, gadget, BreakMode.Solo, countActive)!;
        if (solo.Result.Verdict == BreakVerdict.Yes)
            options.Add(new BreakOption(BreakOptionKind.Solo, solo.Seats, gadget, solo.Result));
        else if (SoloWithGadget(massKg, resistancePct, usable, gadget, candidates) is { } withGadget)
            options.Add(withGadget);

        // The crew: the fewest of the strongest heads, two or more, that break it. Only the crew's own first run can be a single
        // head, which the solo option already covers, so the loop starts at two.
        var order = Strongest(massKg, resistancePct, usable, gadget);
        for (var k = 2; k <= order.Count; k++)
        {
            var seats = order.Take(k).OrderBy(i => i).ToList();
            var result = BreakCalc.Evaluate(massKg, resistancePct, seats.Select(i => usable[i]).ToList(), gadget)!;
            if (result.Verdict != BreakVerdict.Yes)
                continue;
            options.Add(new BreakOption(k == order.Count ? BreakOptionKind.All : BreakOptionKind.Multiple, seats, gadget, result));
            break;
        }

        // The plan's own figures: the solo pick when a head breaks it alone (with or without a gadget), else the crew's.
        var headline = options.Count > 0 ? options[0].Kind : (BreakOptionKind?)null;
        var basePlan = headline is BreakOptionKind.Solo or BreakOptionKind.SoloWithGadget
            ? solo
            : Plan(massKg, resistancePct, heads, gadget, BreakMode.Crew, countActive)!;
        return basePlan with { Options = options };
    }

    /// <summary>The best single head that a gadget (lowering resistance) lets break the rock alone, by mining zone; null when none does.</summary>
    private static BreakOption? SoloWithGadget(double massKg, double resistancePct, IReadOnlyList<HeadSetup> usable, Gadget? applied, IReadOnlyList<Gadget> candidates)
    {
        BreakOption? best = null;
        var bestZone = double.NegativeInfinity;
        foreach (var g in candidates.Where(g => g.ResistancePct < 0 && !g.Equals(applied)))
        {
            for (var i = 0; i < usable.Count; i++)
            {
                var result = BreakCalc.Evaluate(massKg, resistancePct, [usable[i]], g);
                if (result is not { Verdict: BreakVerdict.Yes } || result.HoldPercent is not { } hold)
                    continue;
                var zone = ZoneScore(usable[i], hold);
                if (zone > bestZone)
                    (best, bestZone) = (new BreakOption(BreakOptionKind.SoloWithGadget, [i], g, result), zone);
            }
        }
        return best;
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
        var strongest = Strongest(massKg, resistancePct, heads, gadget);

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

    /// <summary>The heads strongest first: the power each gets through, then its window, then the middle seat, then seat order.</summary>
    private static List<int> Strongest(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget)
    {
        var middle = SeatNames.Middle(heads.Count);
        return Enumerable.Range(0, heads.Count)
            .OrderByDescending(i => Level(BreakCalc.Evaluate(massKg, resistancePct, [heads[i]], gadget)!.Through))
            .ThenByDescending(i => Level(heads[i].WindowFactor))
            .ThenBy(i => i == middle ? 0 : 1)
            .ThenBy(i => i)
            .ToList();
    }

    /// <summary>A figure rounded so that two heads alike compare as equal however the sums fall.</summary>
    private static double Level(double value) => Math.Round(value, 6);
}
