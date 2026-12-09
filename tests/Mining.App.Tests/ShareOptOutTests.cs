using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.App.Tests;

public class ShareOptOutTests : IDisposable
{
    private readonly Settings _settings = new();
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private MiningStats NewStats() => MiningStats.Load(Path.Combine(_dir.Path, "stats.json"), OreCatalog.Default);

    private MainViewModel Vm(MiningStats? stats = null) => new(() => _settings, _ => { }, OreCatalog.Default) { Stats = stats };

    [Fact]
    public void A_new_player_gets_the_notice_and_sharing_starts_on()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        Assert.False(vm.ShareStats);          // nothing is kept or sent before the notice is shown
        Assert.Null(stats.Share);
        Assert.False(vm.StatsNoticeVisible);

        vm.ShowStatsNoticeIfNeeded();

        Assert.True(vm.ShareStats);
        Assert.True(vm.StatsNoticeVisible);
        Assert.Equal(StatsPolicy.ConsentVersion, _settings.ShareStatsConsentVersion);
        Assert.Matches("^[0-9a-f]{32}$", _settings.StatsInstallId!);
        Assert.NotNull(stats.Share);
    }

    [Fact]
    public void The_banner_is_shown_once_per_consent_version()
    {
        var vm = Vm(NewStats());
        vm.ShowStatsNoticeIfNeeded();
        vm.StatsBannerOkCommand.Execute(null);
        Assert.False(vm.StatsNoticeVisible);

        vm.ShowStatsNoticeIfNeeded();         // the window is shown again
        Assert.False(vm.StatsNoticeVisible);
        Assert.True(vm.ShareStats);
    }

    [Fact]
    public void Turning_off_from_the_banner_stays_off_clears_what_was_kept_and_tells_the_host()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        var off = 0;
        vm.ShareStatsSwitchedOff += () => off++;
        vm.ShowStatsNoticeIfNeeded();

        vm.StatsBannerOffCommand.Execute(null);

        Assert.False(vm.ShareStats);
        Assert.False(vm.StatsNoticeVisible);
        Assert.Equal(1, off);
        Assert.Null(stats.Share);

        vm.ShowStatsNoticeIfNeeded();
        Assert.False(vm.ShareStats);          // not asked again, not switched back on
        Assert.False(vm.StatsNoticeVisible);
    }

    [Fact]
    public void A_player_who_chose_never_stays_off_and_sees_no_banner()
    {
        _settings.StatsNoticeAtRocks = -1;
        var stats = NewStats();
        var vm = Vm(stats);

        vm.ShowStatsNoticeIfNeeded();

        Assert.False(vm.ShareStats);
        Assert.False(vm.StatsNoticeVisible);
        Assert.Null(stats.Share);
        Assert.Null(_settings.StatsInstallId);
    }

    [Fact]
    public void A_player_on_under_consent_1_gets_the_banner_and_stays_on_after_it()
    {
        _settings.ShareStats = true;
        _settings.ShareStatsConsentVersion = 1;
        _settings.StatsNoticeAtRocks = -1;
        _settings.StatsInstallId = "0123456789abcdef0123456789abcdef";
        var stats = NewStats();
        var vm = Vm(stats);
        Assert.False(vm.ShareStats);          // held back until the new notice was shown

        vm.ShowStatsNoticeIfNeeded();

        Assert.True(vm.ShareStats);
        Assert.True(vm.StatsNoticeVisible);
        Assert.Equal("0123456789abcdef0123456789abcdef", _settings.StatsInstallId); // the same random ID
    }

    [Fact]
    public void Switching_it_back_on_in_Settings_after_turning_it_off_needs_no_second_dialog()
    {
        var vm = Vm(NewStats());
        var asked = 0;
        vm.ShareConsentRequested += () => asked++;
        vm.ShowStatsNoticeIfNeeded();
        vm.StatsBannerOffCommand.Execute(null);

        vm.ShareStats = true;

        Assert.Equal(0, asked);
        Assert.True(vm.ShareStats);
    }

    [Fact]
    public void Show_what_would_be_sent_and_New_ID_still_work()
    {
        var vm = Vm(NewStats());
        vm.ShowStatsNoticeIfNeeded();
        string? shown = null;
        vm.StatsPreviewRequested += (_, json) => shown = json;
        vm.ShowStatsPreviewCommand.Execute(null);
        Assert.Contains("\"schema\": 2", shown, StringComparison.Ordinal);

        var before = _settings.StatsInstallId;
        vm.NewStatsIdCommand.Execute(null);
        Assert.NotEqual(before, _settings.StatsInstallId);
        Assert.Matches("^[0-9a-f]{32}$", _settings.StatsInstallId!);
    }
}
