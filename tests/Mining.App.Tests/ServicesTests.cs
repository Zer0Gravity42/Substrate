using System.Text.Json;
using Mining.App.Services;
using Mining.Core.Alerts;
using Mining.Core.Config;
using Mining.Core.Pipeline;
using Mining.App.ViewModels;
using Mining.Core.Reading;
using Mining.Reader;

namespace Mining.App.Tests;

public class MisreadSaverTests
{
    [Fact]
    public void Save_writes_a_png_and_a_json_into_a_new_timestamped_subfolder()
    {
        using var dir = new TempDir();
        var now = new DateTime(2026, 12, 3, 21, 14, 5, 120);
        var saver = new MisreadSaver(dir.Path, () => now);
        var frame = Make.Frame();

        var first = saver.Save(frame, Make.State(EngineStatus.Active));
        var second = saver.Save(frame, Make.State(EngineStatus.Active));

        Assert.NotEqual(first, second);
        Assert.Equal(dir.Path, Path.GetDirectoryName(first));
        Assert.StartsWith("20261203-211405", Path.GetFileName(first));
        var png = Assert.Single(Directory.GetFiles(first, "*.png"));
        var json = Assert.Single(Directory.GetFiles(first, "*.json"));

        var loaded = FrameLoader.FromPng(png);
        Assert.Equal(frame.Width, loaded.Width);
        Assert.Equal(frame.Height, loaded.Height);
        Assert.Equal(frame.Bgra[..4], loaded.Bgra[..4]);
        using var doc = JsonDocument.Parse(File.ReadAllText(json));
        Assert.Equal("Active", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public void Save_without_a_state_still_writes_the_frame()
    {
        using var dir = new TempDir();
        var folder = new MisreadSaver(dir.Path, () => DateTime.Now).Save(Make.Frame(), null);
        Assert.Single(Directory.GetFiles(folder, "*.png"));
        Assert.Single(Directory.GetFiles(folder, "*.json"));
    }
}

public class UnknownTagCaptureTests
{
    private DateTime _now = new(2026, 12, 3, 10, 0, 0);

    [Fact]
    public void Clean_readings_are_not_captured()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);
        Assert.Null(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Number, number: 7200)]));
        Assert.Null(capture.Offer(Make.Frame(), []));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Theory]
    [InlineData(PingReadKind.Unclear, true)]
    [InlineData(PingReadKind.Unclear, false)]
    [InlineData(PingReadKind.Ship, false)]
    public void Unknown_icons_unclear_tags_and_side_by_side_tags_save_the_frame_and_a_crop(PingReadKind kind, bool unknownIcon)
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);

        var saved = capture.Offer(Make.Frame(), [Make.Reading(kind, unknownIcon)]);

        Assert.NotNull(saved);
        var files = Directory.GetFiles(dir.Path, "*.png");
        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => f.EndsWith("-frame.png", StringComparison.Ordinal));
        var crop = FrameLoader.FromPng(files.Single(f => f.EndsWith("-crop.png", StringComparison.Ordinal)));
        Assert.True(crop.Width < 64 || crop.Height < 48 || crop.Width == 64);
    }

    [Fact]
    public void At_most_one_save_per_30_seconds()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);
        PingReading[] Tag(string raw) => [Make.Reading(PingReadKind.Unclear, unknownIcon: true, raw: raw)];

        Assert.NotNull(capture.Offer(Make.Frame(), Tag("1?,200")));
        _now = _now.AddMilliseconds(29_900);
        Assert.Null(capture.Offer(Make.Frame(), Tag("2?,200")));
        _now = _now.AddMilliseconds(100);
        Assert.NotNull(capture.Offer(Make.Frame(), Tag("2?,200")));

        Assert.Equal(4, Directory.GetFiles(dir.Path, "*.png").Length);
    }

    [Fact]
    public void A_repeated_identical_tag_is_not_saved_again()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);
        PingReading[] tag = [Make.Reading(PingReadKind.Unclear, raw: "1?,6?0")];

        Assert.NotNull(capture.Offer(Make.Frame(), tag));
        _now = _now.AddMinutes(5);
        Assert.Null(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: " 1?,6?0 ")]));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void A_different_raw_text_is_saved_after_30_seconds()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);

        Assert.NotNull(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: "1?,6?0")]));
        _now = _now.AddSeconds(30);
        Assert.NotNull(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: "?,420")]));
        Assert.Equal(4, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void A_duplicate_does_not_consume_the_30_second_gate()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);
        PingReading[] a = [Make.Reading(PingReadKind.Unclear, raw: "A?")];
        PingReading[] b = [Make.Reading(PingReadKind.Unclear, raw: "B?")];

        Assert.NotNull(capture.Offer(Make.Frame(), a));
        _now = _now.AddSeconds(30);
        Assert.Null(capture.Offer(Make.Frame(), a));      // duplicate: skipped, gate untouched
        Assert.NotNull(capture.Offer(Make.Frame(), b));   // so a new tag at the same moment is saved
    }

    [Fact]
    public void A_new_tag_blocked_by_the_gate_is_saved_later()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);

        Assert.NotNull(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: "A?")]));
        _now = _now.AddSeconds(5);
        Assert.Null(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: "B?")]));
        _now = _now.AddSeconds(30);
        Assert.NotNull(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, raw: "B?")]));
    }

    [Fact]
    public void Tags_without_raw_text_are_told_apart_by_bounds_to_8_px()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);
        PingReading Ship(int x) => Make.Reading(PingReadKind.Ship, bounds: new PixelRect(x, 100, 40, 10));

        Assert.NotNull(capture.Offer(Make.Frame(), [Ship(100)]));
        _now = _now.AddMinutes(1);
        Assert.Null(capture.Offer(Make.Frame(), [Ship(102)]));
        Assert.NotNull(capture.Offer(Make.Frame(), [Ship(300)]));
    }

    [Fact]
    public void Stops_at_50_files_and_deletes_nothing()
    {
        using var dir = new TempDir();
        var capture = new UnknownTagCapture(dir.Path, () => _now);

        var saves = 0;
        for (var i = 0; i < 40; i++)
        {
            if (capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, unknownIcon: true, raw: $"{i}?")]) is not null)
                saves++;
            _now = _now.AddMinutes(1);
        }

        Assert.Equal(UnknownTagCapture.MaxSaves, saves);
        Assert.Equal(UnknownTagCapture.MaxFiles / 2, UnknownTagCapture.MaxSaves);
        Assert.Equal(UnknownTagCapture.MaxFiles, Directory.GetFiles(dir.Path).Length);
        Assert.True(capture.IsFull);
    }

    [Fact]
    public void Files_already_in_the_folder_count_towards_the_cap()
    {
        using var dir = new TempDir();
        for (var i = 0; i < UnknownTagCapture.MaxFiles - 1; i++)
            File.WriteAllText(Path.Combine(dir.Path, $"old-{i}.png"), "x");
        var capture = new UnknownTagCapture(dir.Path, () => _now);

        Assert.Null(capture.Offer(Make.Frame(), [Make.Reading(PingReadKind.Unclear, unknownIcon: true)]));
        Assert.Equal(UnknownTagCapture.MaxFiles - 1, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void Capturing_reader_passes_readings_through_and_survives_a_failed_save()
    {
        var file = Path.Combine(Path.GetTempPath(), "MiningAppTests-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "not a folder");
        try
        {
            var capture = new UnknownTagCapture(file, () => _now);
            PingReading[] readings = [Make.Reading(PingReadKind.Unclear, unknownIcon: true)];
            var reader = new CapturingPingReader(new FixedPingReader(readings), capture);

            Assert.Same(readings, reader.Read(Make.Frame()));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private sealed class FixedPingReader(IReadOnlyList<PingReading> readings) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => readings;
    }
}

public class SettingsHubTests
{
    private static Settings Populated()
    {
        var s = new Settings
        {
            QualityThreshold = 650,
            CheckForUpdates = false,
            IncludePrereleases = true,
            SoundsOn = false,
            SpeakQuality = true,
            MaxMassKg = 9000,
            ShowSellValue = false,
            ShowRawRead = true,
            RefineryStation = "ARC-L1",
            OverlayOpacity = 0.6,
            MinReadableHeight = 1500,
            PriceMode = Mining.Core.Pricing.PriceMode.MarketOnly,
            FollowPanelDrift = false,
            ShowTopLine = false,
            ShowQualityRing = false,
            ShowBreakPill = false,
            AutoTrainingCapture = true,
            ReadRefineryTerminal = true,
            EditModeHotkey = "Ctrl+Shift+F5",
            MuteHotkey = "Alt+F9",
            ShareStats = true,
            ShareStatsConsentVersion = 1,
            StatsInstallId = "0123456789abcdef0123456789abcdef",
            StatsNoticeAtRocks = 55,
        };
        s.TargetOres.Add("Gold");
        s.QualityOverrides["Gold"] = 500;
        s.MethodBaseYields["Dinyx Solventation"] = 91;
        s.StationModifierOverrides["ARC-L1"] = new(StringComparer.OrdinalIgnoreCase) { ["Gold"] = 3 };
        s.Layouts[Settings.LayoutKey("m", "farTag")] = new ElementLayout(1.5, 10, -20);
        s.PanelPins["m"] = new PanelPin(new Mining.Core.Reading.PixelRect(1, 2, 300, 400), new Mining.Core.Reading.PixelRect(5, 6, 100, 10), 18,
            new Mining.Core.Reading.PixelRect(7, 8, 60, 12), 3840, 2160);
        return s;
    }

    [Fact]
    public void Clone_copies_every_property_deeply()
    {
        var original = Populated();
        var copy = SettingsCopy.Clone(original);

        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(copy));

        copy.TargetOres.Add("Bexalite");
        copy.StationModifierOverrides["ARC-L1"]["Gold"] = 99;
        copy.MethodBaseYields.Clear();
        Assert.DoesNotContain("Bexalite", original.TargetOres);
        Assert.Equal(3, original.StationModifierOverrides["ARC-L1"]["Gold"]);
        Assert.Single(original.MethodBaseYields);
        Assert.True(copy.TargetOres.Contains("gold"), "comparer kept");
    }

    [Fact]
    public void Snapshot_is_a_fresh_copy_and_only_changes_on_save()
    {
        Settings? persisted = null;
        var hub = new SettingsHub(Populated(), s => persisted = s);

        var a = hub.Snapshot();
        var b = hub.Snapshot();
        Assert.NotSame(a, b);
        Assert.NotSame(hub.Live, a);

        hub.Live.QualityThreshold = 100;
        Assert.Equal(650, hub.Snapshot().QualityThreshold);

        hub.Save(hub.Live);
        Assert.Equal(100, hub.Snapshot().QualityThreshold);
        Assert.Same(hub.Live, persisted);
    }

    [Fact]
    public void Save_drops_non_finite_numbers_before_persisting()
    {
        Settings? persisted = null;
        var hub = new SettingsHub(new Settings(), s => persisted = s);
        hub.Live.OverlayOpacity = double.NaN;
        hub.Live.MethodBaseYields["Ferron Exchange"] = double.PositiveInfinity;
        hub.Live.StationModifierOverrides["X"] = new() { ["Gold"] = double.NaN, ["Iron"] = 2 };

        hub.Save(hub.Live);

        Assert.NotNull(persisted);
        Assert.Equal(Settings.MaxOpacity, persisted.OverlayOpacity);
        Assert.Empty(persisted.MethodBaseYields);
        Assert.Equal(["Iron"], persisted.StationModifierOverrides["X"].Keys);
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "MiningAppTests-" + Guid.NewGuid().ToString("N"), "s.json"));
        store.Save(persisted); // would throw on NaN/Infinity
        Directory.Delete(Path.GetDirectoryName(store.FilePath)!, true);
    }

    [Fact]
    public void Save_drops_unusable_panel_pins()
    {
        var hub = new SettingsHub(new Settings(), _ => { });
        var good = Populated().PanelPins["m"];
        hub.Live.PanelPins["good"] = good;
        hub.Live.PanelPins["flat"] = good with { Bounds = new Mining.Core.Reading.PixelRect(0, 0, 0, 0) };
        hub.Live.PanelPins["null"] = null!;

        hub.Save(hub.Live);

        Assert.Equal(["good"], hub.Snapshot().PanelPins.Keys);
    }
}

