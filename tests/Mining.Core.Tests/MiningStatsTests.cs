using Mining.Core.Analysis;
using Mining.Core.Health;
using Mining.Core.Loadout;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class MiningStatsTests : IDisposable
{
    private static readonly PixelRect Box = new(10, 10, 100, 40);
    private static readonly DateTime T0 = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mining-stats-tests-" + Guid.NewGuid().ToString("N"));

    public MiningStatsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string StatsPath => Path.Combine(_dir, "stats.json");

    private MiningStats New() => MiningStats.Load(StatsPath, OreCatalog.Default);

    private static StatsContext Context(BreakVerdict? verdict = BreakVerdict.Yes) =>
        new("9876543", "Stanton", "Argo MOLE", "argo", 86, 3840, 2160, "two", "solo",
            new StatsLoadout("Argo MOLE", ["Helix II Mining Laser"], ["Rieger-C3 Module"], null), _ => verdict);

    private static PanelView Panel(double mass, params (double Pct, string Ore, int Q)[] rows)
    {
        var reading = new PanelReading(Box, mass, 25.5, 12.25, Badge.Easy, Box, 40.5,
            rows.Select(r => new CompositionRow(r.Pct, r.Ore, r.Q, Box)).ToList(), 0.95);
        var summary = ScuCalculator.Summarise(reading, OreCatalog.Default);
        return new PanelView(reading, new PanelValidation(true, null), summary, new string?[summary.Rows.Count]);
    }

    private static OverlayState State(PanelView? panel = null, IReadOnlyList<PingView>? pings = null, HealthSnapshot? health = null, ReadDoubt? doubt = null) =>
        new(EngineStatus.Active, null, pings ?? [], panel, health ?? new HealthSnapshot(0, 0, 0, 0, 0, HealthLevel.Green), [], false, doubt);

    private static PingView Ping(PingState state, int? number, params (string Ore, int Count)[] candidates) =>
        new(new PingResult(state, Box, number, candidates.Select(c => new SignatureCandidate(OreCatalog.Default.Find(c.Ore)!, c.Count)).ToList(), number?.ToString()),
            new TagView(TagKind.Resource, ""));

    private static readonly PanelView Quant = Panel(9000, (24.5, "QUANTAINIUM (RAW)", 512), (75.5, "INERT MATERIALS", 0));

    [Fact]
    public void The_same_rock_seen_again_within_ten_minutes_counts_once()
    {
        var stats = New();
        stats.Observe(State(Quant), Context(), T0);
        stats.Observe(State(Quant), Context(), T0.AddSeconds(1));
        stats.Observe(State(Quant), Context(), T0.AddMinutes(9));
        Assert.Equal(1, stats.Lifetime.RocksScanned);

        // Gone for longer than ten minutes: it is counted again.
        stats.Observe(State(Quant), Context(), T0.AddMinutes(9 + 11));
        Assert.Equal(2, stats.Lifetime.RocksScanned);
    }

    [Fact]
    public void A_rock_with_another_mass_or_composition_is_a_new_rock()
    {
        var stats = New();
        stats.Observe(State(Quant), Context(), T0);
        stats.Observe(State(Panel(9001, (24.5, "QUANTAINIUM (RAW)", 512), (75.5, "INERT MATERIALS", 0))), Context(), T0.AddSeconds(2));
        stats.Observe(State(Panel(9000, (30, "QUANTAINIUM (RAW)", 512), (70, "INERT MATERIALS", 0))), Context(), T0.AddSeconds(3));
        Assert.Equal(3, stats.Lifetime.RocksScanned);
    }

    [Fact]
    public void A_pending_or_invalid_panel_is_not_a_rock()
    {
        var stats = New();
        stats.Observe(State(Quant with { Pending = true, Summary = null, Validation = PanelView.PendingValidation }), Context(), T0);
        stats.Observe(State(Quant with { Summary = null, Validation = new PanelValidation(false, "bad") }), Context(), T0);
        stats.Observe(State(Quant) with { Status = EngineStatus.GameNotFocused }, Context(), T0);
        Assert.Equal(0, stats.Lifetime.RocksScanned);
    }

    [Fact]
    public void Each_rock_counts_toward_can_break_cannot_break_or_unsure()
    {
        var stats = New();
        stats.Observe(State(Panel(1000, (100, "GOLD (ORE)", 500))), Context(BreakVerdict.Yes), T0);
        stats.Observe(State(Panel(2000, (100, "GOLD (ORE)", 500))), Context(BreakVerdict.No), T0);
        stats.Observe(State(Panel(3000, (100, "GOLD (ORE)", 500))), Context(BreakVerdict.No), T0);
        stats.Observe(State(Panel(4000, (100, "GOLD (ORE)", 500))), Context(BreakVerdict.Unsure), T0);
        stats.Observe(State(Panel(5000, (100, "GOLD (ORE)", 500))), Context(null), T0);
        Assert.Equal(5, stats.Lifetime.RocksScanned);
        Assert.Equal(1, stats.Lifetime.RocksCanBreak);
        Assert.Equal(2, stats.Lifetime.RocksCannotBreak);
        Assert.Equal(1, stats.Lifetime.RocksBreakUnsure);
    }

    [Fact]
    public void Scans_per_ore_count_each_ore_of_a_rock_once_and_leave_inert_and_unknown_names_out()
    {
        var stats = New();
        stats.Observe(State(Panel(1000, (20, "GOLD (ORE)", 500), (30, "GOLD (ORE)", 700), (10, "ZZYZX", 1), (40, "INERT MATERIALS", 0))), Context(), T0);
        stats.Observe(State(Quant), Context(), T0);
        Assert.Equal(1, stats.Lifetime.ScansPerOre["Gold"]);
        Assert.Equal(1, stats.Lifetime.ScansPerOre["Quantainium"]);
        Assert.Equal(2, stats.Lifetime.ScansPerOre.Count);
    }

    [Fact]
    public void Pings_count_once_per_sighting_by_state_and_ships_are_left_out()
    {
        var stats = New();
        var match = Ping(PingState.Match, 16840, ("Quartz", 4));
        var complex = Ping(PingState.Complex, 8580, ("Gold", 1), ("Copper", 2));
        var none = Ping(PingState.NoMatch, 1234);
        var unclear = Ping(PingState.Unclear, null);
        var salvage = Ping(PingState.Salvage, 2000);
        var ship = Ping(PingState.Ship, null);
        stats.Observe(State(pings: [match, complex, none, unclear, salvage, ship]), Context(), T0);
        stats.Observe(State(pings: [match, complex, none, unclear, salvage, ship]), Context(), T0.AddSeconds(1));
        foreach (var state in new[] { "match", "complex", "no_match", "unclear", "salvage" })
            Assert.Equal(1, stats.Lifetime.PingsByState[state]);
        Assert.DoesNotContain("ship", stats.Lifetime.PingsByState.Keys);

        // Off screen for a while, then seen again: a new sighting.
        stats.Observe(State(), Context(), T0.AddSeconds(10));
        stats.Observe(State(pings: [match]), Context(), T0.AddSeconds(11));
        Assert.Equal(2, stats.Lifetime.PingsByState["match"]);
    }

    [Fact]
    public void Sessions_minutes_and_refinery_orders_add_up()
    {
        var stats = New();
        stats.StartSession(T0);
        stats.Checkpoint(T0.AddSeconds(90));
        stats.Checkpoint(T0.AddSeconds(150));
        stats.RefineryOrderAdded();
        stats.RefineryOrderAdded();
        stats.RefineryOrderCompleted();
        Assert.Equal(1, stats.Lifetime.Sessions);
        Assert.Equal(2, stats.Lifetime.SessionMinutes);
        Assert.Equal(2, stats.Lifetime.RefineryOrdersAdded);
        Assert.Equal(1, stats.Lifetime.RefineryOrdersCompleted);
    }

    [Fact]
    public void A_long_gap_between_checkpoints_adds_at_most_an_hour()
    {
        var stats = New();
        stats.StartSession(T0);
        stats.Checkpoint(T0.AddHours(30)); // the PC slept
        Assert.Equal(60, stats.Lifetime.SessionMinutes);
    }

    [Fact]
    public void The_rock_finished_hook_counts_separately_from_scans()
    {
        var stats = New();
        stats.RockFinished();
        Assert.Equal(1, stats.Lifetime.RocksFinished);
        Assert.Equal(0, stats.Lifetime.RocksScanned);
    }

    [Fact]
    public void The_counters_survive_a_save_and_load()
    {
        var stats = New();
        stats.StartSession(T0);
        stats.Observe(State(Quant, [Ping(PingState.Match, 16840, ("Quartz", 4))]), Context(), T0);
        stats.Save();

        var back = New();
        Assert.Equal(1, back.Lifetime.RocksScanned);
        Assert.Equal(1, back.Lifetime.Sessions);
        Assert.Equal(1, back.Lifetime.PingsByState["match"]);
        Assert.Equal(1, back.Lifetime.ScansPerOre["Quantainium"]);
        Assert.False(File.Exists(StatsPath + ".tmp"));
    }

    [Fact]
    public void A_missing_or_damaged_file_starts_from_zero()
    {
        Assert.Equal(0, New().Lifetime.RocksScanned);
        File.WriteAllText(StatsPath, "{ not json");
        var stats = New();
        Assert.Equal(0, stats.Lifetime.RocksScanned);
        stats.Observe(State(Quant), Context(), T0);
        stats.Save();
        Assert.Equal(1, New().Lifetime.RocksScanned);
    }

    [Fact]
    public void Nothing_is_kept_for_sharing_until_sharing_is_on()
    {
        var stats = New();
        stats.Observe(State(Quant), Context(), T0);
        Assert.Null(stats.Share);

        stats.SetSharing(true);
        stats.Observe(State(Panel(1234, (100, "GOLD (ORE)", 500))), Context(), T0.AddSeconds(5));
        Assert.Single(stats.Share!.Pending.Rocks);

        stats.SetSharing(false);
        Assert.Null(stats.Share);
        stats.Save();
        Assert.DoesNotContain("Rocks\":[", File.ReadAllText(StatsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Opened_days_are_dates_only_kept_while_sharing_and_capped_at_fourteen()
    {
        var stats = New();
        stats.StartSession(T0);
        Assert.Null(stats.Share);

        stats.SetSharing(true);
        for (var d = 0; d < 20; d++)
        {
            stats.StartSession(T0.AddDays(d).AddHours(5));
            stats.StartSession(T0.AddDays(d).AddHours(6)); // twice the same day: one entry
        }
        var days = stats.Share!.Pending.OpenedDays;
        Assert.Equal(ShareBuffer.MaxOpenedDays, days.Count);
        Assert.Equal(14, ShareBuffer.MaxOpenedDays);
        Assert.All(days, d => Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", d));
        Assert.Equal("2026-12-26", days[^1]);
        Assert.Equal("2026-12-13", days[0]);
    }

    [Fact]
    public void The_build_number_comes_from_the_log_header_and_nothing_else()
    {
        const string head = "<2026-12-07T09:00:00.000Z> Log started on Mon Dec  7 09:00:00 2026\n"
            + "<2026-12-07T09:00:00.001Z> Build(10456789) Branch: sc-alpha-4.4.0\n"
            + "<2026-12-07T09:00:05.000Z> Player[FakeHandle_123] joined\n";
        var folder = Path.Combine(_dir, "LIVE");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Game.log"), head);
        Assert.Equal("10456789", Mining.Core.Logging.GameLogBuild.Read(folder));
        Assert.Equal("10456789", Mining.Core.Logging.GameLogBuild.Parse(head));
        Assert.Null(Mining.Core.Logging.GameLogBuild.Parse("Player[FakeHandle_123] Build(abc)"));
        Assert.Null(Mining.Core.Logging.GameLogBuild.Read(Path.Combine(_dir, "nowhere")));
    }
}
