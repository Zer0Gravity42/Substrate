namespace Mining.Core.Loadout;

/// <summary>One thing a gadget changes: whether it goes up, whether the change is big (two arrows), and its plain name.</summary>
public sealed record GadgetEffect(bool Up, bool Large, string Label)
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

    private static IEnumerable<GadgetEffect> All(Gadget g) =>
        new (double Change, string Label)[]
        {
            (g.ResistancePct, "Resistance"),
            (g.InstabilityPct, "Instability"),
            (g.WindowPct, "Charge window"),
            (g.RatePct, "Charge rate"),
            (g.ClusterPct, "Inert materials"),
        }
        .Where(x => x.Change != 0)
        .Select(x => new GadgetEffect(x.Change > 0, Math.Abs(x.Change) >= LargeAt, x.Label));
}
