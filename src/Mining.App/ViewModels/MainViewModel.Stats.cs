using Mining.Core.Stats;

namespace Mining.App.ViewModels;

/// <summary>One line of the "Your stats" card: what is counted and the number.</summary>
public sealed record StatLine(string Label, string Value);

/// <summary>The "Your stats" card on the Settings page: the player's own counts, read-only, kept on this PC.</summary>
public sealed partial class MainViewModel
{
    private MiningStats? _stats;

    /// <summary>The app's stats; set by the host (null in replay and in tests that do not need it).</summary>
    public MiningStats? Stats
    {
        get => _stats;
        set
        {
            _stats = value;
            _stats?.SetSharing(ShareStats); // nothing is kept for sharing unless the player agreed
            RefreshYourStats();
        }
    }

    public IReadOnlyList<StatLine> YourStats => StatLines(_stats?.Lifetime ?? new StatsCounters());

    /// <summary>Redraws the card (UI thread); the host calls it when the counts change.</summary>
    public void RefreshYourStats() => Raise(nameof(YourStats), nameof(StatsNoticeVisible));

    public static IReadOnlyList<StatLine> StatLines(StatsCounters c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var ores = (c.ScansPerOre ?? []).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(5)
            .Select(p => $"{p.Key} {p.Value.ToString("N0", Inv)}").ToList();
        var minutes = c.SessionMinutes;
        return
        [
            new("Rocks scanned", N(c.RocksScanned)),
            new("Your loadout can break", N(c.RocksCanBreak)),
            new("Your loadout cannot break", N(c.RocksCannotBreak)),
            new("Break unsure", N(c.RocksBreakUnsure)),
            new("Pings read", N((c.PingsByState ?? []).Values.Sum())),
            new("Sessions", N(c.Sessions)),
            new("Time with the app open", minutes >= 60 ? $"{(minutes / 60).ToString("N0", Inv)} h {(minutes % 60).ToString(Inv)} min" : $"{minutes.ToString(Inv)} min"),
            new("Refinery orders added", N(c.RefineryOrdersAdded)),
            new("Refinery orders completed", N(c.RefineryOrdersCompleted)),
            new("Most scanned ores", ores.Count == 0 ? "None yet" : string.Join(", ", ores)),
        ];
    }

    private static string N(int n) => n.ToString("N0", Inv);
}
