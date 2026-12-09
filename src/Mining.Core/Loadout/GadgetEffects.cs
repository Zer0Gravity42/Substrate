namespace Mining.Core.Loadout;

/// <summary>
/// One thing a gadget changes: whether it goes up, whether the change is big (two arrows), its plain name, and whether the
/// change is good for the player. Good and bad are not the same as up and down: lower resistance and instability are good.
/// </summary>
public sealed record GadgetEffect(bool Up, bool Large, string Label, bool Good)
{
    /// <summary>"↑", "↑↑", "↓" or "↓↓".</summary>
    public string Arrow => (Up ? "↑" : "↓") + (Large ? (Up ? "↑" : "↓") : "");
}

/// <summary>
/// The gadget's changes split into what it raises and what it lowers, for the arrows on the gadget buttons. A change of 50 % or
/// more is large. Zero changes are left out. No numbers are shown: the arrows say the direction and how much.
/// </summary>
public static class GadgetEffects
{
    /// <summary>A change this big (in percent) gets two arrows.</summary>
    public const double LargeAt = 50;

    public static IReadOnlyList<GadgetEffect> Ups(Gadget gadget) => All(gadget).Where(e => e.Up).ToList();

    public static IReadOnlyList<GadgetEffect> Downs(Gadget gadget) => All(gadget).Where(e => !e.Up).ToList();

    // Each stat, its name, and whether raising it is the good way (resistance and instability: lower is good). The name
    // carries the way the stat moves: "Resistance (less)". The cluster figure is how much ore a break leaves, so when it
    // goes up the inert material goes down: that line says "Inert materials (less)" under the good arrow.
    private static IEnumerable<GadgetEffect> All(Gadget g) =>
        new (double Change, string Label, bool RaisingIsGood, bool Inverse)[]
        {
            (g.ResistancePct, "Resistance", false, false),
            (g.InstabilityPct, "Instability", false, false),
            (g.WindowPct, "Charge window", true, false),
            (g.RatePct, "Charge rate", true, false),
            (g.ClusterPct, "Inert materials", true, true),
        }
        .Where(x => x.Change != 0)
        .Select(x => new GadgetEffect(x.Change > 0, Math.Abs(x.Change) >= LargeAt,
            $"{x.Label} ({((x.Change > 0) != x.Inverse ? "more" : "less")})", (x.Change > 0) == x.RaisingIsGood));
}
