namespace Mining.Core.Loadout;

/// <summary>How much a rock wants the gadget advised for it.</summary>
public enum GadgetNeed
{
    /// <summary>No gadget: none helps, or there were none to try.</summary>
    None,

    /// <summary>The heads cannot hold the break without it, and can with it.</summary>
    Required,

    /// <summary>The heads hold the break near full power; with it they hold it with room to spare.</summary>
    Recommended,

    /// <summary>The rock breaks as it is; the gadget makes it calmer or keeps more ore.</summary>
    Optional,

    /// <summary>The two break calculations disagree on the rock; with the gadget they agree it breaks.</summary>
    Settles,
}

/// <summary>What an optional gadget is for.</summary>
/// <summary><see cref="General"/>: nothing in particular is needed, so the gadget with the most good effects is the pick.</summary>
public enum GadgetGoal { Breakable, Safer, Easier, Yield, General }

/// <summary>
/// The one gadget advised for a rock (one goes on a deposit). <paramref name="HoldWithout"/> and <paramref name="HoldWith"/> are
/// the laser power, in percent, that holds the break without and with it (over 100: it cannot be held). <paramref name="Hopeless"/>:
/// the heads cannot hold it and no gadget brings it into reach.
/// </summary>
public sealed record GadgetAdvice(Gadget? Gadget, GadgetNeed Need, GadgetGoal? Goal, double? HoldWithout, double? HoldWith, bool Hopeless = false);

/// <summary>
/// Picks the gadget for a rock by a fixed order of needs, one gadget only:
/// <list type="number">
/// <item>Breaking it. The share of the heads' power the rock takes (its drain over the power that gets through) is worked out with
/// no gadget and with each gadget that lowers resistance. Over <see cref="Comfortable"/> the lowest share wins. Over
/// <see cref="Edge"/> (the heads cannot hold it) that gadget is Required when it brings the share to the edge or under, else no
/// gadget can help. Between the two it is Recommended when it brings the share under <see cref="Comfortable"/>.</item>
/// <item>Otherwise, a rock of instability <see cref="Unstable"/> or more gets the gadget that lowers instability most.</item>
/// <item>Otherwise, under a laser with a narrow charge window (<see cref="NarrowWindow"/>), the gadget that widens it most.</item>
/// <item>Otherwise the one that keeps the most ore on the break (cluster).</item>
/// </list>
/// Ties go to the first gadget in the table. The power figures come from <see cref="BreakPlanner"/> under the saved mode, so a
/// Mole in solo mode is advised for the head that would break it alone.
/// </summary>
public static class GadgetAdvisor
{
    /// <summary>A share of the heads' power at or under this leaves room to raise the charge.</summary>
    public const double Comfortable = 0.90;

    /// <summary>Over this share the heads cannot hold the break: our break model's own line (the verdict says No over it).</summary>
    public const double Edge = 1.0;

    /// <summary>Instability from which a calmer rock is the thing to ask for.</summary>
    public const double Unstable = 5;

    /// <summary>A laser whose optimal charge window is under this share of the rock's own (passive modules counted) is a narrow one.</summary>
    public const double NarrowWindow = 0.70;

    private const double NoneThrough = 1e9;

    /// <summary>The advice for a rock, or null without a rock, heads or gadgets to try.</summary>
    public static GadgetAdvice? Advise(double massKg, double resistancePct, double? instability, IReadOnlyList<HeadSetup> heads,
        IReadOnlyList<Gadget> gadgets, BreakMode mode, bool countActive)
    {
        ArgumentNullException.ThrowIfNull(heads);
        ArgumentNullException.ThrowIfNull(gadgets);
        if (gadgets.Count == 0 || Plan(massKg, resistancePct, heads, null, mode, countActive) is not { } plain || ShareOf(plain) is not { } asIs)
            return null;

        if (plain.Result.Verdict == BreakVerdict.Unsure)
        {
            // The two calculations disagree: the gadget that makes both agree it breaks settles it (the lowest share wins).
            Gadget? settle = null;
            var settleShare = double.MaxValue;
            foreach (var g in gadgets.Where(g => g.ResistancePct < 0))
            {
                if (Plan(massKg, resistancePct, heads, g, mode, countActive) is { } with && with.Result.Verdict == BreakVerdict.Yes
                    && ShareOf(with) is { } share && share < settleShare)
                    (settle, settleShare) = (g, share);
            }
            if (settle is not null)
                return new GadgetAdvice(settle, GadgetNeed.Settles, GadgetGoal.Breakable, Hold(asIs), Hold(settleShare));
        }

        if (asIs > Comfortable)
        {
            Gadget? best = null;
            var bestShare = asIs;
            foreach (var g in gadgets.Where(g => g.ResistancePct < 0))
            {
                if (Share(massKg, resistancePct, heads, g, mode, countActive) is { } share && share < bestShare)
                    (best, bestShare) = (g, share);
            }
            if (asIs > Edge)
            {
                return best is not null && bestShare <= Edge
                    ? new GadgetAdvice(best, GadgetNeed.Required, GadgetGoal.Breakable, Hold(asIs), Hold(bestShare))
                    : new GadgetAdvice(null, GadgetNeed.None, null, Hold(asIs), null, Hopeless: true);
            }
            if (best is not null && bestShare <= Comfortable)
                return new GadgetAdvice(best, GadgetNeed.Recommended, GadgetGoal.Breakable, Hold(asIs), Hold(bestShare));
        }

        if (instability is >= Unstable && First(gadgets, g => g.InstabilityPct < 0, g => -g.InstabilityPct) is { } calmer)
            return new GadgetAdvice(calmer, GadgetNeed.Optional, GadgetGoal.Safer, Hold(asIs), null);
        if (plain.Seats.Count > 0 && heads[plain.Seats[0]].WindowFactor < NarrowWindow
            && First(gadgets, g => g.WindowPct > 0, g => g.WindowPct) is { } wider)
            return new GadgetAdvice(wider, GadgetNeed.Optional, GadgetGoal.Easier, Hold(asIs), null);
        if (First(gadgets, g => g.ClusterPct > 0, g => g.ClusterPct) is { } yield)
            return new GadgetAdvice(yield, GadgetNeed.Optional, GadgetGoal.Yield, Hold(asIs), null);
        // Nothing in particular is needed: still name the gadget with the most good effects, so there is always one to try.
        if (First(gadgets, g => GadgetEffects.Ups(g).Concat(GadgetEffects.Downs(g)).Any(e => e.Good),
                g => GadgetEffects.Ups(g).Concat(GadgetEffects.Downs(g)).Count(e => e.Good)) is { } general)
            return new GadgetAdvice(general, GadgetNeed.Optional, GadgetGoal.General, Hold(asIs), null);
        return new GadgetAdvice(null, GadgetNeed.None, null, Hold(asIs), null);
    }

