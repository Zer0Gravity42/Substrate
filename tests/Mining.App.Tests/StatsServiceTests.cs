using System.Text.Json;
using Mining.App.Services;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;
using Mining.Core.Training;

namespace Mining.App.Tests;

public class StatsServiceTests : IDisposable
{
    private const string Id = "0123456789abcdef0123456789abcdef";
    private readonly TempDir _dir = new();
    private readonly Settings _settings = new() { ShareStats = true, ShareStatsConsentVersion = StatsPolicy.ConsentVersion, StatsInstallId = Id };
    private DateTime _now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => _dir.Dispose();

    private sealed class FakeTransport : IStatsTransport
    {
        public Queue<UploadOutcome> Answers { get; } = new();
        public List<string> Sent { get; } = [];

        public Task<UploadResult> PostAsync(string json, CancellationToken cancel)
        {
            Sent.Add(json);
            var outcome = Answers.Count > 0 ? Answers.Dequeue() : UploadOutcome.Accepted;
            return Task.FromResult(new UploadResult(outcome, outcome.ToString()));
        }
    }

    private string Outbox => Path.Combine(_dir.Path, "stats-outbox");

    private (StatsService Service, MiningStats Stats, FakeTransport Transport) Make()
    {
        var stats = MiningStats.Load(Path.Combine(_dir.Path, "stats.json"), OreCatalog.Default);
        stats.SetSharing(_settings.ShareStats);
        var transport = new FakeTransport();
        var service = new StatsService(() => _settings, stats, Outbox, transport,
            s => StatsEnvironment.From(s, "1.0.0", "10.0.26300", 1, 1.0), () => _now);
        return (service, stats, transport);
    }

