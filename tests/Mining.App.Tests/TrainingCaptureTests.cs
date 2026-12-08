using System.Text.Json;
using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;

namespace Mining.App.Tests;

public class TrainingHotkeyTests
{
    [Fact]
    public void Default_is_alt_shift_t_and_distinct_from_the_others()
    {
        Assert.Equal("Alt+Shift+T", HotkeySettings.Default(HotkeyAction.TrainingCapture));
        Assert.Equal("Alt+Shift+T", new Settings().TrainingCaptureHotkey);
        var bindings = HotkeySettings.Bindings(new Settings());
        Assert.Equal([HotkeyAction.EditMode, HotkeyAction.ThatWasWrong, HotkeyAction.Mute, HotkeyAction.TrainingCapture],
            bindings.Select(b => b.Action));
        Assert.Equal(bindings.Count, bindings.Select(b => b.Combo).Distinct().Count());
        Assert.Contains("Alt+Shift+T training capture", HotkeySettings.HintText(new Settings()));
    }

    [Fact]
    public void Tracker_fires_the_training_capture_once_per_press()
    {
        const uint LCtrl = 0xA2, LAlt = 0xA4, T = 0x54;
        var t = new HotkeyKeyTracker();
        t.SetBindings(HotkeySettings.Bindings(OldKeys.CtrlAlt()));
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        Assert.Equal(HotkeyAction.TrainingCapture, t.OnKey(T, true));
        Assert.Null(t.OnKey(T, true)); // auto-repeat
    }

    [Fact]
    public void Router_runs_one_press_seen_by_both_paths_once()
    {
        var r = new HotkeyRouter();
        Assert.True(r.Accept(HotkeyAction.TrainingCapture, HotkeySource.Listener, 1000));
        Assert.False(r.Accept(HotkeyAction.TrainingCapture, HotkeySource.Registered, 1010));
    }

    [Fact]
    public void Registered_message_id_maps_to_the_training_capture()
    {
        using var hotkeys = new Hotkeys(0);
        HotkeyAction? pressed = null;
        hotkeys.Pressed += a => pressed = a;
        Assert.True(hotkeys.HandleMessage(Hotkeys.WmHotkey, new IntPtr((int)HotkeyAction.TrainingCapture)));
        Assert.Equal(HotkeyAction.TrainingCapture, pressed);
    }

    [Fact]
    public void Sanitize_replaces_invalid_text_and_canonicalises()
    {
        var s = new Settings { TrainingCaptureHotkey = "shift+t" };
        HotkeySettings.Sanitize(s);
        Assert.Equal("Alt+Shift+T", s.TrainingCaptureHotkey);
        s.TrainingCaptureHotkey = " alt+ctrl+f8 ";
        HotkeySettings.Sanitize(s);
        Assert.Equal("Ctrl+Alt+F8", s.TrainingCaptureHotkey);
    }

    [Fact]
    public void An_older_settings_file_that_uses_ctrl_alt_t_keeps_its_hotkeys_and_training_moves()
    {
        var s = new Settings { MuteHotkey = "Alt+Shift+T", EditModeHotkey = "Alt+Shift+F8" };
        HotkeySettings.Sanitize(s);
        Assert.Equal("Alt+Shift+T", s.MuteHotkey);
        Assert.Equal("Alt+Shift+F8", s.EditModeHotkey);
        Assert.Equal("Alt+Shift+F9", s.TrainingCaptureHotkey);
    }

