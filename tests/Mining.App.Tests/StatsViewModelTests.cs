using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.App.Tests;

public class StatsViewModelTests
{
    private readonly Settings _settings = new();

    private MainViewModel Vm() => new(() => _settings, _ => { }, OreCatalog.Default);

    [Fact]
    public void The_stats_card_lists_the_counts_in_plain_numbers()
    {
        var c = new StatsCounters
        {
            RocksScanned = 1234, RocksCanBreak = 1000, RocksCannotBreak = 200, RocksBreakUnsure = 34, Sessions = 7, SessionMinutes = 135,
            RefineryOrdersAdded = 3, RefineryOrdersCompleted = 2,
        };
        c.PingsByState["match"] = 40;
        c.PingsByState["unclear"] = 2;
        c.ScansPerOre["Gold"] = 5;
        c.ScansPerOre["Quantainium"] = 9;
        c.ScansPerOre["Iron"] = 1;

        var lines = MainViewModel.StatLines(c).ToDictionary(l => l.Label, l => l.Value);

        Assert.Equal("1,234", lines["Rocks scanned"]);
        Assert.Equal("1,000", lines["Your loadout can break"]);
        Assert.Equal("200", lines["Your loadout cannot break"]);
        Assert.Equal("34", lines["Break unsure"]);
        Assert.Equal("42", lines["Pings read"]);
        Assert.Equal("7", lines["Sessions"]);
        Assert.Equal("2 h 15 min", lines["Time with the app open"]);
        Assert.Equal("3", lines["Refinery orders added"]);
        Assert.Equal("2", lines["Refinery orders completed"]);
        Assert.Equal("Quantainium 9, Gold 5, Iron 1", lines["Most scanned ores"]);
        Assert.DoesNotContain(lines.Keys, k => k.Contains("broken", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void With_no_stats_yet_the_card_shows_zeros()
    {
        var vm = Vm();
        var lines = vm.YourStats.ToDictionary(l => l.Label, l => l.Value);
        Assert.Equal("0", lines["Rocks scanned"]);
        Assert.Equal("None yet", lines["Most scanned ores"]);
    }

    [Fact]
    public void The_card_follows_the_stats_it_is_given()
    {
        using var dir = new TempDir();
        var stats = MiningStats.Load(Path.Combine(dir.Path, "stats.json"), OreCatalog.Default);
        stats.StartSession(DateTime.UtcNow);
        var vm = Vm();
        vm.Stats = stats;
        Assert.Equal("1", vm.YourStats.Single(l => l.Label == "Sessions").Value);
    }

    [Fact]
    public void The_stats_file_lives_in_the_app_folder()
    {
        Assert.Equal(Path.Combine(@"C:\x", "stats.json"), new AppPaths(@"C:\x").Stats);
    }
}