public class ReadLoopTests
{
    [Fact]
    public async Task A_running_read_is_never_queued()
    {
        using var gate = new ManualResetEventSlim();
        var delivered = new List<OverlayState>();
        var calls = 0;
        var loop = new ReadLoop(() =>
        {
            Interlocked.Increment(ref calls);
            gate.Wait(TimeSpan.FromSeconds(5));
            return Make.State(EngineStatus.Active);
        }, s => { lock (delivered) delivered.Add(s); }, _ => { });

        Assert.True(loop.Pump());
        Assert.False(loop.Pump());
        Assert.False(loop.Pump());
        gate.Set();
        await loop.Current!.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);

        Assert.Equal(1, calls);
        lock (delivered) Assert.Single(delivered);
        Assert.True(loop.Pump());
        await loop.Current!.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_faulted_read_is_observed_and_reported()
    {
        var faulted = new TaskCompletionSource<Exception>();
        var loop = new ReadLoop(() => throw new InvalidOperationException("reader broke"), _ => { }, e => faulted.TrySetResult(e));

        Assert.True(loop.Pump());
        var ex = await faulted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("reader broke", ex.Message);
        await Task.Delay(50);
        Assert.True(loop.Pump(), "the scheduler is free again after a fault");
    }
}

public class ReaderSetupTests
{
    [Fact]
    public void Missing_template_folders_give_readers_and_warnings_not_a_crash()
    {
        using var dir = new TempDir();
        var setup = ReaderSetup.Load(new AppPaths(dir.Path), new Mining.Core.Health.ReaderHealth(), Mining.Core.Ores.OreCatalog.Default);

        Assert.NotNull(setup.PingReader);
        Assert.NotNull(setup.PanelReader);
        // Whether "digit set incomplete" is a warning depends on the glyph network beside the tests (with it, pings
        // still read); the status says so either way.
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Digits from your screenshots: none", StringComparison.Ordinal));
        Assert.Contains(setup.Warnings, w => w.Contains("no panel templates"));
        Assert.Null(setup.PanelReader.Read(Make.Frame()));
        Assert.Contains("missing", setup.Description);
    }