    [Fact]
    public void TryChange_refuses_a_combination_another_action_uses()
    {
        var s = new Settings();
        var error = HotkeySettings.TryChange(s, HotkeyAction.TrainingCapture, "Alt+Shift+M");
        Assert.Contains("mute", error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Alt+Shift+T", s.TrainingCaptureHotkey);
        error = HotkeySettings.TryChange(s, HotkeyAction.Mute, "Alt+Shift+T");
        Assert.Contains("training capture", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Ctrl+C")] // reserved
    [InlineData("Shift+T")] // Shift alone
    [InlineData("T")]
    [InlineData("Alt+Shift+E")] // edit overlay
    public void View_model_refuses_bad_training_hotkeys(string text)
    {
        var settings = new Settings();
        var saved = new List<Settings>();
        var vm = new MainViewModel(() => settings, saved.Add, OreCatalog.Default);
        vm.TrainingCaptureHotkeyText = text;
        Assert.Equal("Alt+Shift+T", settings.TrainingCaptureHotkey);
        Assert.Empty(saved);
        Assert.Contains(vm.Notices, n => n.Contains("not changed"));
    }

    [Fact]
    public void View_model_accepts_a_good_training_hotkey_and_reregisters()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var changed = 0;
        vm.HotkeysChanged += () => changed++;
        vm.TrainingCaptureHotkeyText = "ctrl+shift+f8";
        Assert.Equal("Ctrl+Shift+F8", settings.TrainingCaptureHotkey);
        Assert.Equal(1, changed);
    }
}

public class TrainingSettingsTests
{
    [Fact]
    public void Defaults()
    {
        var s = new Settings();
        Assert.Equal("argo", s.TrainingManufacturer);
        Assert.Equal(86, s.TrainingFov);
        Assert.Equal(Mining.Core.Training.TrainingCapture.DefaultFolder, s.TrainingFolder);
    }

    [Fact]
    public void Round_trip_through_settings_json()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        store.Save(new Settings { TrainingCaptureHotkey = "Ctrl+Alt+F8", TrainingManufacturer = "drake", TrainingFov = 86, TrainingFolder = @"D:\samples" });

        var text = File.ReadAllText(store.FilePath);
        Assert.Contains("\"trainingCaptureHotkey\": \"Ctrl+Alt+F8\"", text);
        Assert.Contains("\"trainingManufacturer\": \"drake\"", text);
        Assert.Contains("\"trainingFov\": 86", text);
        Assert.Contains("trainingFolder", text);

        var hub = new SettingsHub(store.Load(), _ => { });
        Assert.Equal("Ctrl+Alt+F8", hub.Live.TrainingCaptureHotkey);
        Assert.Equal("drake", hub.Live.TrainingManufacturer);
        Assert.Equal(86, hub.Live.TrainingFov);
        Assert.Equal(@"D:\samples", hub.Live.TrainingFolder);
        var copy = hub.Snapshot();
        Assert.Equal(("drake", 86, @"D:\samples", "Ctrl+Alt+F8"),
            (copy.TrainingManufacturer, copy.TrainingFov, copy.TrainingFolder, copy.TrainingCaptureHotkey));
    }

    [Fact]
    public void Invalid_values_on_disk_fall_back_to_the_defaults()
    {
        var s = new Settings { TrainingManufacturer = "rsi", TrainingFov = 200, TrainingFolder = "  " };
        SettingsValidation.Sanitize(s);
        Assert.Equal("argo", s.TrainingManufacturer);
        Assert.Equal(86, s.TrainingFov);
        Assert.Equal(Mining.Core.Training.TrainingCapture.DefaultFolder, s.TrainingFolder);

        s = new Settings { TrainingManufacturer = " GATAC " };
        SettingsValidation.Sanitize(s);
        Assert.Equal("gatac", s.TrainingManufacturer);
    }

    [Theory]
    [InlineData("50", 50)]
    [InlineData("140", 140)]
    [InlineData(" 90 ", 90)]
    public void View_model_accepts_a_fov_of_50_to_140(string text, int fov)
    {
        var settings = new Settings();
        var saved = new List<Settings>();
        var vm = new MainViewModel(() => settings, saved.Add, OreCatalog.Default);
        vm.TrainingFovText = text;
        Assert.Equal(fov, settings.TrainingFov);
        Assert.Single(saved);
        Assert.Contains($"fov{fov}-", vm.TrainingNameText);
    }

    [Theory]
    [InlineData("49")]
    [InlineData("141")]
    [InlineData("90.5")]
    [InlineData("abc")]
    [InlineData("")]
    public void View_model_refuses_a_fov_outside_50_to_140(string text)
    {
        var settings = new Settings();
        var saved = new List<Settings>();
        var vm = new MainViewModel(() => settings, saved.Add, OreCatalog.Default);
        vm.TrainingFovText = text;
        Assert.Equal(86, settings.TrainingFov);
        Assert.Equal("86", vm.TrainingFovText);
        Assert.Empty(saved);
        Assert.Contains(vm.Notices, n => n.Contains("FOV") && n.Contains("not changed"));
    }

    [Fact]
    public void View_model_manufacturer_and_folder()
    {
        // The choice counts only while the Loadout ship's name gives no maker; a gear-table ship would override it.
        var settings = new Settings { LoadoutShip = "Unnamed hull" };
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        Assert.Equal(["argo", "gatac", "misc", "drake"], vm.TrainingManufacturers);
        vm.TrainingManufacturer = "misc";
        Assert.Equal("misc", settings.TrainingManufacturer);
        Assert.Contains("misc-fov86-", vm.TrainingNameText);
        vm.TrainingManufacturer = "rsi";
        Assert.Equal("misc", settings.TrainingManufacturer);

        vm.TrainingFolder = @"D:\train";
        Assert.Equal(@"D:\train", settings.TrainingFolder);
        vm.TrainingFolder = "relative";
        Assert.Equal(@"D:\train", settings.TrainingFolder);
        Assert.Contains(vm.Notices, n => n.Contains("not changed"));
    }

    [Fact]
    public void Status_line_shows_the_last_training_result()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
        Assert.Equal("", vm.TrainingStatusText);
        vm.ShowTrainingResult(TrainingCaptureResult.Saved(@"C:\t\argo-fov116-0001.png"));
        Assert.Equal("Training capture: Saved argo-fov116-0001.png", vm.TrainingStatusText);
        vm.ShowTrainingResult(TrainingCaptureResult.NotSaved("no frame yet"));
        Assert.Equal("Training capture: not saved, no frame yet", vm.TrainingStatusText);
        Assert.Contains(vm.Notices, n => n.Contains("no frame yet"));
    }
}

