using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.App.Tests;

public class StatsFeaturesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "features-" + Guid.NewGuid().ToString("N"));

    public StatsFeaturesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private (MainViewModel Vm, MiningStats Stats) Make(bool sharing)
    {
        var settings = new Settings { ShareStats = sharing, ShareStatsConsentVersion = StatsPolicy.ConsentVersion };
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var stats = MiningStats.Load(Path.Combine(_dir, "stats.json"), OreCatalog.Default);
        vm.Stats = stats; // switches sharing on or off from the settings
        return (vm, stats);
    }

    [Fact]
    public void Changing_a_setting_counts_its_name_once_and_never_its_value()
    {
        var (vm, stats) = Make(sharing: true);
        vm.ScanIncludesHead = true;

        var counts = stats.Share!.Pending.SettingsChanged;
        Assert.Equal(1, counts["ScanIncludesHead"]);
        Assert.Single(counts);
    }

    [Fact]
    public void Setting_a_value_to_what_it_already_is_counts_nothing()
    {
        var (vm, stats) = Make(sharing: true);
        vm.ScanIncludesHead = false; // already false
        Assert.Empty(stats.Share!.Pending.SettingsChanged);
    }

    [Fact]
    public void Nothing_is_counted_while_sharing_is_off()
    {
        var (vm, stats) = Make(sharing: false);
        vm.ScanIncludesHead = true;
        Assert.Null(stats.Share);
    }
}
