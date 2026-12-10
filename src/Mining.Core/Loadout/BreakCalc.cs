namespace Mining.Core.Loadout;

/// <summary>One laser head as set up on the ship: the head, the modules in its slots, and its crafted laser-power bonus in percent.</summary>
public sealed record HeadSetup(LaserHead Head, IReadOnlyList<MiningModule> Modules, double BonusPct = 0)
{
    /// <summary>
    /// Power at full throttle: the head's maximum times every module's multiplier (modules multiply, checked against the HUD),
    /// then times the crafted bonus (1 + percent / 100). The bonus changes power only.
    /// </summary>
    public double Power => Modules.Aggregate(Head.MaxPower, (p, m) => p * m.PowerMultiplier) * (1 + BonusPct / 100.0);

    /// <summary>The head's factor on rock resistance: its own times every module's, each as 1 + percent/100.</summary>
    public double ResistanceFactor => Modules.Aggregate(1 + Head.ResistancePct / 100.0, (f, m) => f * (1 + m.ResistancePct / 100.0));

    /// <summary>
    /// The size of the optimal charge window as a share of the rock's own (1 = unchanged): the head's change times every passive
    /// module's. Active modules widen it only while they fire, so they are left out.
    /// </summary>
    public double WindowFactor => Modules.Where(m => !m.IsActive).Aggregate(1 + Head.WindowPct / 100.0, (f, m) => f * (1 + m.WindowPct / 100.0));

    /// <summary>The same head with its active modules taken out (the crafted bonus stays).</summary>
    public HeadSetup WithoutActive() => this with { Modules = Modules.Where(m => !m.IsActive).ToList() };
}

/// <summary>What the head count looks like for the verdict.</summary>
public enum BreakVerdict { Yes, No, Unsure }

public sealed record HeadResult(string Name, double Power, double ResistanceFactor, double PowerThrough);

/// <summary>The outcome of one rock against one rig.</summary>
/// <param name="Drain">Power the rock bleeds away per second while it is lasered: mass in kg times 0.2.</param>
/// <param name="Through">Power that gets through the rock's resistance, all heads together.</param>
/// <param name="HeadsNeeded">How many heads like the best one it would take, or null when none could (the rock's resistance shuts it out).</param>
/// <param name="HoldPercent">Throttle that holds the break (Drain over Through), or null when it cannot be held.</param>
/// <param name="LinearNeeded">The cross-check model's power needed against its available power.</param>
public sealed record BreakResult(
    BreakVerdict Verdict, double Drain, double Through, IReadOnlyList<HeadResult> Heads, int? HeadsNeeded, double? HoldPercent,
    double LinearNeeded, double LinearAvailable, bool LinearCanBreak)
{
    public bool CanBreak => Verdict == BreakVerdict.Yes;
}

/// <summary>
/// Can this rig break this rock? Two models of the game's break rule, neither published by the studio, both fitted to
/// measured breaks. The main one lets each head's power through the rock by its own resistance factor and adds the heads
/// up against the rock's drain; the cross-check is a linear model that multiplies the heads' factors together. When they
/// disagree the verdict is Unsure.
/// </summary>
public static class BreakCalc
{
    /// <summary>Share of the rock's mass drained per second by the beam (datamined, the same for ships and ROCs).</summary>
    public const double DrainPerMass = 0.2;

    /// <summary>Exponent of the resistance curve of the main model, fitted to seven measured breaks (refits give 1.16 to 1.27).</summary>
    public const double CurveExponent = 1.21;

    private const int MaxHeads = 12;

    /// <param name="metres">How far the heads stand from the rock. Null, or inside a head's optimal range, is full power; past it each
    /// head puts out its share by its own ranges (<see cref="RangeFalloff"/>).</param>
    public static BreakResult? Evaluate(double massKg, double resistancePct, IReadOnlyList<HeadSetup> heads, Gadget? gadget = null, double? metres = null)
    {
        ArgumentNullException.ThrowIfNull(heads);
        if (heads.Count == 0 || !double.IsFinite(massKg) || massKg <= 0 || !double.IsFinite(resistancePct))
            return null;

        var rock = Math.Clamp(resistancePct, 0, 100) / 100.0 * (1 + (gadget?.ResistancePct ?? 0) / 100.0);
        var drain = DrainPerMass * massKg;
        double PowerOf(HeadSetup h) => metres is { } m ? h.Power * RangeFalloff.Share(h.Head, m) : h.Power;

        var results = heads.Select(h => new HeadResult(h.Head.Name, PowerOf(h), h.ResistanceFactor, Through(PowerOf(h), rock, h.ResistanceFactor))).ToList();
        var through = results.Sum(r => r.PowerThrough);
        var b = through >= drain;

        // Cross-check: the heads' factors multiply, the powers add.
        var combined = heads.Aggregate(1.0, (f, h) => f * h.ResistanceFactor);
        var effective = Math.Clamp(rock * combined, 0, 1);
        var linearNeeded = effective >= 1 ? double.PositiveInfinity : drain / (1 - effective);
        var linearAvailable = heads.Sum(PowerOf);
        var linearOk = linearAvailable >= linearNeeded;

        var verdict = b == linearOk ? (b ? BreakVerdict.Yes : BreakVerdict.No) : BreakVerdict.Unsure;

        var best = results.OrderByDescending(r => r.PowerThrough).First();
        int? needed = null;
        if (best.PowerThrough > 0)
        {
            var n = (int)Math.Ceiling(drain / best.PowerThrough);
            needed = n <= MaxHeads ? Math.Max(1, n) : null;
        }
        double? hold = through > 0 && b ? drain / through * 100.0 : null;
        return new BreakResult(verdict, drain, through, results, needed, hold, linearNeeded, linearAvailable, linearOk);
    }

    /// <summary>Power that gets through: full power times one minus the rock's resistance (times the head's factor) to the fitted exponent.</summary>
    private static double Through(double power, double rock, double factor)
    {
        var r = rock * factor;
        return r >= 1 ? 0 : power * (1 - Math.Pow(Math.Max(0, r), CurveExponent));
    }
}
