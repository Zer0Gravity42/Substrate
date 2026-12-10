using System.Windows;
using Mining.Core.Career;
using Mining.Core.Refining;

namespace Mining.App.ViewModels;

/// <summary>
/// One achievement badge in the career panel: hidden ones show no name or ask until earned. <see cref="Concealed"/> marks a
/// hidden one not earned yet, whose detail never gives away its ask or its XP.
/// </summary>
public sealed record CareerAchievementRow(string Code, string Name, string Ask, bool Earned, string XpText, string ProgressText, bool Concealed = false)
{
    /// <summary>The line shown under the badges while one is hovered or focused.</summary>
    public string Detail => Concealed
        ? Ask
        : string.Join(" · ", new[] { Earned ? Ask : Ask + ", not yet", ProgressText, XpText }.Where(part => part.Length > 0));
}

/// <summary>One group of achievements in the career panel: its name, how many are earned, its badges and its drawn icon (24 x 24 path data).</summary>
public sealed record CareerGroupRow(string Name, string CountText, IReadOnlyList<CareerAchievementRow> Rows, string Icon);

/// <summary>One step of the rank ladder: reached once the player is at or past it, and the current one is the player's rank.</summary>
public sealed record CareerLadderStep(string Title, bool Reached, bool Current);

/// <summary>One line of the latest-XP list: a finished refinery order, the XP it paid, and the rarest ore in it (a rarity name).</summary>
public sealed record CareerLogRow(string Text, string XpText, string Rarity, bool Typed);

/// <summary>The player's mining career: rank, XP and achievements, worked out from the refinery ledger and the career counts.</summary>
public sealed partial class MainViewModel
{
    private CareerTracker? _careerTracker;
    private List<IReadOnlyList<LedgerEntry>>? _careerOrders;
    private IReadOnlyList<CareerGroupRow>? _careerGroups;
    private IReadOnlyList<CareerLogRow>? _careerLog;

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

    /// <summary>An achievement was earned while the career panel was shut (the pip's dot).</summary>
    public bool CareerHasNew { get; private set; }

    /// <summary>The career panel is pulled up over the page.</summary>
    public bool CareerPanelOpen { get; private set; }

    /// <summary>Opens the career panel, or shuts it if it is open. Opening it clears the pip's dot.</summary>
    public void ToggleCareerPanel()
    {
        if (CareerPanelOpen)
        {
            CloseCareerPanel();
            return;
        }
        CareerPanelOpen = true;
        Raise(nameof(CareerPanelOpen));
        CareerOpened();
    }

    /// <summary>Shuts the career panel.</summary>
    public void CloseCareerPanel()
    {
        if (!CareerPanelOpen) return;
        CareerPanelOpen = false;
        Raise(nameof(CareerPanelOpen));
    }

    /// <summary>Works the career out again from the ledger and the counts (UI thread). Achievements reached now are recorded.</summary>
    public void RefreshCareer()
    {
        Career = _careerTracker?.Snapshot(RefineryLedger.Entries, DateTime.UtcNow);
        _careerOrders = null;
        _careerGroups = null;
        _careerLog = null;
        // With the panel open the player sees a new badge appear, so there is nothing for the dot to point at.
        if (Career is { NewlyEarned.Count: > 0 } && !CareerPanelOpen) CareerHasNew = true;
        Raise(nameof(Career), nameof(CareerHasNew), nameof(CareerRankText), nameof(CareerRankNumber), nameof(CareerRankLine), nameof(CareerXpText),
            nameof(CareerXpTotalText), nameof(CareerNextText), nameof(CareerBarFraction), nameof(CareerLadder), nameof(CareerOrdersValue),
            nameof(CareerOrdersLabel), nameof(CareerScuValue), nameof(CareerPingsValue), nameof(CareerRocksValue), nameof(CareerEarnedText), nameof(CareerRefineryWidth),
            nameof(CareerScanWidth), nameof(CareerRefineryLegend), nameof(CareerScanLegend), nameof(CareerLog), nameof(CareerGroups));
    }

    /// <summary>The player has seen the career: the pip's dot goes.</summary>
    public void CareerOpened()
    {
        CareerHasNew = false;
        Raise(nameof(CareerHasNew));
    }

    private long CareerTotalXp => Career?.Xp ?? 0;

    public string CareerRankText => Career?.RankTitle ?? CareerRules.Ranks[0].Title;

    /// <summary>The rank number, shown in the pip's circle until a Discord picture can stand there.</summary>
    public string CareerRankNumber => (Career?.Rank ?? 1).ToString(Inv);

    public string CareerRankLine => $"Rank {(Career?.Rank ?? 1).ToString(Inv)} of {CareerRules.Ranks.Count.ToString(Inv)}";

    /// <summary>XP over the next rank's start, for the pip ("218 / 250 XP").</summary>
    public string CareerXpText => Career is { NextXpFrom: { } next }
        ? $"{CareerTotalXp.ToString("N0", Inv)} / {next.ToString("N0", Inv)} XP"
        : Career is null ? $"0 / {CareerRules.Ranks[1].XpFrom.ToString("N0", Inv)} XP" : $"{CareerTotalXp.ToString("N0", Inv)} XP, top rank";

    /// <summary>The total XP alone, under the panel's rank bar.</summary>
    public string CareerXpTotalText => $"{CareerTotalXp.ToString("N0", Inv)} XP";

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