    [Fact]
    public void A_fixed_ui_height_is_passed_to_the_readers()
    {
        using var dir = new TempDir();
        var asked = new List<int>();
        var setup = ReaderSetup.Load(new AppPaths(dir.Path), new Mining.Core.Health.ReaderHealth(), Mining.Core.Ores.OreCatalog.Default,
            f => { asked.Add(f.Height); return 2160; });

        setup.PingReader.Read(Make.Frame());

        Assert.Equal([48], asked);
    }

    [Fact]
    public void A_corrupt_template_file_is_a_warning()
    {
        using var dir = new TempDir();
        var paths = new AppPaths(dir.Path);
        Directory.CreateDirectory(paths.DigitTemplates);
        File.WriteAllText(Path.Combine(paths.DigitTemplates, "bad-1.glyph"), "garbage");

        var setup = ReaderSetup.Load(paths, new Mining.Core.Health.ReaderHealth(), Mining.Core.Ores.OreCatalog.Default);

        Assert.Contains(setup.Warnings, w => w.Contains("could not load"));
    }
}

public class AppOptionsTests
{
    [Fact]
    public void No_arguments_is_live_mode()
    {
        var o = AppOptions.Parse([]);
        Assert.Null(o.ReplayFolder);
        Assert.Null(o.Error);
    }

