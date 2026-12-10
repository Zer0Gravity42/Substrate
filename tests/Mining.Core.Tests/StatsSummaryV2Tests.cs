using System.Text.Json;
using System.Text.RegularExpressions;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Refining;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class StatsSummaryV2Tests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 9, 18, 45, 12, DateTimeKind.Utc);
    private const string Id = "0123456789abcdef0123456789abcdef";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "summary-v2-" + Guid.NewGuid().ToString("N"));

    public StatsSummaryV2Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static StatsEnvironment Env() => new("1.0.0", "10.0.26300", 2, 1.5, "graphite", "InGamePlusMarketWhenHigher", "solo");

    private MiningStats Sharing(bool on = true)
    {
        var stats = MiningStats.Load(Path.Combine(_dir, "stats.json"), OreCatalog.Default);
        stats.SetSharing(on);
        return stats;
    }

    private static LedgerEntry Entry(string id, string material = "Quantainium", double? scuOut = 4, string day = "2026-12-09", string station = "Levski",
        double? cost = null, bool typed = false) =>
        new(id, day, station, "Dinyx Solventation", material, 700, 5, scuOut, cost, 400, 90, typed);

    private static JsonElement Summary(ShareBuffer buffer)
    {
        using var doc = JsonDocument.Parse(StatsSummary.Build(buffer, Env(), Id, Now));
        return doc.RootElement.Clone();
    }

    private static ShareBuffer Taken(MiningStats stats) => stats.TakePending(Now)!;

    [Fact]
    public void The_summary_is_schema_2()
    {
        Assert.Equal(2, StatsSummary.SchemaVersion);
        var stats = Sharing();
        stats.RefineryFinished([Entry("a:0")]);
        Assert.Equal(2, Summary(Taken(stats)).GetProperty("schema").GetInt32());
    }

    [Fact]
    public void Finished_orders_become_rows_and_per_day_resource_totals()
    {
        var stats = Sharing();
        stats.RefineryFinished([Entry("a:0", scuOut: 4, cost: 1200), Entry("a:1", material: "Quantainium", scuOut: 2.5), Entry("b:0", material: "Silicon", scuOut: 1)]);
        var root = Summary(Taken(stats));

        var rows = root.GetProperty("refineryRows");
        Assert.Equal(3, rows.GetArrayLength());
        Assert.Equal("Quantainium", rows[0].GetProperty("material").GetString());
        Assert.Equal(1200, rows[0].GetProperty("costAuec").GetDouble());
        Assert.Equal("terminal", rows[0].GetProperty("source").GetString());
        Assert.Equal(90, rows[0].GetProperty("minutes").GetInt32());

        var resources = root.GetProperty("resources").EnumerateArray().ToDictionary(r => r.GetProperty("material").GetString()!, r => r.GetProperty("scu").GetDouble());
        Assert.Equal(6.5, resources["Quantainium"]);
        Assert.Equal(1.0, resources["Silicon"]);
    }

    [Fact]
    public void A_typed_order_is_sent_as_typed()
    {
        var stats = Sharing();
        stats.RefineryFinished([Entry("t:0", typed: true, scuOut: null)]);
        Assert.Equal("typed", Summary(Taken(stats)).GetProperty("refineryRows")[0].GetProperty("source").GetString());
    }

    [Fact]
    public void The_whole_summary_carries_a_utc_day_and_never_a_clock_time()
    {
        var stats = Sharing();
        stats.RefineryFinished([Entry("a:0")]);
        stats.RouteSteps([new RouteStep("2026-12-09", "pyro6")]);
        var json = StatsSummary.Build(Taken(stats), Env(), Id, Now);
        Assert.DoesNotMatch(@"\d{1,2}:\d{2}", json);
        Assert.DoesNotMatch(@"\d{4}-\d{2}-\d{2}T", json);
    }

    [Fact]
    public void A_route_keeps_places_in_order_and_collapses_repeats()
    {
        var stats = Sharing();
        stats.RouteSteps([new("2026-12-09", "A"), new("2026-12-09", "A"), new("2026-12-09", "B"), new("2026-12-09", "A")]);
        var day = Summary(Taken(stats)).GetProperty("routes")[0];
        Assert.Equal("2026-12-09", day.GetProperty("day").GetString());
        Assert.Equal(["A", "B", "A"], day.GetProperty("places").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public void A_route_keeps_ids_with_underscores_and_hyphens()
    {
        var stats = Sharing();
        stats.RouteSteps([new("2026-12-09", "RegionA_1base_ab_pyro_final_set_encounter-003")]);
        Assert.Equal("RegionA_1base_ab_pyro_final_set_encounter-003",
            Summary(Taken(stats)).GetProperty("routes")[0].GetProperty("places")[0].GetString());
    }

    [Fact]
    public void A_route_never_carries_a_name_in_brackets()
    {
        var stats = Sharing();
        stats.RouteSteps([new("2026-12-09", "Player[Bob]"), new("2026-12-09", "pyro6"), new("not-a-day", "pyro7")]);
        var routes = Summary(Taken(stats)).GetProperty("routes");
        var places = routes.EnumerateArray().SelectMany(d => d.GetProperty("places").EnumerateArray()).Select(p => p.GetString()).ToList();
        Assert.Equal(["pyro6"], places);
    }

    [Fact]
    public void A_day_keeps_at_most_60_places_and_the_summary_at_most_14_days()
    {
        var stats = Sharing();
        stats.RouteSteps(Enumerable.Range(0, 80).Select(i => new RouteStep("2026-12-09", "place" + i)).ToList());
        for (var d = 1; d <= 16; d++) stats.RouteSteps([new RouteStep($"2026-11-{d:00}", "x")]);
        var routes = Summary(Taken(stats)).GetProperty("routes");

        Assert.True(routes.GetArrayLength() <= 14);
        var big = routes.EnumerateArray().Single(r => r.GetProperty("day").GetString() == "2026-12-09");
        Assert.Equal(60, big.GetProperty("places").GetArrayLength());
        Assert.Equal(20, Summary(new ShareBuffer { Routes = { ["2026-12-09"] = Enumerable.Range(0, 80).Select(i => "p" + i).ToList() } })
            .GetProperty("routePlacesLeftOut").GetInt32());
    }

    [Fact]
    public void The_summary_names_no_player_handle_anywhere()
    {
        var stats = Sharing();
        stats.RefineryFinished([new LedgerEntry("a:0", "2026-12-09", "Player[Bob]", @"C:\Users\Bob", "Bob@example.com", 700, 5, 4, null, null, 90, false)]);
        stats.RouteSteps([new RouteStep("2026-12-09", "Player[Bob]"), new RouteStep("2026-12-09", "bob@example.com")]);
        var json = StatsSummary.Build(Taken(stats), Env(), Id, Now);

        Assert.DoesNotContain("Bob", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example.com", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Users", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_material_that_is_not_in_the_ore_catalogue_is_sent_as_unknown()
    {
        var stats = Sharing();
        stats.RefineryFinished([Entry("a:0", material: "Qu4nt4n1um??")]);
        var root = Summary(Taken(stats));
        Assert.Equal("Unknown", root.GetProperty("refineryRows")[0].GetProperty("material").GetString());
        Assert.Equal("Unknown", root.GetProperty("resources")[0].GetProperty("material").GetString());
    }

    [Fact]
    public void An_oversized_summary_trims_routes_then_rows_before_rocks()
    {
        var b = new ShareBuffer();
        for (var i = 0; i < 300; i++)
            b.Rocks.Add(new RockRecord("2026-12-09", "10456789", "Stanton", "Argo MOLE", "argo",
                Enumerable.Range(0, 12).Select(n => new OreShare("Quantainium", 8.3, 500 + n)).ToList(), 9000, 25.5, 12.25, 40.5, "Easy", 16840, "can", "solo", true));
        for (var i = 0; i < ShareBuffer.MaxRefineryRows; i++) b.RefineryRows.Add(Entry("o" + i + ":0"));
        for (var d = 1; d <= ShareBuffer.MaxRouteDays; d++)
            b.Routes[$"2026-12-{d:00}"] = Enumerable.Range(0, ShareBuffer.MaxRoutePlaces).Select(i => "RegionA_1base_ab_pyro_final_" + i).ToList();

        var json = StatsSummary.Build(b, Env(), Id, Now);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(json) <= StatsSummary.MaxBytes);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var places = root.GetProperty("routes").EnumerateArray().Sum(r => r.GetProperty("places").GetArrayLength());
        var rows = root.GetProperty("refineryRows").GetArrayLength();
        var rocks = root.GetProperty("rocks").GetArrayLength();

        Assert.True(root.GetProperty("routePlacesLeftOut").GetInt32() > 0);
        Assert.Equal(ShareBuffer.MaxRouteDays * ShareBuffer.MaxRoutePlaces, places + root.GetProperty("routePlacesLeftOut").GetInt32());
        Assert.True(rows == ShareBuffer.MaxRefineryRows || places == 0, "rows are trimmed only once the routes are gone");
        Assert.True(rocks == 300 || (places == 0 && rows == 0), "rocks are trimmed only once routes and rows are gone");
    }

    [Fact]
    public void The_career_placeholder_is_zero_and_empty()
    {
        var career = Summary(new ShareBuffer()).GetProperty("career");
        Assert.Equal(0, career.GetProperty("ranksReached").GetInt32());
        Assert.Equal(0, career.GetProperty("achievements").GetArrayLength());
    }

    [Fact]
    public void The_career_block_has_the_rank_number_and_codes_only()
    {
        var env = Env() with { CareerRank = 2, CareerAchievements = ["a24", "a18", "a18", "Regular", "a31", "a00"] };
        using var doc = JsonDocument.Parse(StatsSummary.Build(new ShareBuffer(), env, Id, Now));
        var json = doc.RootElement.GetRawText();
        var career = doc.RootElement.GetProperty("career");

        Assert.Equal(2, career.GetProperty("ranksReached").GetInt32());
        Assert.Equal(["a18", "a24"], career.GetProperty("achievements").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("Rookie", json);
        Assert.DoesNotContain("Regular", json);
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(16, 15)]
    public void The_career_rank_stays_within_the_ladder(int rank, int sent)
    {
        using var doc = JsonDocument.Parse(StatsSummary.Build(new ShareBuffer(), Env() with { CareerRank = rank }, Id, Now));
        Assert.Equal(sent, doc.RootElement.GetProperty("career").GetProperty("ranksReached").GetInt32());
    }

    [Fact]
    public void Sharing_off_keeps_nothing()
    {
        var stats = Sharing(on: false);
        stats.RefineryFinished([Entry("a:0")]);
        stats.RouteSteps([new RouteStep("2026-12-09", "pyro6")]);
        Assert.Null(stats.Share);
        Assert.Null(stats.TakePending(Now));
    }

    [Fact]
    public void New_buffer_fields_survive_a_save_and_load()
    {
        var stats = Sharing();
        stats.RefineryFinished([Entry("a:0")]);
        stats.RouteSteps([new RouteStep("2026-12-09", "pyro6")]);
        stats.Save();

        var again = MiningStats.Load(Path.Combine(_dir, "stats.json"), OreCatalog.Default);
        var pending = again.Share!.Pending;
        Assert.Single(pending.RefineryRows);
        Assert.Single(pending.Resources);
        Assert.Equal(["pyro6"], pending.Routes["2026-12-09"]);
    }
}
