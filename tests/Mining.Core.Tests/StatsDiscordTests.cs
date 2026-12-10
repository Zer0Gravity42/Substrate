using System.Text.Json;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class StatsDiscordTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
    private const string Id = "0123456789abcdef0123456789abcdef";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "stats-discord-" + Guid.NewGuid().ToString("N"));

    public StatsDiscordTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private MiningStats Sharing()
    {
        var stats = MiningStats.Load(Path.Combine(_dir, "stats.json"), OreCatalog.Default);
        stats.SetSharing(true);
        return stats;
    }

    private static JsonElement Summary(MiningStats stats, bool linked = false, bool presence = false)
    {
        var env = new StatsEnvironment("1.0.0", "10.0.26300", 2, 1.5, "graphite", "InGamePlusMarketWhenHigher", "solo") with
        {
            DiscordLinked = linked,
            DiscordPresence = presence,
        };
        using var doc = JsonDocument.Parse(StatsSummary.Build(stats.TakePending(T0)!, env, Id, T0));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void The_summary_says_whether_the_discord_link_and_the_profile_card_are_on()
    {
        var stats = Sharing();
        stats.SettingChanged("Theme"); // something to send

        var on = Summary(stats, linked: true, presence: true).GetProperty("discord");

        Assert.True(on.GetProperty("linked").GetBoolean());
        Assert.True(on.GetProperty("presence").GetBoolean());
    }

    [Fact]
    public void With_neither_on_both_flags_are_false_and_no_events_are_listed()
    {
        var stats = Sharing();
        stats.SettingChanged("Theme");

        var d = Summary(stats).GetProperty("discord");

        Assert.False(d.GetProperty("linked").GetBoolean());
        Assert.False(d.GetProperty("presence").GetBoolean());
        Assert.Empty(d.GetProperty("events").EnumerateObject());
    }

    [Fact]
    public void Account_events_are_counted_by_name()
    {
        var stats = Sharing();
        stats.AccountEvent("signIn");
        stats.AccountEvent("saveOk");
        stats.AccountEvent("saveOk");
        stats.AccountEvent("saveFailed");

        var events = Summary(stats).GetProperty("discord").GetProperty("events");

        Assert.Equal(1, events.GetProperty("signIn").GetInt32());
        Assert.Equal(2, events.GetProperty("saveOk").GetInt32());
        Assert.Equal(1, events.GetProperty("saveFailed").GetInt32());
    }

    [Fact]
    public void An_account_event_alone_makes_something_to_send()
    {
        var stats = Sharing();
        stats.AccountEvent("saveFailed");

        Assert.NotNull(stats.TakePending(T0));
    }

    [Fact]
    public void A_name_that_is_not_a_plain_word_is_not_counted()
    {
        var stats = Sharing();
        stats.AccountEvent("Player[Luke]");
        stats.AccountEvent("C:\\Users\\x");

        Assert.Null(stats.TakePending(T0));
    }

    [Fact]
    public void Nothing_is_counted_with_sharing_off()
    {
        var stats = MiningStats.Load(Path.Combine(_dir, "off.json"), OreCatalog.Default);
        stats.AccountEvent("signIn");

        Assert.Null(stats.TakePending(T0));
    }
}
