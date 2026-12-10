using Mining.Core.Analysis;
using Mining.Core.Career;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class CareerReadsTests
{
    private static readonly PixelRect Box = new(10, 10, 100, 40);
    private static readonly DateTime T = new(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc);

    private static PanelView Panel(double mass, bool valid, params (double Pct, string Ore, int Q)[] rows)
    {
        var reading = new PanelReading(Box, mass, 25.5, 12.25, Badge.Easy, Box, 40.5,
            rows.Select(r => new CompositionRow(r.Pct, r.Ore, r.Q, Box)).ToList(), 0.95);
        var summary = ScuCalculator.Summarise(reading, OreCatalog.Default);
        return new PanelView(reading, new PanelValidation(valid, valid ? null : "bad"), summary, new string?[summary.Rows.Count]);
    }

    private static OverlayState State(PanelView? panel = null, IReadOnlyList<PingView>? pings = null, EngineStatus status = EngineStatus.Active) =>
        new(status, null, pings ?? [], panel, new HealthSnapshot(0, 0, 0, 0, 0, HealthLevel.Green), [], false, null);

    private static PingView Ping(PingState state, int? number, params (string Ore, int Count)[] candidates) =>
        new(new PingResult(state, Box, number, candidates.Select(c => new SignatureCandidate(OreCatalog.Default.Find(c.Ore)!, c.Count)).ToList(), number?.ToString()),
            new TagView(TagKind.Resource, ""));

    private static CareerTracker New() => new(new CareerStore(null));

    [Fact]
    public void A_matched_ping_is_a_cluster()
    {
        var t = New();
        Assert.True(CareerReads.Observe(t, State(pings: [Ping(PingState.Match, 6340, ("Quantainium", 2))]), "Pyro", "Bloom", T));

        var c = t.Store.Counts;
        Assert.Equal(1, c.DistinctClusters);
        Assert.Equal(1, c.LegendaryClusters);
        Assert.Equal(2, c.BiggestCluster);
        Assert.Contains("Pyro", c.Systems);
    }

    [Fact]
    public void Pings_that_did_not_match_one_ore_are_not_clusters()
    {
        var t = New();
        var state = State(pings: [Ping(PingState.NoMatch, 1234), Ping(PingState.Complex, 9000), Ping(PingState.Unclear, null)]);
        Assert.False(CareerReads.Observe(t, state, "Stanton", null, T));
        Assert.Equal(0, t.Store.Counts.DistinctClusters);
    }

    [Fact]
    public void A_valid_panel_is_a_rock_with_its_tier_and_inert_share()
    {
        var t = New();
        var quant = Panel(9000, true, (14.5, "QUANTAINIUM (RAW)", 512), (85.5, "INERT MATERIALS", 0));
        Assert.True(CareerReads.Observe(t, State(quant), "Stanton", null, T));
        Assert.False(CareerReads.Observe(t, State(quant), "Stanton", null, T.AddSeconds(5)));

        var c = t.Store.Counts;
        Assert.Equal(1, c.Rocks);
        Assert.Equal(4, c.RockXpTotal);
        Assert.Equal(1, c.RocksOver80Inert);
        Assert.Equal(0, c.RocksOver100t);
    }

    [Fact]
    public void A_rock_with_four_ores_counts_for_Assay()
    {
        var t = New();
        var mixed = Panel(150_000, true, (20, "IRON (ORE)", 300), (20, "GOLD (ORE)", 300), (20, "COPPER (ORE)", 300), (20, "TIN (ORE)", 300), (20, "INERT MATERIALS", 0));
        CareerReads.Observe(t, State(mixed), null, null, T);
        Assert.Equal(1, t.Store.Counts.RocksWith4Ores);
        Assert.Equal(1, t.Store.Counts.RocksOver100t);
        Assert.Equal(2, t.Store.Counts.RockXpTotal); // Gold is rare
    }

    [Fact]
    public void An_invalid_panel_or_an_idle_engine_counts_nothing()
    {
        var t = New();
        var bad = Panel(9000, false, (14.5, "QUANTAINIUM (RAW)", 512), (85.5, "INERT MATERIALS", 0));
        Assert.False(CareerReads.Observe(t, State(bad), null, null, T));
        Assert.False(CareerReads.Observe(t, State(pings: [Ping(PingState.Match, 6340, ("Quantainium", 2))], status: EngineStatus.GameNotFocused), null, null, T));
        Assert.Equal(0, t.Store.Counts.Rocks);
        Assert.Equal(0, t.Store.Counts.DistinctClusters);
    }
}

public class CareerPlaceTests
{
    [Fact]
    public void The_place_is_the_jurisdiction_so_it_never_flips_to_none()
    {
        Assert.Equal("Hurston Dynamics", CareerReads.PlaceOf(new Mining.Core.Logging.LocationEvent("Hurston Dynamics", "Stanton", null, null)));
        Assert.Equal("Hurston Dynamics", CareerReads.PlaceOf(new Mining.Core.Logging.LocationEvent("Hurston Dynamics", "Stanton", null, "Lorville")));
        Assert.Null(CareerReads.PlaceOf(null));
    }
}