    [Fact]
    public void Replay_takes_a_folder()
    {
        var o = AppOptions.Parse(["--replay", "fixtures/screens"]);
        Assert.Equal(Path.GetFullPath("fixtures/screens"), o.ReplayFolder);
    }

    [Fact]
    public void Replay_can_set_the_ui_height_of_its_screenshots()
    {
        var o = AppOptions.Parse(["--ui-height", "1440", "--replay", "x"]);
        Assert.Null(o.Error);
        Assert.Equal(1440, o.UiHeight);
    }

    [Fact]
    public void Replay_defaults_to_a_2160_ui_and_own_opts_out()
    {
        Assert.Equal(AppOptions.DefaultReplayUiHeight, AppOptions.Parse(["--replay", "x"]).UiHeight);
        Assert.Equal(2160, AppOptions.DefaultReplayUiHeight);

        var own = AppOptions.Parse(["--replay", "x", "--ui-height", "own"]);
        Assert.Null(own.Error);
        Assert.Null(own.UiHeight);

        Assert.Null(AppOptions.Parse([]).UiHeight); // live mode always uses the frame's own height
    }

    [Theory]
    [InlineData("--replay")]
    [InlineData("--bogus")]
    [InlineData("--ui-height", "2160")]
    [InlineData("--replay", "x", "--ui-height", "0")]
    [InlineData("--replay", "x", "--ui-height", "abc")]
    [InlineData("--replay", "x", "--ui-height")]
    public void Bad_arguments_give_an_error_not_a_crash(params string[] args)
    {
        var o = AppOptions.Parse(args);
        Assert.NotNull(o.Error);
        Assert.Null(o.ReplayFolder);
        Assert.Null(o.UiHeight);
    }
}

