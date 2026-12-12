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
        Changes(0, g.ResistancePct, g.InstabilityPct, g.WindowPct, g.RatePct, g.ClusterPct);

    /// <summary>The arrows for a laser head: resistance, instability, charge window and charge rate (a head has no power to show).</summary>
    public static IReadOnlyList<GadgetEffect> ForHead(LaserHead head) =>
        Changes(0, head.ResistancePct, head.InstabilityPct, head.WindowPct, head.RatePct, 0).ToList();

    /// <summary>The arrows for a module: its power as a percentage change of the head's power, then resistance, instability, window and rate.</summary>
    public static IReadOnlyList<GadgetEffect> ForModule(MiningModule module) =>
        Changes((module.PowerMultiplier - 1) * 100, module.ResistancePct, module.InstabilityPct, module.WindowPct, module.RatePct, 0).ToList();

    private static IEnumerable<GadgetEffect> Changes(double power, double resistance, double instability, double window, double rate, double cluster) =>
        new (double Change, string Label, bool RaisingIsGood, bool Inverse)[]
        {
            (power, "Power", true, false),
            (resistance, "Resistance", false, false),
            (instability, "Instability", false, false),
            (window, "Charge window", true, false),
            (rate, "Charge rate", true, false),
            (cluster, "Inert materials", true, true),
        }
        .Where(x => x.Change != 0)
        .Select(x => new GadgetEffect(x.Change > 0, Math.Abs(x.Change) >= LargeAt,
            $"{x.Label} ({((x.Change > 0) != x.Inverse ? "more" : "less")})", (x.Change > 0) == x.RaisingIsGood));
}
