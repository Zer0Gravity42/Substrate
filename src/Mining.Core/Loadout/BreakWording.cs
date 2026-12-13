namespace Mining.Core.Loadout;

/// <summary>
/// The words the overlay pill and the Scan headline show for a break plan. Pure, so the wording is checked without a window.
/// <paramref name="labels"/> are the seat labels from <see cref="RockRig.SeatLabels"/>, one per head.
/// </summary>
public static class BreakWording
{
    /// <summary>Why a rock is UNSURE, in plain words: shown under the headline.</summary>
    public const string UnsureExplanation = "Break power is worked out in two ways because Star Citizen's math isn't fully known. "
        + "The two checks disagree, and this rock may be breakable.";

    /// <summary>A break that needs more than one head (a Mole rock one laser cannot break): the pill's orange answer.</summary>
    public static bool NeedsMultiple(BreakPlan plan) => plan.Result.Verdict == BreakVerdict.Yes && plan.Seats.Count > 1;

    /// <summary>A break that one head makes once a gadget is applied: the same orange as <see cref="NeedsMultiple"/>.</summary>
    public static bool NeedsGadget(BreakPlan plan) => plan.Headline?.Kind == BreakOptionKind.SoloWithGadget;

    /// <summary>The overlay pill: CAN BREAK, NEEDS MULTIPLE LASER, SOLO WITH A GADGET, CANNOT BREAK or UNSURE, with the seat when one head is needed.</summary>
    public static string Pill(BreakPlan plan, IReadOnlyList<string> labels)
    {
        if (plan.Headline is { Kind: BreakOptionKind.SoloWithGadget, Gadget: { } g })
            return $"SOLO WITH {g.Name.ToUpperInvariant()}";
        return plan.Result.Verdict switch
        {
            BreakVerdict.Yes when NeedsMultiple(plan) => "NEEDS MULTIPLE LASER",
            BreakVerdict.Yes => "CAN BREAK" + PillSuffix(plan, labels),
            BreakVerdict.No => "CANNOT BREAK",
            _ => "UNSURE",
        };
    }

    /// <summary>The Scan headline: which lasers break the deposit, or that they cannot. Null plan = no verdict yet.</summary>
    public static string Headline(BreakPlan? plan, IReadOnlyList<string> labels)
    {
        if (plan?.Headline is { Kind: BreakOptionKind.SoloWithGadget, Gadget: { } g })
            return $"POSSIBLE TO BREAK SOLO WITH {g.Name.ToUpperInvariant()}";
        return plan?.Result.Verdict switch
        {
            BreakVerdict.Yes => YesHeadline(plan!, labels),
            BreakVerdict.No => "LASERS CANNOT BREAK DEPOSIT",
            BreakVerdict.Unsure => "BREAK UNSURE: THE TWO CALCULATIONS DISAGREE",
            _ => "NO VERDICT YET",
        };
    }

    /// <summary>
    /// One way that breaks the rock, in words for the Scan card: "Breaks solo with the Front head", "Breaks solo with the Front head
    /// and Sabir", "Needs 2 lasers: Front + Port", "Needs all 3 lasers: Front + Port + Rear".
    /// </summary>
    public static string Describe(BreakOption option, IReadOnlyList<string> labels)
    {
        var seats = option.Seats.Select(i => labels[i]).ToList();
        var count = option.Seats.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return option.Kind switch
        {
            BreakOptionKind.Solo => $"Breaks solo with the {seats[0]} head",
            BreakOptionKind.SoloWithGadget => $"Breaks solo with the {seats[0]} head and {option.Gadget?.Name}",
            BreakOptionKind.Multiple => $"Needs {count} lasers: {string.Join(" + ", seats)}",
            _ => $"Needs all {count} lasers: {string.Join(" + ", seats)}",
        };
    }

    private static string PillSuffix(BreakPlan plan, IReadOnlyList<string> labels)
    {
        var seats = plan.Seats.Select(i => labels[i]).ToList();
        if (plan.Mode == BreakMode.Solo)
            return labels.Count > 1 ? " · " + seats[0].ToUpperInvariant() : "";
        if (seats.Count == labels.Count)
            return "";
        return seats.Count == 1 ? " · " + seats[0].ToUpperInvariant() : $" · {seats.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} HEADS";
    }

    private static string YesHeadline(BreakPlan plan, IReadOnlyList<string> labels)
    {
        var seats = plan.Seats.Select(i => labels[i].ToUpperInvariant()).ToList();
        if (plan.Mode == BreakMode.Solo)
            return labels.Count > 1 ? $"CAN BREAK SOLO · {seats[0]} HEAD" : "LASERS CAN BREAK DEPOSIT";
        if (seats.Count == labels.Count)
            return "LASERS CAN BREAK DEPOSIT";
        var count = seats.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{count} {(seats.Count == 1 ? "LASER" : "LASERS")} REQUIRED · {string.Join(" + ", seats)}";
    }
}