    /// <summary>The gadget with the highest <paramref name="score"/> among those <paramref name="use"/> keeps, the first on a tie.</summary>
    private static Gadget? First(IReadOnlyList<Gadget> gadgets, Func<Gadget, bool> use, Func<Gadget, double> score)
    {
        Gadget? best = null;
        foreach (var g in gadgets.Where(use))
        {
            if (best is null || score(g) > score(best))
                best = g;
        }
        return best;
    }

    /// <summary>Drain over power through for the heads the planner picks, or null when there is nothing to plan.</summary>
    private static double? Share(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget, BreakMode mode, bool countActive) =>
        Plan(massKg, resistancePct, heads, gadget, mode, countActive) is { } plan ? ShareOf(plan) : null;

    private static BreakPlan? Plan(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget, BreakMode mode, bool countActive) =>
        BreakPlanner.Plan(massKg, resistancePct, heads, gadget, mode, countActive);

    private static double? ShareOf(BreakPlan plan) => plan.Result.Through > 0 ? plan.Result.Drain / plan.Result.Through : NoneThrough;

    private static double? Hold(double share) => share >= NoneThrough ? null : share * 100;
}

/// <summary>The words for a gadget advice: the overlay pill's and the Scan page's. Pure.</summary>
public static class GadgetWording
{
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>The overlay pill's words for a needed or advised gadget ("NEEDS SABIR", "SABIR ADVISED"); null for anything else.</summary>
    public static string? Pill(GadgetAdvice? advice) => advice switch
    {
        { Need: GadgetNeed.Required, Gadget: { } g } => $"NEEDS {g.Name.ToUpperInvariant()}",
        { Need: GadgetNeed.Recommended or GadgetNeed.Settles, Gadget: { } g } => $"{g.Name.ToUpperInvariant()} ADVISED",
        _ => null,
    };

    /// <summary>The Scan page's line: what to put on the rock and why. <paramref name="resistancePct"/> is the rock's own.</summary>
    public static string Line(GadgetAdvice? advice, double resistancePct, double? instability = null)
    {
        if (advice is null)
            return "";
        var g = advice.Gadget;
        string Resistance() => $"resistance {N(resistancePct)} → {N(Math.Max(0, resistancePct * (1 + g!.ResistancePct / 100)))} %";
        return advice.Need switch
        {
            GadgetNeed.Required =>
                $"Needs {g!.Name}: {Resistance()}. Without it the charge can't be held; with it about {N0(advice.HoldWith)} % laser power holds it.",
            GadgetNeed.Recommended =>
                $"{g!.Name} advised: {Resistance()}, laser power {N0(advice.HoldWithout)} → {N0(advice.HoldWith)} %. Not required, it leaves room to raise the charge.",
            GadgetNeed.Settles => $"{g!.Name} advised: the two break calculations disagree on this rock, and with it they agree it breaks.",
            GadgetNeed.Optional when advice.Goal == GadgetGoal.General => $"Optional: {g!.Name} helps with mining in general.",
            GadgetNeed.Optional when advice.Goal == GadgetGoal.Safer && instability is { } i =>
                $"Optional: {g!.Name} for a calmer rock, instability {N(i)} → {N(i * (1 + g.InstabilityPct / 100))}.",
            GadgetNeed.Optional when advice.Goal == GadgetGoal.Safer => $"Optional: {g!.Name} for a calmer rock.",
            GadgetNeed.Optional when advice.Goal == GadgetGoal.Easier => $"Optional: {g!.Name} widens the charge window (+{N(g.WindowPct)} %), which this laser narrows.",
            GadgetNeed.Optional => $"Optional: {g!.Name} keeps more ore on the break (+{N(g.ClusterPct)} %).",
            _ when advice.Hopeless => "No gadget can help break this deposit: more laser power is required.",
            _ => "The heads can break it as they are; no gadget adds anything here.",
        };
    }

    private static string N(double v) => v.ToString("0.##", Inv);

    private static string N0(double? v) => v is { } x ? x.ToString("0", Inv) : "?";
}