    /// <summary>One step per rank, in order, for the ladder strip under the rank name.</summary>
    public IReadOnlyList<CareerLadderStep> CareerLadder
    {
        get
        {
            var rank = Career?.Rank ?? 1;
            return CareerRules.Ranks.Select(r => new CareerLadderStep(r.Title, r.Number <= rank, r.Number == rank)).ToList();
        }
    }

    // The ledger's finished orders, grouped once per refresh.
    private List<IReadOnlyList<LedgerEntry>> CareerOrders => _careerOrders ??= CareerXp.Orders(RefineryLedger.Entries).ToList();

    public string CareerOrdersValue => CareerOrders.Count.ToString("N0", Inv);

    /// <summary>"Orders finished", with how many were typed in when any were.</summary>
    public string CareerOrdersLabel
    {
        get
        {
            var typed = CareerOrders.Count(o => o.Any(e => e.Typed));
            return typed > 0 ? $"Orders finished ({typed.ToString("N0", Inv)} typed)" : "Orders finished";
        }
    }

    /// <summary>SCU refined, with one decimal when there is one (a 10.5 SCU order reads 10.5).</summary>
    public string CareerScuValue => CareerOrders.Sum(CareerXp.OrderScu).ToString("#,##0.#", Inv);

    /// <summary>The distinct pings (clusters) the career has counted: the same ping seen again in its window is one.</summary>
    public string CareerPingsValue => (Career?.Progress.GetValueOrDefault(Metric.DistinctClusters) ?? 0).ToString("N0", Inv);

    public string CareerRocksValue => (Career?.Progress.GetValueOrDefault(Metric.Rocks) ?? 0).ToString("N0", Inv);

    public string CareerEarnedText => $"{(Career?.Earned.Count ?? 0).ToString(Inv)} / {CareerRules.Achievements.Count.ToString(Inv)}";

    /// <summary>The refinery side of the XP split bar, as a star width so the two sides share the bar by their XP.</summary>
    public GridLength CareerRefineryWidth => new(Career?.RefineryXp ?? 0, GridUnitType.Star);

    /// <summary>The scanning side of the XP split bar.</summary>
    public GridLength CareerScanWidth => new(Career?.SurveyXp ?? 0, GridUnitType.Star);

    public string CareerRefineryLegend => $"Refinery {(Career?.RefineryXp ?? 0).ToString("N0", Inv)}";

    public string CareerScanLegend => $"Scanning {(Career?.SurveyXp ?? 0).ToString("N0", Inv)}";

    /// <summary>The latest finished refinery orders, newest first, with the XP each paid.</summary>
    public IReadOnlyList<CareerLogRow> CareerLog => _careerLog ??= CareerOrders.TakeLast(5).Reverse().Select(order =>
    {
        var materials = order.Select(e => e.Material).Distinct().ToList();
        var name = materials.Count <= 2 ? string.Join(", ", materials) : $"{materials[0]} and {(materials.Count - 1).ToString(Inv)} more";
        var scu = CareerXp.OrderScu(order);
        var rarest = materials.Select(CareerRules.RarityOf).Max();
        return new CareerLogRow($"Refined {scu.ToString(scu % 1 == 0 ? "N0" : "0.#", Inv)} SCU {name}",
            "+" + CareerXp.OrderXp(order).ToString("N0", Inv), rarest.ToString(), order.Any(e => e.Typed));
    }).ToList();

    // Each group's picture, drawn on a 24 x 24 grid and stroked (the same pictures the approved mock-up used).
    private static readonly Dictionary<string, string> GroupIcons = new(StringComparer.Ordinal)
    {
        ["Prospecting"] = "M10 12A2 2 0 1 1 14 12A2 2 0 1 1 10 12ZM7.5 7.5A6.4 6.4 0 0 0 7.5 16.5M16.5 7.5A6.4 6.4 0 0 1 16.5 16.5M4.5 4.5A10.6 10.6 0 0 0 4.5 19.5M19.5 4.5A10.6 10.6 0 0 1 19.5 19.5",
        ["Up close"] = "M4.5 10.5A6 6 0 1 1 16.5 10.5A6 6 0 1 1 4.5 10.5ZM15 15L20 20",
        ["Nights"] = "M20 14.5A8 8 0 0 1 9.5 4A8 8 0 1 0 20 14.5Z",
        ["Refinery"] = "M4 20V10L9 13V10L14 13V7H20V20ZM8 20V17M13 20V17",
        ["Quality"] = "M12 3L19 9L12 21L5 9ZM5 9H19M9.5 9L12 21M14.5 9L12 21",
        ["Hidden"] = "M9.5 9A2.5 2.5 0 1 1 13.1 11.2C12.3 11.7 12 12.2 12 13M12 16.6L12 17.4",
    };

    /// <summary>The achievements by group, in the design's order.</summary>
    public IReadOnlyList<CareerGroupRow> CareerGroups => _careerGroups ??= BuildCareerGroups();

    private IReadOnlyList<CareerGroupRow> BuildCareerGroups()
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
                    got ? "Earned" : hide ? "" : $"{Math.Min(value, a.Threshold).ToString("N0", Inv)} / {a.Threshold.ToString("N0", Inv)}", hide);
            }).ToList();
            return new CareerGroupRow(g.Key, $"{rows.Count(r => r.Earned).ToString(Inv)} / {rows.Count.ToString(Inv)}", rows,
                GroupIcons.GetValueOrDefault(g.Key, ""));
        }).ToList();
    }
}
