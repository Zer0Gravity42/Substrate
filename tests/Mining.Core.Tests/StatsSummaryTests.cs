using System.Text.Json;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class StatsSummaryTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 18, 45, 12, DateTimeKind.Utc);
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static StatsEnvironment Env(string windows = "10.0.26300") =>
        new("1.0.0", windows, 2, 1.5, "graphite", "InGamePlusMarketWhenHigher", "solo");

    private static ShareBuffer Buffer()
    {
        var b = new ShareBuffer { Sessions = 2, SessionMinutes = 75, RefineryAdded = 1, RefineryCompleted = 1, UpdateNoticeShown = 1, GameBuild = "10456789", ScreenWidth = 3840, ScreenHeight = 2160 };
        b.Rocks.Add(new RockRecord("2026-12-07", "10456789", "Stanton", "Argo MOLE", "argo",
            [new OreShare("Quantainium", 24.5, 512), new OreShare("Inert", 75.5, null)], 9000, 25.5, 12.25, 40.5, "Easy", 16840, "can", "solo", true));
        b.Pings.Add(new PingCount { Day = "2026-12-07", Signature = 16840, State = "match", Ore = "Quartz", Count = 4, N = 3 });
        b.Reader.Add(new ReaderCount { Hud = "argo", Fov = 86, Height = 2160, Mode = "two", Attempted = 10, Succeeded = 8, Unclear = 2, Reasons = { ["ping unclear"] = 2 } });
        b.Loadouts.Add(new LoadoutCount { Day = "2026-12-07", Ship = "Argo MOLE", Heads = ["Helix II Mining Laser"], Modules = ["Rieger-C3 Module"], N = 1 });
        b.Crashes.Add(new CrashCount { Type = "System.InvalidOperationException", Stack = "0011aabbccddeeff", N = 1 });
        b.Pages["scan"] = 4;
        b.OpenedDays.AddRange(["2026-12-06", "2026-12-07"]);
        return b;
    }

    [Fact]
    public void The_summary_carries_the_schema_the_day_and_every_part()
    {
        var json = StatsSummary.Build(Buffer(), Env(), Id, Now);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(StatsSummary.SchemaVersion, root.GetProperty("schema").GetInt32());
        Assert.Equal(Id, root.GetProperty("installId").GetString());
        Assert.Equal("2026-12-07", root.GetProperty("day").GetString());
        Assert.Equal("3840x2160", root.GetProperty("app").GetProperty("screen").GetString());
        Assert.Equal("10456789", root.GetProperty("app").GetProperty("gameBuild").GetString());
        Assert.Equal(1.5, root.GetProperty("app").GetProperty("uiScale").GetDouble());
        Assert.Equal(2, root.GetProperty("app").GetProperty("monitors").GetInt32());

        var rock = root.GetProperty("rocks")[0];
        Assert.Equal("Quantainium", rock.GetProperty("ores")[0].GetProperty("ore").GetString());
        Assert.Equal(24.5, rock.GetProperty("ores")[0].GetProperty("pct").GetDouble());
        Assert.Equal(9000, rock.GetProperty("mass").GetDouble());
        Assert.Equal("can", rock.GetProperty("verdict").GetString());
        Assert.Equal("Stanton", rock.GetProperty("system").GetString());
        Assert.True(rock.GetProperty("confident").GetBoolean());

        Assert.Equal(3, root.GetProperty("pings")[0].GetProperty("n").GetInt32());
        Assert.Equal(8, root.GetProperty("reader")[0].GetProperty("succeeded").GetInt64());
        Assert.Equal("Helix II Mining Laser", root.GetProperty("loadouts")[0].GetProperty("heads")[0].GetString());
        Assert.Equal(4, root.GetProperty("usage").GetProperty("pages").GetProperty("scan").GetInt32());
        Assert.Equal(["2026-12-06", "2026-12-07"], root.GetProperty("usage").GetProperty("openedDays").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal("graphite", root.GetProperty("usage").GetProperty("options").GetProperty("palette").GetString());
        Assert.Equal(1, root.GetProperty("refinery").GetProperty("completed").GetInt32());
        Assert.Equal(1, root.GetProperty("updater").GetProperty("noticeShown").GetInt32());
        Assert.Equal("System.InvalidOperationException", root.GetProperty("crashes")[0].GetProperty("type").GetString());
    }

    [Fact]
    public void Opened_days_in_the_summary_are_dates_only_and_at_most_fourteen()
    {
        var b = Buffer();
        b.OpenedDays.Clear();
        for (var d = 1; d <= 20; d++) b.OpenedDays.Add($"2026-11-{d:00}");
        b.OpenedDays.Add("2026-11-21T10:00:00Z");
        var days = JsonDocument.Parse(StatsSummary.Build(b, Env(), Id, Now)).RootElement.GetProperty("usage").GetProperty("openedDays")
            .EnumerateArray().Select(d => d.GetString()!).ToList();
        Assert.Equal(14, days.Count);
        Assert.All(days, d => Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", d));
        Assert.Equal("2026-11-20", days[^1]);
    }

    [Fact]
    public void A_handle_a_path_or_an_email_never_gets_into_the_summary()
    {
        const string handle = "FakeHandle_Zer0";
        const string path = @"C:\Users\fakeuser\AppData\Local\MiningOverlay";
        const string email = "someone@example.com";
        var b = Buffer();
        b.Rocks.Add(new RockRecord("2026-12-07", "Player[" + handle + "]", path, "Player[" + handle + "]", email,
            [new OreShare(email, 50, 1), new OreShare(path, 50, 1)], 1, 1, 1, 1, path, null, email, handle + "@x", false));
        b.Loadouts.Add(new LoadoutCount { Day = "2026-12-07", Ship = path, Heads = [email, "Player[" + handle + "]"], Modules = [path], Gadget = email, N = 1 });
        b.Crashes.Add(new CrashCount { Type = path, Stack = email, N = 1 });
        b.Pages[email] = 1;
        b.Pages[path] = 1;
        b.Reader.Add(new ReaderCount { Hud = email, Mode = path, Reasons = { [email] = 1, [path] = 2 } });
        b.Pings.Add(new PingCount { Day = path, Signature = 1, State = email, Ore = "Player[" + handle + "]", N = 1 });
        b.GameBuild = "Player[" + handle + "]";
        b.OpenedDays.Add(email);

        var json = StatsSummary.Build(b, Env(windows: path) with { Palette = email, AppVersion = handle + " " + path }, "Player[" + handle + "]", Now);

        Assert.DoesNotContain(handle, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fakeuser", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example.com", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Player[", json, StringComparison.Ordinal);
        // The good parts are still there.
        Assert.Contains("Quantainium", json, StringComparison.Ordinal);
    }

    [Fact]
    public void An_install_id_that_is_not_a_random_id_is_left_out()
    {
        var root = JsonDocument.Parse(StatsSummary.Build(Buffer(), Env(), "not-an-id", Now)).RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("installId").ValueKind);
    }

    [Fact]
    public void A_full_buffer_stays_well_under_the_server_size_cap()
    {
        var b = new ShareBuffer();
        for (var i = 0; i < ShareBuffer.MaxRocks; i++)
            b.Rocks.Add(new RockRecord("2026-12-07", "10456789", "Stanton", "Argo MOLE", "argo",
                [new OreShare("Quantainium", 24.123456, 512), new OreShare("Hephaestanite", 20.5, 700), new OreShare("Inert", 55.376544, null)],
                123456.78, 25.5, 12.25, 40.5, "Easy", 16840, "cannot", "crew", true));
        for (var i = 0; i < ShareBuffer.MaxPingRows; i++)
            b.Pings.Add(new PingCount { Day = "2026-12-07", Signature = 10000 + i, State = "no_match", N = 1 });
        Assert.True(StatsSummary.Build(b, Env(), Id, Now).Length < StatsSummary.MaxBytes);
    }

    [Fact]
    public void A_summary_is_due_once_an_hour_when_something_is_new()
    {
        Assert.True(StatsPolicy.SummaryDue(null, Now, hasNew: true));
        Assert.False(StatsPolicy.SummaryDue(null, Now, hasNew: false));
        Assert.False(StatsPolicy.SummaryDue(Now.AddMinutes(-59), Now, hasNew: true));
        Assert.True(StatsPolicy.SummaryDue(Now.AddHours(-1), Now, hasNew: true));
        Assert.True(StatsPolicy.SummaryDue(Now.AddDays(2), Now, hasNew: true)); // a clock set back does not block it for good
    }
}