public class TrainingCaptureSaverTests
{
    private static readonly DateTime Utc = new(2026, 12, 3, 21, 14, 5, 120, DateTimeKind.Utc);

    private static TrainingCaptureSaver Saver() => new(() => Utc, "1.2.3+abc123");

    private static TrainingCaptureRequest Request(string folder, CapturedReading? last, OverlayState? latest = null,
        IReadOnlyList<PingReading>? readings = null) =>
        new(last, latest ?? last?.State, readings, folder, "gatac", 86, 1.0, @"\\.\DISPLAY2");

    private static PingView Ping(PingState state, int? number, PixelRect bounds, string? raw) =>
        new(new PingResult(state, bounds, number, [], raw), new Mining.Core.Overlay.TagView(Mining.Core.Overlay.TagKind.Resource, "x"));

    [Fact]
    public void No_frame_yet_gives_a_reason_and_writes_nothing()
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "raw");
        var result = Saver().Capture(Request(folder, null));
        Assert.False(result.Ok);
        Assert.Contains("no frame yet", result.Text);
        Assert.False(Directory.Exists(folder));
    }

    [Theory]
    [InlineData(EngineStatus.GameNotFocused)]
    [InlineData(EngineStatus.CannotCapture)]
    public void Game_not_on_screen_gives_a_reason_and_writes_nothing(EngineStatus latest)
    {
        using var dir = new TempDir();
        var last = new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active));
        var result = Saver().Capture(Request(dir.Path, last, Make.State(latest)));
        Assert.False(result.Ok);
        Assert.Contains("game not on screen", result.Text);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void An_unwritable_folder_gives_a_reason()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a-file");
        File.WriteAllText(file, "x");
        var last = new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active));
        var result = Saver().Capture(Request(Path.Combine(file, "raw"), last));
        Assert.False(result.Ok);
        Assert.Contains("folder not writable", result.Text);
    }

    [Fact]
    public void Saves_the_png_and_a_sidecar_with_what_was_read()
    {
        using var dir = new TempDir();
        var frame = Make.Frame(64, 48);
        var bounds = new PixelRect(10, 12, 30, 8);
        var panelReading = new PanelReading(new PixelRect(1, 2, 3, 4), 8125, 12.5, 3.25, Badge.Easy, new PixelRect(0, 0, 1, 1), 31.5,
            [new CompositionRow(42.5, "IRON (ORE)", 512, new PixelRect(0, 0, 1, 1))], 0.82);
        var state = Make.State(EngineStatus.Active, pings: [Ping(PingState.Match, 7200, bounds, "7200")],
            panel: new PanelView(panelReading, new PanelValidation(false, "mass unreadable"), null, []));
        var readings = new List<PingReading>
        {
            new(PingReadKind.Number, bounds, 7200, "7200", 0.93),
            new(PingReadKind.Unclear, new PixelRect(40, 30, 10, 6), null, "7?00", 0.4, Reason: "possible untrained digit"),
        };

        var result = Saver().Capture(Request(dir.Path, new CapturedReading(frame, state), readings: readings));

        Assert.True(result.Ok, result.Text);
        Assert.Equal(Path.Combine(dir.Path, "gatac-fov86-0001.png"), result.Path);
        var loaded = FrameLoader.FromPng(result.Path!);
        Assert.Equal((64, 48), (loaded.Width, loaded.Height));
        Assert.Equal(frame.Bgra[..4], loaded.Bgra[..4]);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.Path, "gatac-fov86-0001.json")));
        var root = doc.RootElement;
        Assert.Equal("2026-12-03T21:14:05.1200000Z", root.GetProperty("savedAtUtc").GetString());
        Assert.Equal(64, root.GetProperty("frameWidth").GetInt32());
        Assert.Equal(48, root.GetProperty("frameHeight").GetInt32());
        Assert.Equal(1.0, root.GetProperty("uiScale").GetDouble());
        Assert.Equal(@"\\.\DISPLAY2", root.GetProperty("monitor").GetString());
        Assert.Equal("gatac", root.GetProperty("manufacturer").GetString());
        Assert.Equal(86, root.GetProperty("fov").GetInt32());
        Assert.Equal("1.2.3+abc123", root.GetProperty("appVersion").GetString());
        Assert.Equal("Active", root.GetProperty("status").GetString());

        var raw = root.GetProperty("pingReadings");
        Assert.Equal(2, raw.GetArrayLength());
        Assert.Equal("Number", raw[0].GetProperty("kind").GetString());
        Assert.Equal(7200, raw[0].GetProperty("number").GetInt32());
        Assert.Equal(10, raw[0].GetProperty("bounds").GetProperty("x").GetInt32());
        Assert.Equal("Unclear", raw[1].GetProperty("kind").GetString());
        Assert.Equal("possible untrained digit", raw[1].GetProperty("reason").GetString());

        var pings = root.GetProperty("pings");
        Assert.Equal("Match", pings[0].GetProperty("state").GetString());
        Assert.Equal(7200, pings[0].GetProperty("number").GetInt32());
        Assert.Equal(12, pings[0].GetProperty("bounds").GetProperty("y").GetInt32());

        var panel = root.GetProperty("panel");
        Assert.Equal(8125, panel.GetProperty("massKg").GetDouble());
        Assert.Equal("Easy", panel.GetProperty("badge").GetString());
        Assert.False(panel.GetProperty("valid").GetBoolean());
        Assert.Equal("mass unreadable", panel.GetProperty("reason").GetString());
        Assert.Equal("IRON (ORE)", panel.GetProperty("rows")[0].GetProperty("oreText").GetString());
    }

    [Fact]
    public void A_second_capture_takes_the_next_number_and_leaves_the_first_unchanged()
    {
        using var dir = new TempDir();
        var last = new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active));
        var first = Saver().Capture(Request(dir.Path, last));
        var before = File.ReadAllBytes(first.Path!);
        var second = Saver().Capture(Request(dir.Path, new CapturedReading(Make.Frame(32, 16), Make.State(EngineStatus.Active))));
        Assert.Equal(Path.Combine(dir.Path, "gatac-fov86-0002.png"), second.Path);
        Assert.Equal(before, File.ReadAllBytes(first.Path!));
    }

    [Fact]
    public void Without_reader_output_the_sidecar_still_names_the_frame()
    {
        using var dir = new TempDir();
        var result = Saver().Capture(Request(dir.Path, new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active))));
        Assert.True(result.Ok);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(result.Path!, ".json")));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("pingReadings").ValueKind);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("panel").ValueKind);
    }

    [Fact]
    public void The_sidecar_says_whether_the_ping_readers_output_was_recorded()
    {
        using var dir = new TempDir();
        var last = new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active));
        var with = Saver().Capture(Request(dir.Path, last, readings: []));
        var without = Saver().Capture(Request(dir.Path, last));

        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(with.Path!, ".json"))))
        {
            Assert.True(doc.RootElement.GetProperty("pingReadingsAvailable").GetBoolean());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("pingReadingsNote").ValueKind);
            Assert.Equal(0, doc.RootElement.GetProperty("pingReadings").GetArrayLength()); // none on screen, not unknown
        }
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(without.Path!, ".json"))))
        {
            Assert.False(doc.RootElement.GetProperty("pingReadingsAvailable").GetBoolean());
            Assert.Contains("not recorded", doc.RootElement.GetProperty("pingReadingsNote").GetString());
        }
    }

    [Fact]
    public void A_sidecar_failure_keeps_the_good_png_and_says_so()
    {
        using var dir = new TempDir();
        var frame = Make.Frame();
        // A ping without a result makes building the sidecar throw.
        var broken = Make.State(EngineStatus.Active, pings: [new PingView(null!, new Mining.Core.Overlay.TagView(Mining.Core.Overlay.TagKind.Resource, "x"))]);

        var result = Saver().Capture(Request(dir.Path, new CapturedReading(frame, broken)));

        Assert.True(result.Ok);
        Assert.Equal(Path.Combine(dir.Path, "gatac-fov86-0001.png"), result.Path);
        Assert.Equal((frame.Width, frame.Height), (FrameLoader.FromPng(result.Path!).Width, FrameLoader.FromPng(result.Path!).Height));
        Assert.Contains("sidecar not written", result.Text);
        Assert.StartsWith("Saved gatac-fov86-0001.png", result.Text);
        Assert.False(File.Exists(Path.Combine(dir.Path, "gatac-fov86-0001.json"))); // no half-written sidecar
        // The number stays used: the next capture is 0002, never a second 0001.
        var next = Saver().Capture(Request(dir.Path, new CapturedReading(frame, Make.State(EngineStatus.Active))));
        Assert.Equal(Path.Combine(dir.Path, "gatac-fov86-0002.png"), next.Path);
    }

    [Fact]
    public void A_folder_the_user_may_not_write_to_reports_folder_not_writable()
    {
        using var dir = new TempDir();
        var locked = new DirectoryInfo(Path.Combine(dir.Path, "locked"));
        locked.Create();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(me,
            System.Security.AccessControl.FileSystemRights.CreateFiles | System.Security.AccessControl.FileSystemRights.CreateDirectories,
            System.Security.AccessControl.AccessControlType.Deny);
        var acl = locked.GetAccessControl();
        acl.AddAccessRule(deny);
        locked.SetAccessControl(acl);
        try
        {
            var result = Saver().Capture(Request(locked.FullName, new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active))));
            Assert.False(result.Ok);
            Assert.Contains("folder not writable", result.Text);
            Assert.Empty(locked.GetFileSystemInfos());
        }
        finally
        {
            acl = locked.GetAccessControl();
            acl.RemoveAccessRule(deny);
            locked.SetAccessControl(acl);
        }
    }

    [Fact]
    public void Recording_ping_reader_still_knows_the_previous_frame_while_the_next_is_read()
    {
        var first = Make.Frame();
        var second = Make.Frame();
        IReadOnlyList<PingReading> readings = [Make.Reading(PingReadKind.Number, number: 7200)];
        var reader = new RecordingPingReader(new FixedPings(readings));
        reader.Read(first);
        reader.Read(second); // the next tick has read, but the recorder may still hold the first pair
        Assert.Same(readings, reader.ReadingsFor(first));
        Assert.Same(readings, reader.ReadingsFor(second));
    }

    [Fact]
    public void Recording_ping_reader_remembers_the_readings_of_the_frame()
    {
        var frame = Make.Frame();
        IReadOnlyList<PingReading> readings = [Make.Reading(PingReadKind.Number, number: 7200)];
        var reader = new RecordingPingReader(new FixedPings(readings));
        Assert.Null(reader.ReadingsFor(frame));
        reader.Read(frame);
        Assert.Same(readings, reader.ReadingsFor(frame));
        Assert.Null(reader.ReadingsFor(Make.Frame()));
    }

    [Fact]
    public void A_refinery_capture_keeps_the_panels_bars_and_kinds_in_its_sidecar()
    {
        using var dir = new TempDir();
        var state = Make.State(EngineStatus.Active);
        IReadOnlyList<Mining.Core.Refining.RefineryBar> bars =
            [new(new PixelRect(7, 9, 40, 3), Mining.Core.Refining.RefineryPanelKind.Processing)];
        var request = new TrainingCaptureRequest(new CapturedReading(Make.Frame(64, 48), state), state, null,
            Path.Combine(dir.Path, "auto"), "argo", 86, 1.0, null, "setting", "refinery terminal", bars);

        var result = Saver().Capture(request);

        Assert.True(result.Ok, result.Text);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(result.Path!, ".json")));
        var panel = Assert.Single(doc.RootElement.GetProperty("refinery").EnumerateArray());
        Assert.Equal("Processing", panel.GetProperty("kind").GetString());
        Assert.Equal(7, panel.GetProperty("bounds").GetProperty("x").GetInt32());
        Assert.Equal(40, panel.GetProperty("bounds").GetProperty("width").GetInt32());
    }

    [Fact]
    public void An_automatic_capture_says_why_it_was_hard_and_keeps_the_raw_look()
    {
        using var dir = new TempDir();
        var box = new PixelRect(10, 12, 30, 8);
        var look = new PanelReading(box, 21632, 10, 12.5, Badge.Easy, box, 20.5, [new CompositionRow(100, "GOLD (ORE)", 500, box)], 0.9) { Seat = 'A' };
        var state = Make.State(EngineStatus.Active) with { Doubt = new ReadDoubt(ReadDoubt.Corrected, look) };
        var request = new TrainingCaptureRequest(new CapturedReading(Make.Frame(64, 48), state), state, null,
            Path.Combine(dir.Path, "auto"), "gatac", 86, 1.0, null, "seat", ReadDoubt.Corrected);

        var result = Saver().Capture(request);

        Assert.True(result.Ok, result.Text);
        Assert.Equal(Path.Combine(dir.Path, "auto", "gatac-fov86-0001.png"), result.Path);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.Path, "auto", "gatac-fov86-0001.json")));
        var root = doc.RootElement;
        Assert.Equal("seat", root.GetProperty("manufacturerSource").GetString());
        Assert.Equal("corrected", root.GetProperty("auto").GetString());
        Assert.Equal("A", root.GetProperty("look").GetProperty("seat").GetString());
        Assert.Equal(21632, root.GetProperty("look").GetProperty("massKg").GetDouble());
    }

    [Fact]
    public void A_key_press_capture_leaves_the_automatic_fields_empty()
    {
        using var dir = new TempDir();
        var last = new CapturedReading(Make.Frame(), Make.State(EngineStatus.Active));
        var result = Saver().Capture(Request(dir.Path, last));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(result.Path!, ".json")));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("auto").ValueKind);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("look").ValueKind);
    }

    [Fact]
    public void Training_is_opt_out_but_sending_still_waits_for_consent()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        Assert.True(vm.AutoTrainingCapture);
        Assert.True(settings.SendFrames);
        Assert.False(vm.SendFrames);          // no consent yet, so the switch reads off
        Assert.True(vm.NeedsUploadConsent);
        vm.AcceptUploadConsent();
        Assert.True(vm.SendFrames);
        Assert.False(vm.NeedsUploadConsent);

        var declined = new Settings();
        var vm2 = new MainViewModel(() => declined, _ => { }, OreCatalog.Default);
        vm2.DeclineUploadConsent();
        Assert.False(declined.SendFrames);
        Assert.False(vm2.NeedsUploadConsent);
    }

    [Fact]
    public void The_automatic_capture_line_counts_saves()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        vm.AutoTrainingCapture = false;
        Assert.False(settings.AutoTrainingCapture);
        vm.AutoTrainingCapture = true;
        Assert.True(settings.AutoTrainingCapture);

        vm.RecordAutoCapture(TrainingCaptureResult.Saved(@"C:\x\auto\gatac-fov86-0001.png"), "corrected", full: false);
        vm.RecordAutoCapture(TrainingCaptureResult.Saved(@"C:\x\auto\gatac-fov86-0002.png"), "unclear ping", full: false);
        Assert.StartsWith("Auto capture: 2 frames saved this session", vm.AutoCaptureText);
        Assert.Contains("(unclear ping)", vm.AutoCaptureText);
        Assert.Empty(vm.Notices);
    }

    [Fact]
    public void Open_auto_folder_reveals_the_auto_folder_and_makes_it_when_missing()
    {
        using var dir = new TempDir();
        var settings = new Settings { TrainingFolder = dir.Path };
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var revealed = new List<string>();
        vm.RevealRequested = revealed.Add;

        vm.OpenAutoFolderCommand.Execute(null);

        var auto = Path.Combine(dir.Path, "auto");
        Assert.Equal([auto], revealed);
        Assert.True(Directory.Exists(auto));
    }

    [Fact]
    public void Make_zip_reveals_the_zip_and_says_how_many_frames_it_holds()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "auto"));
        File.WriteAllText(Path.Combine(dir.Path, "auto", "argo-fov86-0001.png"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "auto", "argo-fov86-0001.json"), "{}");
        var settings = new Settings { TrainingFolder = dir.Path };
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var revealed = new List<string>();
        vm.RevealRequested = revealed.Add;

        vm.MakeAutoZipCommand.Execute(null);

        var zip = Assert.Single(revealed);
        Assert.StartsWith(Path.Combine(dir.Path, "auto-frames-"), zip);
        Assert.True(File.Exists(zip));
        Assert.Contains("1 frame", vm.AutoZipText);
    }

    [Fact]
    public void Make_zip_with_no_frames_says_so_and_reveals_nothing()
    {
        using var dir = new TempDir();
        var settings = new Settings { TrainingFolder = dir.Path };
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var revealed = new List<string>();
        vm.RevealRequested = revealed.Add;

        vm.MakeAutoZipCommand.Execute(null);

        Assert.Empty(revealed);
        Assert.Contains("no frames", vm.AutoZipText);
    }

    private sealed class FixedPings(IReadOnlyList<PingReading> readings) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => readings;
    }
}