    [Fact]
    public async Task Nothing_is_sent_after_an_upgrade_until_the_new_notice_was_shown()
    {
        _settings.ShareStatsConsentVersion = 1; // the player agreed to the old text; the new notice has not been shown yet
        var (service, stats, transport) = Make();
        stats.RefineryOrderAdded();

        await service.PassAsync(default);

        Assert.Empty(transport.Sent);
        Assert.Empty(new StatsOutbox(Outbox).Pending());
        Assert.False(service.Status.StartsWith("Sent", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_summary_goes_at_most_once_an_hour_and_only_when_something_is_new()
    {
        var (service, stats, transport) = Make();
        await service.PassAsync(default);
        Assert.Empty(transport.Sent); // nothing gathered yet
        Assert.Equal("Nothing new to send", service.Status);

        stats.RefineryOrderAdded();
        await service.PassAsync(default);
        var first = Assert.Single(transport.Sent);
        Assert.Equal(Id, JsonDocument.Parse(first).RootElement.GetProperty("installId").GetString());
        Assert.StartsWith("Sent a summary at ", service.Status, StringComparison.Ordinal);

        stats.RefineryOrderAdded();
        _now = _now.AddMinutes(59);
        await service.PassAsync(default);
        Assert.Single(transport.Sent);

        _now = _now.AddMinutes(1);
        await service.PassAsync(default);
        Assert.Equal(2, transport.Sent.Count);
        Assert.Empty(new StatsOutbox(Outbox).Pending());
    }

    [Fact]
    public async Task A_start_after_days_away_sends_what_waited_at_once()
    {
        var (service, stats, transport) = Make();
        stats.RefineryOrderAdded();
        await service.PassAsync(default); // sent
        stats.RefineryOrderAdded();       // gathered, then the app was closed hard (no close send)
        stats.SaveIfChanged();            // the app saves stats.json now and then

        var (later, _, laterTransport) = Make(); // the next start, three days on
        _now = _now.AddDays(3);
        await later.PassAsync(default);

        Assert.Single(transport.Sent);
        Assert.Single(laterTransport.Sent);
    }

    [Fact]
    public async Task Closing_sends_what_is_new_without_waiting_for_the_hour()
    {
        var (service, stats, transport) = Make();
        stats.RefineryOrderAdded();
        await service.PassAsync(default);
        Assert.Single(transport.Sent);

        stats.RefineryOrderCompleted();
        _now = _now.AddMinutes(5);
        await service.CloseAsync(default);

        Assert.Equal(2, transport.Sent.Count);
        Assert.Empty(new StatsOutbox(Outbox).Pending());
    }

    [Fact]
    public async Task Closing_with_nothing_new_sends_nothing()
    {
        var (service, stats, transport) = Make();
        stats.RefineryOrderAdded();
        await service.PassAsync(default);

        await service.CloseAsync(default);

        Assert.Single(transport.Sent);
    }

    [Fact]
    public async Task Closing_with_sharing_off_sends_nothing()
    {
        _settings.ShareStats = false;
        var (service, stats, transport) = Make();
        stats.RefineryOrderAdded();

        await service.CloseAsync(default);

        Assert.Empty(transport.Sent);
    }

    private sealed class HangingTransport : IStatsTransport
    {
        public async Task<UploadResult> PostAsync(string json, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return new UploadResult(UploadOutcome.Accepted, "");
        }
    }

    [Fact]
    public void A_close_with_no_answer_gives_up_quickly_and_leaves_the_summary_for_the_next_start()
    {
        var stats = MiningStats.Load(Path.Combine(_dir.Path, "stats.json"), OreCatalog.Default);
        stats.SetSharing(true);
        var service = new StatsService(() => _settings, stats, Outbox, new HangingTransport(),
            s => StatsEnvironment.From(s, "1.0.0", "10.0.26300", 1, 1.0), () => _now);
        stats.RefineryOrderAdded();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        service.FlushOnClose(TimeSpan.FromMilliseconds(300));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"close took {clock.Elapsed}");
        Assert.Single(new StatsOutbox(Outbox).Pending());
    }

    [Fact]
    public async Task A_summary_that_did_not_go_waits_and_goes_after_the_backoff()
    {
        var (service, stats, transport) = Make();
        transport.Answers.Enqueue(UploadOutcome.Retry);
        stats.RefineryOrderAdded();

        await service.PassAsync(default);
        Assert.Single(new StatsOutbox(Outbox).Pending());
        Assert.Equal("No answer from the server. Trying again later.", service.Status);

        await service.PassAsync(default); // still backing off
        Assert.Single(transport.Sent);

        _now = _now.AddMinutes(10);
        await service.PassAsync(default);
        Assert.Equal(2, transport.Sent.Count);
        Assert.Equal(transport.Sent[0], transport.Sent[1]); // the same summary, not a new one
        Assert.Empty(new StatsOutbox(Outbox).Pending());
    }

    [Fact]
    public async Task With_sharing_off_nothing_is_sent_and_waiting_summaries_are_deleted()
    {
        var (service, stats, transport) = Make();
        transport.Answers.Enqueue(UploadOutcome.Retry);
        stats.RefineryOrderAdded();
        await service.PassAsync(default);
        Assert.Single(new StatsOutbox(Outbox).Pending());

        _settings.ShareStats = false;
        _now = _now.AddHours(2);
        await service.PassAsync(default);

        Assert.Single(transport.Sent);
        Assert.False(Directory.Exists(Outbox));
        Assert.Equal("Off", service.Status);
    }

    [Fact]
    public async Task Sharing_on_without_the_current_consent_sends_nothing()
    {
        _settings.ShareStatsConsentVersion = 0;
        var (service, stats, transport) = Make();
        stats.SetSharing(true);
        stats.RefineryOrderAdded();
        await service.PassAsync(default);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task A_pause_keeps_the_summary_and_says_so()
    {
        var (service, stats, transport) = Make();
        transport.Answers.Enqueue(UploadOutcome.Paused);
        stats.RefineryOrderAdded();
        await service.PassAsync(default);
        Assert.Single(new StatsOutbox(Outbox).Pending());
        Assert.Equal("The developer paused stats sharing. Your summary waits on this PC.", service.Status);
    }
}
