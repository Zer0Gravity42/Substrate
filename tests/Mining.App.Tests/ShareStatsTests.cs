using System.Text.Json;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.App.Tests;

public class ShareStatsTests : IDisposable
{
    private readonly Settings _settings = new();
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private MiningStats NewStats() => MiningStats.Load(Path.Combine(_dir.Path, "stats.json"), OreCatalog.Default);

    private MainViewModel Vm(MiningStats? stats = null) => new(() => _settings, _ => { }, OreCatalog.Default) { Stats = stats };

    [Fact]
    public void Sharing_is_off_by_default_and_separate_from_sending_frames()
    {
        Assert.False(new Settings().ShareStats);
        Assert.Equal(0, new Settings().ShareStatsConsentVersion);
        var vm = Vm();
        vm.SendFrames = true; // asks for its own consent; says nothing about stats
        Assert.False(vm.ShareStats);
    }

    [Fact]
    public void Switching_on_asks_first_and_nothing_is_kept_until_the_player_agrees()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        var asked = 0;
        vm.ShareConsentRequested += () => asked++;

        vm.ShareStats = true;

        Assert.Equal(1, asked);
        Assert.False(vm.ShareStats);
        Assert.False(_settings.ShareStats);
        Assert.Null(_settings.StatsInstallId);
        Assert.Null(stats.Share);

        vm.AcceptShareConsent();

        Assert.True(vm.ShareStats);
        Assert.Equal(StatsPolicy.ConsentVersion, _settings.ShareStatsConsentVersion);
        Assert.Matches("^[0-9a-f]{32}$", _settings.StatsInstallId!);
        Assert.NotNull(stats.Share);
    }

    [Fact]
    public void Switching_off_drops_what_was_kept_and_tells_the_host()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        vm.AcceptShareConsent();
        var dropped = 0;
        vm.ShareStatsSwitchedOff += () => dropped++;

        vm.ShareStats = false;

        Assert.False(_settings.ShareStats);
        Assert.Null(stats.Share);
        Assert.Equal(1, dropped);
        // Back on: the consent stands, no second question.
        var asked = 0;
        vm.ShareConsentRequested += () => asked++;
        vm.ShareStats = true;
        Assert.Equal(0, asked);
        Assert.True(_settings.ShareStats);
    }

    [Fact]
    public void A_new_random_id_replaces_the_old_one()
    {
        var vm = Vm(NewStats());
        vm.AcceptShareConsent();
        var first = _settings.StatsInstallId;
        vm.NewStatsIdCommand.Execute(null);
        Assert.Matches("^[0-9a-f]{32}$", _settings.StatsInstallId!);
        Assert.NotEqual(first, _settings.StatsInstallId);
        Assert.Contains(_settings.StatsInstallId![..8], vm.StatsIdLine);
    }

    [Fact]
    public void The_preview_is_the_exact_summary_of_what_was_kept()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        vm.AcceptShareConsent();
        stats.RefineryOrderAdded();
        (string Intro, string Json)? shown = null;
        vm.StatsPreviewRequested += (intro, json) => shown = (intro, json);

        vm.ShowStatsPreviewCommand.Execute(null);

        Assert.NotNull(shown);
        using var doc = JsonDocument.Parse(shown.Value.Json);
        Assert.Equal(StatsSummary.SchemaVersion, doc.RootElement.GetProperty("schema").GetInt32());
        Assert.Equal(_settings.StatsInstallId, doc.RootElement.GetProperty("installId").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("refinery").GetProperty("added").GetInt32());
    }

    [Fact]
    public void The_notice_offers_sharing_once_after_twenty_rocks_and_can_be_put_off_or_refused()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        Assert.False(vm.StatsNoticeVisible);
        SetRocks(stats, 20);
        vm.RefreshYourStats();
        Assert.True(vm.StatsNoticeVisible);

        vm.StatsNoticeLaterCommand.Execute(null);
        Assert.False(vm.StatsNoticeVisible);
        Assert.Equal(120, _settings.StatsNoticeAtRocks);

        SetRocks(stats, 120);
        vm.RefreshYourStats();
        Assert.True(vm.StatsNoticeVisible);
        vm.StatsNoticeNeverCommand.Execute(null);
        Assert.False(vm.StatsNoticeVisible);
        Assert.Equal(-1, _settings.StatsNoticeAtRocks);
    }

    [Fact]
    public void Yes_on_the_notice_still_goes_through_the_consent()
    {
        var stats = NewStats();
        var vm = Vm(stats);
        SetRocks(stats, 25);
        var asked = 0;
        vm.ShareConsentRequested += () => asked++;
        vm.StatsNoticeYesCommand.Execute(null);
        Assert.Equal(1, asked);
        Assert.False(_settings.ShareStats);
        Assert.False(vm.StatsNoticeVisible);
    }

    private static void SetRocks(MiningStats stats, int rocks)
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var have = stats.Lifetime.RocksScanned;
        for (var i = have; i < rocks; i++)
        {
            var reading = new Mining.Core.Reading.PanelReading(default, 1000 + i, 10, 10, Mining.Core.Reading.Badge.Easy, default, 20,
                [new Mining.Core.Reading.CompositionRow(100, "GOLD (ORE)", 500, default)], 0.9);
            var summary = Mining.Core.Analysis.ScuCalculator.Summarise(reading, OreCatalog.Default);
            var panel = new Mining.Core.Pipeline.PanelView(reading, new Mining.Core.Reading.PanelValidation(true, null), summary, new string?[1]);
            var state = new Mining.Core.Pipeline.OverlayState(Mining.Core.Pipeline.EngineStatus.Active, null, [], panel,
                new Mining.Core.Health.HealthSnapshot(0, 0, 0, 0, 0, Mining.Core.Health.HealthLevel.Green), []);
            stats.Observe(state, new StatsContext(null, null, null, "argo", 86, 0, 0, "two", "solo", null), now.AddSeconds(i));
        }
    }
}