public class ReadingRecorderTests
{
    [Fact]
    public void The_saved_frame_and_reading_come_from_the_same_tick()
    {
        var frames = new Queue<Mining.Core.Pipeline.Frame?>([Make.Frame(10, 10), null, Make.Frame(20, 20)]);
        var source = new LastFrameSource(new QueueSource(frames));
        var n = 0;
        var recorder = new ReadingRecorder(source, () =>
        {
            var f = source.Capture();
            return Make.State(f is null ? EngineStatus.CannotCapture : EngineStatus.Active, detail: $"tick {++n}");
        });

        recorder.Tick();
        Assert.Equal((10, "tick 1"), (recorder.Last!.Frame.Width, recorder.Last.State.StatusDetail));

        recorder.Tick(); // nothing captured: keep the last pair, never pair the old frame with the new state
        Assert.Equal((10, "tick 1"), (recorder.Last!.Frame.Width, recorder.Last.State.StatusDetail));

        recorder.Tick();
        Assert.Equal((20, "tick 3"), (recorder.Last!.Frame.Width, recorder.Last.State.StatusDetail));
    }

    private sealed class QueueSource(Queue<Mining.Core.Pipeline.Frame?> frames) : IFrameSource
    {
        public Mining.Core.Pipeline.Frame? Capture() => frames.Dequeue();
    }
}

public class HotkeysTests
{
    private static HotkeyFailure MuteTaken() =>
        new(Hotkeys.Defaults.Single(b => b.Action == HotkeyAction.Mute), "is not available (another program may use it; Windows error 1409)");

    [Fact]
    public void Without_the_listener_failures_become_persistent_warnings_and_mute_points_to_the_checkbox()
    {
        var vm = new MainViewModel(() => new Mining.Core.Config.Settings(), _ => { }, Mining.Core.Ores.OreCatalog.Default);
        vm.HotkeyWarnings = Hotkeys.WarningLines([MuteTaken()], listenerProblem: "access denied");

        for (var i = 0; i < 20; i++)
            vm.Notify($"notice {i}");

        Assert.DoesNotContain(vm.Notices, n => n.Contains("Alt+Shift+M"));
        Assert.Contains("Alt+Shift+M (mute) is not available", vm.WarningText);
        Assert.Contains("Sounds checkbox", vm.WarningText);
        Assert.Contains("Keyboard listener not running (access denied): hotkeys do not work while the game has focus", vm.WarningText);
    }

