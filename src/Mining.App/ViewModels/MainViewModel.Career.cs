using Mining.Core.Career;

namespace Mining.App.ViewModels;

/// <summary>One achievement on the Career page: hidden ones show no name or ask until earned.</summary>
public sealed record CareerAchievementRow(string Code, string Name, string Ask, bool Earned, string XpText, string ProgressText);

/// <summary>One group of achievements on the Career page, with how many of it are earned.</summary>
public sealed record CareerGroupRow(string Name, string CountText, IReadOnlyList<CareerAchievementRow> Rows);

/// <summary>The player's mining career: rank, XP and achievements, worked out from the refinery ledger and the career counts.</summary>
public sealed partial class MainViewModel
{
    private CareerTracker? _careerTracker;

    /// <summary>The career's tracker; set by the host (null in tests that do not need it). Setting it works the career out.</summary>
    public CareerTracker? CareerTracker
    {
        get => _careerTracker;
        set
        {
            _careerTracker = value;
            RefreshCareer();
        }
    }

    /// <summary>Where the career stands now, or null with no tracker.</summary>
    public CareerSnapshot? Career { get; private set; }

    /// <summary>An achievement was earned since the player last opened the Career page (the pip's dot).</summary>
    public bool CareerHasNew { get; private set; }

    /// <summary>Works the career out again from the ledger and the counts (UI thread). Achievements reached now are recorded.</summary>
    public void RefreshCareer()
    {
        Career = _careerTracker?.Snapshot(RefineryLedger.Entries, DateTime.UtcNow);
        if (Career is { NewlyEarned.Count: > 0 }) CareerHasNew = true;
        Raise(nameof(Career), nameof(CareerHasNew), nameof(CareerRankText), nameof(CareerRankNumber), nameof(CareerRankLine), nameof(CareerXpText),
            nameof(CareerNextText), nameof(CareerBarFraction), nameof(CareerSplitText), nameof(CareerOrdersText),
            nameof(CareerEarnedText), nameof(CareerGroups));
    }

    /// <summary>The player opened the Career page: the pip's dot goes.</summary>
    public void CareerOpened()
    {
        CareerHasNew = false;
        Raise(nameof(CareerHasNew));
    }

    private long CareerXp => Career?.Xp ?? 0;

    public string CareerRankText => Career?.RankTitle ?? CareerRules.Ranks[0].Title;

    /// <summary>The rank number, shown in the pip's circle until a Discord picture can stand there.</summary>
    public string CareerRankNumber => (Career?.Rank ?? 1).ToString(Inv);

    public string CareerRankLine => $"Rank {(Career?.Rank ?? 1).ToString(Inv)} of {CareerRules.Ranks.Count.ToString(Inv)}";

    public string CareerXpText => Career is { NextXpFrom: { } next }
        ? $"{CareerXp.ToString("N0", Inv)} / {next.ToString("N0", Inv)} XP"
        : Career is null ? $"0 / {CareerRules.Ranks[1].XpFrom.ToString("N0", Inv)} XP" : $"{CareerXp.ToString("N0", Inv)} XP, top rank";

    public string CareerNextText => Career switch
    {
        null => $"Next: {CareerRules.Ranks[1].Title} at {CareerRules.Ranks[1].XpFrom.ToString("N0", Inv)} XP",
        { NextTitle: { } title, NextXpFrom: { } at } => $"Next: {title} at {at.ToString("N0", Inv)} XP",
        _ => "Top rank reached",
    };

    /// <summary>How far through the current rank, 0 to 1 (1 at the top rank).</summary>
    public double CareerBarFraction => Career switch
    {
        null => 0,
        { NextXpFrom: { } next } c => Math.Clamp((double)(c.Xp - c.RankXpFrom) / Math.Max(1, next - c.RankXpFrom), 0, 1),
        _ => 1,
    };

    public string CareerSplitText =>
        $"Refining {(Career?.RefineryXp ?? 0).ToString("N0", Inv)} XP, scanning {(Career?.SurveyXp ?? 0).ToString("N0", Inv)} XP";

    /// <summary>Finished refinery orders in the ledger, and how many of them were typed in.</summary>
    public string CareerOrdersText
    {
        get
        {
            var orders = Mining.Core.Career.CareerXp.Orders(RefineryLedger.Entries).ToList();
            var typed = orders.Count(o => o.Any(e => e.Typed));
            var text = orders.Count == 1 ? "1 order" : $"{orders.Count.ToString("N0", Inv)} orders";
            return typed > 0 ? $"{text}, {typed.ToString("N0", Inv)} typed" : text;
        }
    }

    public string CareerEarnedText => $"{(Career?.Earned.Count ?? 0).ToString(Inv)} / {CareerRules.Achievements.Count.ToString(Inv)}";

    /// <summary>The achievements by group, in the design's order.</summary>
    public IReadOnlyList<CareerGroupRow> CareerGroups
    {
        get
        {
            var earned = Career?.Earned.ToHashSet(StringComparer.Ordinal) ?? [];
            return CareerRules.Achievements.GroupBy(a => a.Group).Select(g =>
            {
                var rows = g.Select(a =>
                {
                    var got = earned.Contains(a.Code);
                    var value = Career?.Progress.GetValueOrDefault(a.Metric) ?? 0;
                    var hide = a.Hidden && !got;
                    return new CareerAchievementRow(a.Code, hide ? "Hidden" : a.Name,
                        hide ? "Keep mining to find it." : a.Optional ? a.Ask + " (optional)" : a.Ask,
                        got, $"+{a.Xp.ToString("N0", Inv)} XP",
                        got ? "Earned" : hide ? "" : $"{Math.Min(value, a.Threshold).ToString("N0", Inv)} / {a.Threshold.ToString("N0", Inv)}");
                }).ToList();
                return new CareerGroupRow(g.Key, $"{rows.Count(r => r.Earned).ToString(Inv)} / {rows.Count.ToString(Inv)}", rows);
            }).ToList();
        }
    }
}
