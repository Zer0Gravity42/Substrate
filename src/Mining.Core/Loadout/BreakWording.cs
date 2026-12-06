namespace Mining.Core.Loadout;

/// <summary>
/// The words the overlay pill and the Scan headline show for a break plan. Pure, so the wording is checked without a window.
/// <paramref name="labels"/> are the seat labels from <see cref="RockRig.SeatLabels"/>, one per head.
/// </summary>
public static class BreakWording
{
    /// <summary>The overlay pill: CAN BREAK, CANNOT BREAK or UNSURE, with the seat or the head count when only some heads are needed.</summary>
    public static string Pill(BreakPlan plan, IReadOnlyList<string> labels) => plan.Result.Verdict switch
    {
        BreakVerdict.Yes => "CAN BREAK" + PillSuffix(plan, labels),
        BreakVerdict.No => "CANNOT BREAK",
        _ => "UNSURE",
    };

    /// <summary>The Scan headline: which lasers break the deposit, or that they cannot. Null plan = no verdict yet.</summary>
    public static string Headline(BreakPlan? plan, IReadOnlyList<string> labels) => plan?.Result.Verdict switch
    {
        BreakVerdict.Yes => YesHeadline(plan!, labels),
        BreakVerdict.No => "LASERS CANNOT BREAK DEPOSIT",
        BreakVerdict.Unsure => "BREAK UNSURE: THE TWO MODELS DISAGREE",
        _ => "NO VERDICT YET",
    };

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