    [Fact]
    public void With_the_listener_a_taken_combination_still_works_but_the_warning_says_the_other_program_reacts_too()
    {
        var lines = Hotkeys.WarningLines([MuteTaken()], listenerProblem: null);
        var line = Assert.Single(lines);
        Assert.Contains("Alt+Shift+M (mute) is not available", line);
        Assert.Contains("keyboard listener still catches it", line);
        Assert.Contains("other program reacts too", line);
        Assert.Empty(Hotkeys.WarningLines([], listenerProblem: null));
    }

    [Fact]
    public void Defaults_are_alt_shift_e_w_m_t()
    {
        Assert.Equal(["Alt+Shift+E", "Alt+Shift+W", "Alt+Shift+M", "Alt+Shift+T"], Hotkeys.Defaults.Select(d => d.Text));
    }

    [Fact]
    public void Failing_to_register_reports_and_never_throws()
    {
        using var hotkeys = new Hotkeys(new IntPtr(0x7FFF_FFF0)); // not a window
        var failures = hotkeys.RegisterDefaults();
        Assert.Equal(4, failures.Count);
        Assert.All(failures, f => Assert.Contains("Alt+Shift+", f.ToString()));
    }

    [Fact]
    public void Register_takes_the_configured_bindings()
    {
        using var hotkeys = new Hotkeys(new IntPtr(0x7FFF_FFF0)); // not a window: every one fails, and says which
        var bindings = HotkeySettings.Bindings(new Mining.Core.Config.Settings { MuteHotkey = "Ctrl+Shift+F7" });
        var failures = hotkeys.Register(bindings);
        Assert.Contains(failures, f => f.ToString().StartsWith("Ctrl+Shift+F7 (mute)", StringComparison.Ordinal));
    }

    [Fact]
    public void Wm_hotkey_raises_the_action()
    {
        using var hotkeys = new Hotkeys(new IntPtr(0x7FFF_FFF0));
        HotkeyAction? pressed = null;
        hotkeys.Pressed += a => pressed = a;

        Assert.True(hotkeys.HandleMessage(Hotkeys.WmHotkey, new IntPtr((int)HotkeyAction.ThatWasWrong)));
        Assert.Equal(HotkeyAction.ThatWasWrong, pressed);
        Assert.False(hotkeys.HandleMessage(0x0001, new IntPtr(1)));
    }
}

public class ReplayAlertsTests
{
    private static OverlayState WithAlert() =>
        Make.State(EngineStatus.Active) with { NewAlerts = [new Alert(AlertKind.TargetFound, "Savrilium", null)] };

    [Fact]
    public void Alerts_play_on_the_first_pass_through_the_folder()
    {
        var state = WithAlert();

        Assert.Same(state, ReplayAlerts.FirstPassOnly(state, pass: 0));
    }

    [Fact]
    public void Later_passes_keep_the_reading_but_drop_its_alerts()
    {
        var state = WithAlert();

        var later = ReplayAlerts.FirstPassOnly(state, pass: 1);

        Assert.Empty(later.NewAlerts);
        Assert.Equal(state with { NewAlerts = later.NewAlerts }, later);
    }

    [Fact]
    public void Replay_loop_sounds_each_alert_once_over_three_passes()
    {
        // Two screenshots held for two reads each; the first has a target. Three passes of the folder.
        var played = 0;
        var pass = 0;
        for (var tick = 0; tick < 12; tick++)
        {
            pass = tick / 4;
            var state = tick % 4 == 1 ? WithAlert() : Make.State(EngineStatus.Active); // the agreeing read of screenshot 1
            played += ReplayAlerts.FirstPassOnly(state, pass).NewAlerts.Count;
        }

        Assert.Equal(1, played);
        Assert.Equal(2, pass);
    }
}
