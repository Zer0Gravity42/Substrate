namespace Mining.Core.Loadout;

/// <summary>
/// How heavy a rock a rig surely breaks at a given resistance: the largest mass the planner still calls a break (both models
/// agree). Solo takes the best single head; Crew the best run of the strongest heads, as <see cref="BreakPlanner"/> picks them.
/// Both models drain power in proportion to mass, so each limit comes straight from one evaluation at 1 kg.
/// </summary>
public static class BreakReach
{
    /// <summary>The largest mass in kg that breaks, or 0 when none does (no heads, or the resistance shuts every head out).</summary>
    public static double MaxMass(IReadOnlyList<HeadSetup> heads, double resistancePct, BreakMode mode, Gadget? gadget = null, bool countActive = true)
    {
        ArgumentNullException.ThrowIfNull(heads);
        if (heads.Count == 0) return 0;
        if (mode == BreakMode.Auto)
            return Math.Max(MaxMass(heads, resistancePct, BreakMode.Solo, gadget, countActive), MaxMass(heads, resistancePct, BreakMode.Crew, gadget, countActive));
        var usable = countActive ? heads : heads.Select(h => h.WithoutActive()).ToList();
        if (mode == BreakMode.Solo)
            return usable.Max(h => Sure([h], resistancePct, gadget));

        var strongest = usable.OrderByDescending(h => BreakCalc.Evaluate(1, resistancePct, [h], gadget)?.Through ?? 0).ToList();
        return Enumerable.Range(1, strongest.Count).Max(k => Sure(strongest.Take(k).ToList(), resistancePct, gadget));
    }

    /// <summary>The mass both models agree breaks with these heads together.</summary>
    private static double Sure(IReadOnlyList<HeadSetup> heads, double resistancePct, Gadget? gadget)
    {
        if (BreakCalc.Evaluate(1, resistancePct, heads, gadget) is not { } one) return 0;
        var main = one.Through / one.Drain;
        var linear = double.IsInfinity(one.LinearNeeded) || one.LinearNeeded <= 0 ? 0 : one.LinearAvailable / one.LinearNeeded;
        return Math.Max(0, Math.Min(main, linear));
    }
}
