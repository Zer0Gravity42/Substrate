using System.Text.Json;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class StatsUsageV2Tests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
    private const string Id = "0123456789abcdef0123456789abcdef";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "usage-v2-" + Guid.NewGuid().ToString("N"));

    public StatsUsageV2Tests() => Directory.CreateDirectory(_dir);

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

    private static JsonElement Summary(MiningStats stats)
    {
        var env = new StatsEnvironment("1.0.0", "10.0.26300", 2, 1.5, "graphite", "InGamePlusMarketWhenHigher", "solo");
        using var doc = JsonDocument.Parse(StatsSummary.Build(stats.TakePending(T0)!, env, Id, T0));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Minutes_and_sessions_are_counted_per_utc_day()
    {
        var stats = Sharing();
        stats.StartSession(T0);
        stats.Checkpoint(T0.AddMinutes(10));
        var day = Summary(stats).GetProperty("usageDays")[0];

        Assert.Equal("2026-12-09", day.GetProperty("day").GetString());
        Assert.Equal(10, day.GetProperty("minutes").GetInt32());
        Assert.Equal(1, day.GetProperty("sessions").GetInt32());
        Assert.Equal(0, day.GetProperty("gameMinutes").GetInt32());
    }

    [Fact]
    public void A_game_minute_is_counted_separately_from_minutes_open()
    {
        var stats = Sharing();
        stats.StartSession(T0);
        stats.GameMinute(T0);
        stats.GameMinute(T0.AddMinutes(1));
        stats.Checkpoint(T0.AddMinutes(5));
        var day = Summary(stats).GetProperty("usageDays")[0];
        Assert.Equal(2, day.GetProperty("gameMinutes").GetInt32());
        Assert.Equal(5, day.GetProperty("minutes").GetInt32());
    }

    [Fact]
    public void Usage_days_keep_the_newest_14()
    {
        var stats = Sharing();
        for (var d = 0; d < 20; d++) stats.GameMinute(T0.AddDays(d));
        var days = Summary(stats).GetProperty("usageDays").EnumerateArray().Select(x => x.GetProperty("day").GetString()).ToList();
        Assert.Equal(14, days.Count);
        Assert.Equal("2026-12-28", days[^1]);
    }

    [Fact]
    public void Ship_minutes_group_by_day_and_ship_and_keep_class_ids_only()
    {
        var stats = Sharing();
        stats.ShipMinute("ARGO_MOLE", T0);
        stats.ShipMinute("ARGO_MOLE", T0.AddMinutes(1));
        stats.ShipMinute("GAMA_Hyun", T0.AddMinutes(2));
        stats.ShipMinute("Player[Bob]", T0.AddMinutes(3));
        var ships = Summary(stats).GetProperty("shipMinutes").EnumerateArray().ToDictionary(s => s.GetProperty("ship").GetString()!, s => s.GetProperty("minutes").GetInt32());

        Assert.Equal(2, ships["ARGO_MOLE"]);
        Assert.Equal(1, ships["GAMA_Hyun"]);
        Assert.Equal(2, ships.Count);
    }

    [Fact]
    public void Setting_changes_send_the_setting_name_and_never_its_value()
    {
        var before = SettingsDiff.Take(new Settings { Theme = "graphite" });
        var after = SettingsDiff.Take(new Settings { Theme = "a-very-secret-value" });
        var names = SettingsDiff.Changed(before, after);
        Assert.Equal(["Theme"], names);

        var stats = Sharing();
        foreach (var name in names) stats.SettingChanged(name);
        var json = Summary(stats).GetProperty("features").GetRawText();
        Assert.Contains("Theme", json, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_settings_diff_ignores_the_install_id_and_finds_nothing_when_nothing_changed()
    {
        var a = SettingsDiff.Take(new Settings { StatsInstallId = "00000000000000000000000000000001" });
        var b = SettingsDiff.Take(new Settings { StatsInstallId = "00000000000000000000000000000002" });
        Assert.Empty(SettingsDiff.Changed(a, b));
        Assert.Empty(SettingsDiff.Changed(a, a));
    }

    [Fact]
    public void Hotkey_use_counts_by_name()
    {
        var stats = Sharing();
        stats.HotkeyUsed("Mute");
        stats.HotkeyUsed("Mute");
        stats.HotkeyUsed("TrainingCapture");
        var hotkeys = Summary(stats).GetProperty("features").GetProperty("hotkeys");
        Assert.Equal(2, hotkeys.GetProperty("Mute").GetInt32());
        Assert.Equal(1, hotkeys.GetProperty("TrainingCapture").GetInt32());
    }

    [Fact]
    public void Price_lookups_and_failures_are_counted()
    {
        var stats = Sharing();
        stats.PriceLookup(true);
        stats.PriceLookup(true);
        stats.PriceLookup(false);
        var economy = Summary(stats).GetProperty("economy");
        Assert.Equal(3, economy.GetProperty("priceLookups").GetInt32());
        Assert.Equal(1, economy.GetProperty("priceFailures").GetInt32());
    }

    [Theory]
    [InlineData("wgc")]
    [InlineData("gdi")]
    public void The_capture_method_is_in_the_app_block(string method)
    {
        var stats = Sharing();
        stats.StartSession(T0); // a capture method alone is context, not news: a summary needs something else
        stats.CaptureUsed(method);
        Assert.Equal(method, Summary(stats).GetProperty("app").GetProperty("capture").GetString());
    }

    [Fact]
    public void An_unknown_capture_method_is_not_sent()
    {
        var stats = Sharing();
        stats.StartSession(T0);
        stats.CaptureUsed("Player[Bob]");
        Assert.Equal(JsonValueKind.Null, Summary(stats).GetProperty("app").GetProperty("capture").ValueKind);
    }

    [Fact]
    public void Nothing_is_kept_while_sharing_is_off()
    {
        var stats = MiningStats.Load(Path.Combine(_dir, "stats.json"), OreCatalog.Default);
        stats.GameMinute(T0);
        stats.ShipMinute("ARGO_MOLE", T0);
        stats.PriceLookup(true);
        stats.HotkeyUsed("Mute");
        stats.SettingChanged("Theme");
        stats.CaptureUsed("wgc");
        Assert.Null(stats.Share);
    }
}
