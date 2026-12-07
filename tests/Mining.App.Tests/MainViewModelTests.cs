using Mining.App.ViewModels;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Pricing;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class MainViewModelTests
{
    private readonly Settings _settings = new();
    private readonly List<Settings> _saved = [];

    private MainViewModel Vm(Action<Settings>? save = null) =>
        new(() => _settings, save ?? (s => _saved.Add(s)), OreCatalog.Default);

    [Fact]
    public void Toggling_an_ore_updates_target_ores_and_saves()
    {
        var vm = Vm();
        var gold = vm.Ores.Single(o => o.Name == "Gold");
        Assert.False(gold.IsTarget);

        gold.IsTarget = true;

        Assert.Contains("Gold", _settings.TargetOres);
        Assert.Single(_saved);

        gold.IsTarget = false;
        Assert.DoesNotContain("Gold", _settings.TargetOres);
        Assert.Equal(2, _saved.Count);
    }

    [Fact]
    public void The_target_picker_lists_the_rarest_ores_first_and_each_rarity_by_name()
    {
        var vm = Vm();
        var rarities = vm.Ores.Select(o => o.Rarity).ToList();

        Assert.Equal(rarities.OrderByDescending(r => r), rarities);
        Assert.Equal(Rarity.Legendary, rarities[0]);
        foreach (var group in vm.Ores.GroupBy(o => o.Rarity))
            Assert.Equal(group.Select(o => o.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase), group.Select(o => o.Name));
    }

    [Fact]
    public void Ores_start_checked_from_settings_and_search_filters_them()
    {
        _settings.TargetOres.Add("bexalite");
        var vm = Vm();
        Assert.True(vm.Ores.Single(o => o.Name == "Bexalite").IsTarget);
        Assert.Equal(OreCatalog.Default.Ores.Count, vm.VisibleOres.Count);

        vm.OreSearch = "gol";

        Assert.Equal(["Gold"], vm.VisibleOres.Select(o => o.Name));
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData(EngineStatus.GameNotFocused, ReadingPipeline.GameNotFocusedText, "Game not focused")]
    [InlineData(EngineStatus.GameNotFocused, ReadingPipeline.GameNotRunningText, "Game not running")]
    [InlineData(EngineStatus.CannotCapture, null, "Can't capture the screen: is the game in borderless windowed mode?")]
    [InlineData(EngineStatus.ReaderError, "boom", "Can't read the screen: boom")]
    [InlineData(EngineStatus.Active, null, "Reading")]
    public void Status_text_says_why(EngineStatus status, string? detail, string expected)
    {
        var vm = Vm();
        vm.Latest = Make.State(status, detail);
        Assert.Equal(expected, vm.StatusText);
    }

    [Fact]
    public void Resolution_too_low_shows_the_detail()
    {
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.ResolutionTooLow, ResolutionGate.TooLowText(1440, 2000));
        Assert.StartsWith("Resolution too low to read reliably", vm.StatusText);
        Assert.Contains("1440 px", vm.StatusText);
        Assert.Contains("2000 px", vm.StatusText);
    }

    [Fact]
    public void Status_before_any_reading_is_starting()
    {
        Assert.Equal("Starting", Vm().StatusText);
    }

    [Fact]
    public void Health_text_reflects_the_level()
    {
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(HealthLevel.Red, pings: 20, unclear: 15, panels: 6, valid: 1));
        Assert.StartsWith("Reading poorly", vm.HealthText);
        Assert.Contains("6 panels, 1 valid", vm.HealthDetail);
        Assert.Equal("Reading poorly · 6 panels · 20 signatures", vm.HealthText);
        Assert.Contains("20 pings, 15 unclear", vm.HealthDetail);
        Assert.Equal(HealthLevel.Red, vm.HealthLevel);

        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(HealthLevel.Green, pings: 3, panels: 12, valid: 12));
        Assert.Equal(HealthLevel.Green, vm.HealthLevel);
        Assert.Equal("Reading well · 12 panels · 3 signatures", vm.HealthText);
        Assert.DoesNotContain("ms per read", vm.HealthText);
        Assert.Contains("ms per read", vm.HealthDetail);
    }

    [Fact]
    public void Health_text_does_not_claim_reading_well_on_too_few_reads()
    {
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(HealthLevel.Green, pings: 1, unclear: 1));
        Assert.Equal("Too few reads to judge yet · 0 panels · 1 signature", vm.HealthText);
        Assert.Contains("1 pings, 1 unclear", vm.HealthDetail);
        Assert.Null(vm.HealthLevel);
    }

    [Fact]
    public void Reader_warning_is_shown_even_when_the_level_is_green()
    {
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(HealthLevel.Green, warning: "digit set incomplete: missing 3,4,9"));
        Assert.Contains("digit set incomplete: missing 3,4,9", vm.WarningText);
    }

    [Fact]
    public void App_warnings_and_log_problems_are_shown()
    {
        var vm = Vm();
        vm.AddReaderWarning("no panel templates");
        vm.LogUnavailable = "Session log unavailable: access denied";
        vm.Latest = Make.State(EngineStatus.Active, logFaulted: true);

        Assert.Contains("no panel templates", vm.WarningText);
        Assert.Contains("Session log unavailable: access denied", vm.WarningText);
        Assert.Contains("Session log write failed", vm.WarningText);
    }

    [Fact]
    public void Tag_captures_update_one_counter_line_in_place_not_the_notices()
    {
        var vm = Vm();
        var t = new DateTimeOffset(2026, 12, 3, 22, 5, 0, TimeSpan.Zero);
        vm.Clock = () => t;
        Assert.Equal("", vm.CaptureText);

        vm.RecordTagCapture(full: false);
        Assert.StartsWith("1 unread-tag example saved, last at 22:05", vm.CaptureText);
        Assert.Contains("25 saves", vm.CaptureText);

        t = t.AddMinutes(3);
        vm.RecordTagCapture(full: true);
        Assert.StartsWith("2 unread-tag examples saved, last at 22:08", vm.CaptureText);
        Assert.Contains("folder full", vm.CaptureText);
        Assert.Empty(vm.Notices);
    }

    [Fact]
    public void Persistent_warnings_survive_many_notices()
    {
        var vm = Vm();
        vm.AddReaderWarning("Replay mode: cycling fixtures");
        for (var i = 0; i < 20; i++)
            vm.Notify($"Alert {i}");
        Assert.Equal(MainViewModel.MaxNotices, vm.Notices.Count);
        Assert.Contains("Replay mode: cycling fixtures", vm.WarningText);
    }

    [Fact]
    public void A_save_that_throws_is_reported_not_thrown()
    {
        var vm = Vm(_ => throw new IOException("disk full"));
        vm.SoundsOn = false;

        Assert.False(_settings.SoundsOn);
        Assert.Contains(vm.Notices, n => n.Contains("disk full"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("NaN")]
    [InlineData("1e400")]
    public void Invalid_max_mass_is_rejected(string text)
    {
        _settings.MaxMassKg = 5000;
        var vm = Vm();
        vm.MaxMassText = text;

        Assert.Equal(5000, _settings.MaxMassKg);
        Assert.Empty(_saved);
        Assert.NotEmpty(vm.Notices);
        Assert.Equal("5000", vm.MaxMassText);
    }

    [Fact]
    public void Max_mass_blank_turns_it_off_and_a_number_sets_it()
    {
        var vm = Vm();
        vm.MaxMassText = "12000";
        Assert.Equal(12000, _settings.MaxMassKg);
        vm.MaxMassText = " ";
        Assert.Null(_settings.MaxMassKg);
        Assert.Equal(2, _saved.Count);
    }

    [Theory]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(0.1, Settings.MinOpacity)]
    [InlineData(0.5, 0.5)]
    public void Opacity_is_never_saved_invalid(double input, double expected)
    {
        var vm = Vm();
        vm.Opacity = input;
        Assert.Equal(expected, _settings.OverlayOpacity);
        Assert.True(double.IsFinite(_settings.OverlayOpacity));
    }

    [Theory]
    [InlineData(40.0, 0.2)]
    [InlineData(100.0, Settings.MaxSoundVolume)]
    [InlineData(250.0, Settings.MaxSoundVolume)]
    [InlineData(-5.0, 0.0)]
    public void Sound_volume_slider_is_percent_of_the_allowed_range(double percent, double expected)
    {
        var vm = Vm();
        Assert.Equal(40.0, vm.SoundVolumePercent, 6); // default 0.2 of 0.5

        vm.SoundVolumePercent = percent;

        Assert.Equal(expected, _settings.SoundVolume, 10);
        Assert.Single(_saved);
    }

    [Fact]
    public void Sound_volume_slider_rejects_nan()
    {
        var vm = Vm();
        vm.SoundVolumePercent = double.NaN;
        Assert.Equal(0.2, _settings.SoundVolume);
        Assert.Empty(_saved);
    }

    [Fact]
    public void Test_sound_buttons_raise_one_alert_of_each_kind()
    {
        var vm = Vm();
        var raised = new List<Mining.Core.Alerts.Alert>();
        vm.TestSoundRequested += raised.Add;

        vm.TestTargetSoundCommand.Execute(null);
        vm.TestQualitySoundCommand.Execute(null);
        vm.TestCanMineSoundCommand.Execute(null);
        vm.TestCannotMineSoundCommand.Execute(null);

        Assert.Equal(
            [Mining.Core.Alerts.AlertKind.TargetFound, Mining.Core.Alerts.AlertKind.QualityHit,
             Mining.Core.Alerts.AlertKind.CanMine, Mining.Core.Alerts.AlertKind.CannotMine],
            raised.Select(a => a.Kind));
        Assert.Equal("Iron, 874", raised[1].Speech);
    }

    [Fact]
    public void Quality_threshold_is_clamped()
    {
        var vm = Vm();
        vm.QualityThreshold = 5000;
        Assert.Equal(1000, _settings.QualityThreshold);
        vm.QualityThreshold = -3;
        Assert.Equal(0, _settings.QualityThreshold);
    }

    [Fact]
    public void Mute_toggles_sounds_and_saves()
    {
        var vm = Vm();
        Assert.True(_settings.SoundsOn);
        vm.ToggleMute();
        Assert.False(_settings.SoundsOn);
        Assert.False(vm.SoundsOn);
        vm.ToggleMute();
        Assert.True(_settings.SoundsOn);
        Assert.Equal(2, _saved.Count);
    }

    [Fact]
    public void Ping_breakdown_lists_every_candidate_and_ships()
    {
        var bex = OreCatalog.Default.Find("Bexalite")!;
        var gold = OreCatalog.Default.Find("Gold")!;
        var rect = new PixelRect(0, 0, 10, 10);
        PingView[] pings =
        [
            new(new PingResult(PingState.Complex, rect, 10800, [new(bex, 3), new(gold, 3)], "10,800"), new TagView(TagKind.Complex, "Complex")),
            new(new PingResult(PingState.Ship, rect, null, [], null), new TagView(TagKind.Ship, "Ship")),
            new(new PingResult(PingState.Unclear, rect, null, [], "1?,800"), new TagView(TagKind.Unsure, "Reading…")),
        ];
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, pings: pings);

        Assert.Equal(3, vm.PingLines.Count);
        Assert.Contains("10,800", vm.PingLines[0]);
        Assert.Contains("Bexalite x3", vm.PingLines[0]);
        Assert.Contains("Gold x3", vm.PingLines[0]);
        Assert.Equal("Ship", vm.PingLines[1]);
        Assert.Contains("Reading", vm.PingLines[2]);
    }

    [Fact]
    public void Panel_breakdown_shows_rows_values_and_why_it_is_unclear()
    {
        var rect = new PixelRect(0, 0, 10, 10);
        var reading = new PanelReading(rect, 8000, 20, 3.5, Badge.Easy, rect, 40, [new CompositionRow(60, "BEXALITE (RAW)", 700, rect), new CompositionRow(40, "INERT MATERIALS", 0, rect)], 0.92);
        var summary = ScuCalculator.Summarise(reading, OreCatalog.Default);
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(reading, new PanelValidation(true, null), summary, ["163k", null]));

        var text = string.Join("\n", vm.PanelLines);
        Assert.Contains("8,000 kg", text);
        Assert.Contains("Easy", text);
        Assert.Contains("Bexalite", text);
        Assert.Contains("24 SCU", text);
        Assert.Contains("163k", text);
        Assert.Contains("Inert", text);

        var bad = reading with { TotalScu = null, Rows = [] };
        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(bad, new PanelValidation(false, "No composition rows."), null, []));
        Assert.Contains(vm.PanelLines, l => l.Contains("Can't read clearly") && l.Contains("No composition rows."));
    }

    [Fact]
    public void Pending_panel_says_it_is_waiting_for_a_second_read_not_that_it_is_unclear()
    {
        var rect = new PixelRect(0, 0, 10, 10);
        var reading = new PanelReading(rect, 8000, 20, 3.5, Badge.Easy, rect, 40, [new CompositionRow(60, "BEXALITE (RAW)", 700, rect), new CompositionRow(40, "INERT MATERIALS", 0, rect)], 0.92);
        var vm = Vm();

        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(reading, PanelView.PendingValidation, null, [null, null], null, Pending: true));

        Assert.Contains(vm.PanelLines, l => l.StartsWith("Reading…", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.PanelLines, l => l.Contains("Can't read clearly"));
    }

    [Fact]
    public void Panel_breakdown_shows_the_market_figure_and_the_listings_behind_it()
    {
        var rect = new PixelRect(0, 0, 10, 10);
        var reading = new PanelReading(rect, 8000, 20, 3.5, Badge.Easy, rect, 10, [new CompositionRow(20, "LINDINIUM (ORE)", 950, rect), new CompositionRow(80, "INERT MATERIALS", 0, rect)], 0.92);
        var summary = ScuCalculator.Summarise(reading, OreCatalog.Default);
        MarketListing L(int q, decimal p, string title) => new("Lindinium", q, p, true) { Title = title };
        var market = new MarketFigure(2_000_000m, 3_720_000m, "3.7M",
            [L(980, 1_900_000m, "980Q Lindinium 2 SCU"), L(950, 2_000_000m, "Lindinium Q950 refined"), L(900, 2_100_000m, "Refined Lindinium quality 900")], false);
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(reading, new PanelValidation(true, null), summary, ["87k", null], [market, null]));

        var lines = vm.PanelLines;
        Assert.Contains(lines, l => l.Contains("Lindinium") && l.Contains("87k aUEC") && l.Contains("market 3.7M aUEC"));
        Assert.Contains(lines, l => l.Contains("median 2.0M/SCU of 3 UEX sell listings, Q850-1000"));
        Assert.Contains(lines, l => l.Contains("1.9M/SCU") && l.Contains("Q980") && l.Contains("980Q Lindinium 2 SCU"));
        Assert.Contains(lines, l => l.Contains("Refined Lindinium quality 900"));

        // MarketOnly: the market figure is the row value; the in-game figure is not shown beside it.
        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(reading, new PanelValidation(true, null), summary, ["3.7M", null],
            [market with { ReplacesInGame = true }, null]));
        var row = Assert.Single(vm.PanelLines, l => l.Contains("SCU") && l.Contains("Lindinium") && l.Contains('%'));
        Assert.Contains("market 3.7M aUEC", row);
        Assert.DoesNotContain("·  3.7M aUEC", row);
    }

    [Fact]
    public void Price_mode_defaults_to_market_when_higher_and_saves_a_choice()
    {
        var vm = Vm();
        Assert.Equal((int)PriceMode.InGamePlusMarketWhenHigher, vm.PriceModeIndex);
        Assert.Equal(3, vm.PriceModes.Count);

        vm.PriceModeIndex = (int)PriceMode.InGame;
        Assert.Equal(PriceMode.InGame, _settings.PriceMode);
        Assert.Single(_saved);

        vm.PriceModeIndex = 7; // out of range: ignored
        Assert.Equal(PriceMode.InGame, _settings.PriceMode);
        Assert.Contains("No player-market listings", vm.MarketAgeText);
    }

    [Fact]
    public void Refinery_section_defaults_to_levski_and_edits_overrides()
    {
        var yields = StationModifiers.FromUexJson(
            """{"status":"ok","data":[{"terminal_name":"Refinement Center - Levski","commodity_name":"Gold (Ore)","value":5},{"terminal_name":"ARC-L1","commodity_name":"Gold (Ore)","value":-2}]}""",
            DateTimeOffset.Now);
        var vm = Vm();
        vm.Yields = yields;

        Assert.Equal(RefineryMethods.DefaultStation, vm.SelectedStation);
        Assert.Contains("ARC-L1", vm.Stations);
        Assert.Equal("value at Refinement Center - Levski, best of Dinyx/Pyrometric/Ferron, no fees", vm.RefineryNote);

        var goldRow = vm.ModifierRows.Single(r => r.Ore == "Gold");
        Assert.Equal("+5", goldRow.UexText);
        Assert.Equal("", goldRow.OverrideText);

        goldRow.OverrideText = "7.5";
        Assert.Equal(7.5, _settings.StationModifierOverrides[RefineryMethods.DefaultStation]["Gold"]);

        goldRow.OverrideText = "NaN";
        Assert.Equal(7.5, _settings.StationModifierOverrides[RefineryMethods.DefaultStation]["Gold"]);
        Assert.Equal("7.5", goldRow.OverrideText);

        goldRow.OverrideText = "";
        Assert.False(_settings.StationModifierOverrides.TryGetValue(RefineryMethods.DefaultStation, out var ores) && ores.ContainsKey("Gold"));

        vm.SelectedStation = "ARC-L1";
        Assert.Equal("ARC-L1", _settings.RefineryStation);
        Assert.Equal("−2", vm.ModifierRows.Single(r => r.Ore == "Gold").UexText);
    }

    [Fact]
    public void Base_yields_accept_0_to_100_and_reject_the_rest()
    {
        var vm = Vm();
        var dinyx = vm.BaseYieldRows.Single(r => r.Method == RefineryMethods.Dinyx);
        Assert.Equal("93", dinyx.DefaultText);

        dinyx.OverrideText = "95";
        Assert.Equal(95, _settings.MethodBaseYields[RefineryMethods.Dinyx]);

        dinyx.OverrideText = "150";
        Assert.Equal(95, _settings.MethodBaseYields[RefineryMethods.Dinyx]);
        dinyx.OverrideText = "Infinity";
        Assert.Equal(95, _settings.MethodBaseYields[RefineryMethods.Dinyx]);

        dinyx.OverrideText = "";
        Assert.False(_settings.MethodBaseYields.ContainsKey(RefineryMethods.Dinyx));
    }

    [Fact]
    public void Price_age_is_shown()
    {
        var now = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        var vm = Vm();
        vm.Clock = () => now;
        Assert.Contains("No prices", vm.PriceAgeText);

        vm.Prices = PriceBook.FromUexJson("""{"status":"ok","data":[{"name":"Gold","price_sell":100}]}""", now.AddMinutes(-42));
        Assert.Contains("42 min", vm.PriceAgeText);
    }

    [Fact]
    public void Export_copies_the_session_log_even_while_it_is_open()
    {
        using var dir = new TempDir();
        var t = new DateTime(2026, 12, 3, 10, 0, 0);
        using var log = new SessionLog(dir.Path, () => t);
        log.LogPanel(new PanelSummary([new ScuRow("Gold", false, 50, 600, 10, default)], null));
        var target = Path.Combine(dir.Path, "export.csv");

        var vm = Vm();
        vm.LogFilePath = log.FilePath;
        vm.ChooseExportPath = () => target;
        vm.ExportLogCommand.Execute(null);

        Assert.True(File.Exists(target));
        Assert.StartsWith(SessionLog.Header, File.ReadAllText(target));
        Assert.Contains(vm.Notices, n => n.Contains("Exported"));
    }

    [Fact]
    public void Export_without_a_log_says_so()
    {
        var vm = Vm();
        vm.ChooseExportPath = () => throw new InvalidOperationException("must not ask");
        vm.ExportLogCommand.Execute(null);
        Assert.Contains(vm.Notices, n => n.Contains("unavailable"));
    }

    [Fact]
    public void Log_lines_show_newest_first()
    {
        var entries = new List<LogEntry>
        {
            new(new DateTime(2026, 12, 3, 10, 0, 0), "ping", "Gold", 2, 7170, "match", null, null, null, null),
            new(new DateTime(2026, 12, 3, 10, 0, 5), "panel", "Gold", null, null, "ore", 50, 600, 10, null),
        };
        var vm = Vm();
        vm.LogEntriesSource = () => entries;
        vm.Latest = Make.State(EngineStatus.Active);

        Assert.Equal(2, vm.LogLines.Count);
        Assert.Contains("10:00:05", vm.LogLines[0]);
        Assert.Contains("7,170", vm.LogLines[1]);
    }
}
