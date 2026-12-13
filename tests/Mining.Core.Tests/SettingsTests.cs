using Mining.Core.Config;
using Mining.Core.Pricing;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public SettingsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // ---- Round trip ----

    [Fact]
    public void SaveThenLoad_RoundTripsTargetsThresholdsAndLayouts()
    {
        var store = new SettingsStore(_path);
        var s = new Settings
        {
            QualityThreshold = 650,
            SoundsOn = false,
            SpeakQuality = true,
            ShowSellValue = false,
            ShowRawRead = true,
            RefineryStation = "Refinement Processing - MIC-L5",
            OverlayOpacity = 0.6,
            MinReadableHeight = 1400,
        };
        s.TargetOres.Add("Quantanium");
        s.TargetOres.Add("Bexalite");
        s.QualityOverrides["Gold"] = 500;
        s.MethodBaseYields["Ferron Exchange"] = 96;
        s.StationModifierOverrides["Refinement Center - Levski"] = new() { ["Gold"] = -3 };

        store.Save(s);
        var loaded = store.Load();

        Assert.Equal(4, loaded.Version);
        Assert.Equal(650, loaded.QualityThreshold);
        Assert.False(loaded.SoundsOn);
        Assert.True(loaded.SpeakQuality);
        Assert.False(loaded.ShowSellValue);
        Assert.True(loaded.ShowRawRead);
        Assert.Equal("Refinement Processing - MIC-L5", loaded.RefineryStation);
        Assert.Equal(96, loaded.MethodBaseYields["ferron exchange"]);
        Assert.Equal(-3, loaded.StationModifierOverrides["refinement center - levski"]["GOLD"]);
        Assert.Equal(0.6, loaded.OverlayOpacity);
        Assert.Equal(1400, loaded.MinReadableHeight);
        Assert.Equal(new[] { "Bexalite", "Quantanium" }, loaded.TargetOres.Order(StringComparer.Ordinal));
        Assert.Equal(500, loaded.QualityOverrides["Gold"]);
    }

    [Fact]
    public void Favourite_blueprints_round_trip_case_insensitive_and_keep_unknown_ids()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.FavouriteBlueprints.Add("AAAA-1111");
        s.FavouriteBlueprints.Add("zzzz-9999"); // not in any data file: kept anyway
        store.Save(s);

        var loaded = store.Load();

        Assert.Contains("aaaa-1111", loaded.FavouriteBlueprints);
        Assert.Contains("AAAA-1111", loaded.FavouriteBlueprints);
        Assert.Contains("zzzz-9999", loaded.FavouriteBlueprints);
        Assert.Equal(2, loaded.FavouriteBlueprints.Count);
    }

    [Fact]
    public void Blueprint_qualities_snap_by_default_and_a_freeform_choice_is_kept()
    {
        Assert.True(new Settings().SnapBlueprintQualities);

        var store = new SettingsStore(_path);
        store.Save(new Settings { SnapBlueprintQualities = false });
        Assert.False(store.Load().SnapBlueprintQualities);

        File.WriteAllText(_path, """{ "Version": 3, "TargetOres": ["Gold"] }"""); // a file from before the choice
        Assert.True(store.Load().SnapBlueprintQualities);
    }

    [Fact]
    public void Load_TargetsAndOverrides_AreCaseInsensitive()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.TargetOres.Add("Quantanium");
        s.QualityOverrides["Gold"] = 500;
        store.Save(s);

        var loaded = store.Load();

        Assert.Contains("QUANTANIUM", loaded.TargetOres);
        Assert.Contains("quantanium", loaded.TargetOres);
        Assert.Equal(500, loaded.QualityOverrides["GOLD"]);
    }

    [Fact]
    public void An_old_max_mass_setting_in_the_file_is_ignored()
    {
        File.WriteAllText(_path, """{ "qualityThreshold": 650, "maxMassKg": 5000 }""");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(650, loaded.QualityThreshold);
    }

    [Fact]
    public void An_install_saved_with_training_off_is_switched_on_once_and_then_its_choice_is_kept()
    {
        File.WriteAllText(_path, """{ "autoTrainingCapture": false, "sendFrames": false }""");
        var store = new SettingsStore(_path);
        var first = store.Load();
        Assert.True(first.AutoTrainingCapture);
        Assert.True(first.SendFrames);
        Assert.True(first.TrainingOptOutApplied);

        first.SendFrames = false; // the tester opts out
        store.Save(first);
        var again = store.Load();
        Assert.False(again.SendFrames);
        Assert.True(again.AutoTrainingCapture);
    }

    [Fact]
    public void A_missing_settings_file_gives_training_on()
    {
        var loaded = new SettingsStore(_path).Load();
        Assert.True(loaded.AutoTrainingCapture);
        Assert.True(loaded.SendFrames);
    }

    [Fact]
    public void Save_LeavesNoTempFileBehind_AndOverwritesExisting()
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings { QualityThreshold = 100 });
        store.Save(new Settings { QualityThreshold = 200 });

        Assert.Equal(200, store.Load().QualityThreshold);
        Assert.Equal(new[] { _path }, Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_CreatesMissingFolder()
    {
        var nested = Path.Combine(_dir, "MiningOverlay", "settings.json");
        var store = new SettingsStore(nested);

        store.Save(new Settings { QualityThreshold = 300 });

        Assert.Equal(300, store.Load().QualityThreshold);
    }

    // ---- Defaults and bad files ----

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(800, loaded.QualityThreshold);
        Assert.True(loaded.SoundsOn);
        Assert.False(loaded.SpeakQuality);
        Assert.True(loaded.ShowSellValue);
        Assert.False(loaded.ShowRawRead);
        Assert.Equal("Refinement Center - Levski", loaded.RefineryStation);
        Assert.Empty(loaded.MethodBaseYields);
        Assert.Empty(loaded.StationModifierOverrides);
        Assert.Equal(1.0, loaded.OverlayOpacity);
        Assert.Equal(1080, loaded.MinReadableHeight);
        Assert.Empty(loaded.TargetOres);
        Assert.Empty(loaded.QualityOverrides);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Load_CorruptJson_ReturnsDefaults_AndRenamesFileToBad()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 42, oops");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(800, loaded.QualityThreshold);
        Assert.True(loaded.SoundsOn);
        Assert.False(File.Exists(_path));
        Assert.Equal("{ \"qualityThreshold\": 42, oops", File.ReadAllText(_path + ".bad"));
    }

    [Fact]
    public void Load_CorruptJson_ReplacesOlderBadFile()
    {
        File.WriteAllText(_path + ".bad", "older");
        File.WriteAllText(_path, "not json at all");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(800, loaded.QualityThreshold);
        Assert.Equal("not json at all", File.ReadAllText(_path + ".bad"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{ \"qualityThreshold\": \"high\" }")]
    public void Load_UnusableJson_ReturnsDefaults(string content)
    {
        File.WriteAllText(_path, content);

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(800, loaded.QualityThreshold);
        Assert.True(File.Exists(_path + ".bad"));
    }

    // ---- Hand-edited enums ----

    [Theory]
    [InlineData("\"InGame\"", PriceMode.InGame)]
    [InlineData("\"ingame\"", PriceMode.InGame)]
    [InlineData("\"MARKETONLY\"", PriceMode.MarketOnly)]
    [InlineData("\"InGamePlusMarketWhenHigher\"", PriceMode.InGamePlusMarketWhenHigher)]
    [InlineData("2", PriceMode.MarketOnly)]
    [InlineData("0", PriceMode.InGame)]
    public void Load_PriceModeAsANameOrANumber_KeepsEveryOtherSetting(string written, PriceMode expected)
    {
        File.WriteAllText(_path, $"{{ \"qualityThreshold\": 900, \"priceMode\": {written} }}");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(expected, loaded.PriceMode);
        Assert.Equal(900, loaded.QualityThreshold);
        Assert.False(File.Exists(_path + ".bad"));
    }

    [Theory]
    [InlineData("\"Cheapest\"")]
    [InlineData("\"\"")]
    [InlineData("7")]
    public void Load_UnknownPriceMode_BecomesTheDefault_KeepsEveryOtherSetting(string written)
    {
        File.WriteAllText(_path, $"{{ \"qualityThreshold\": 900, \"priceMode\": {written} }}");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(PriceMode.InGamePlusMarketWhenHigher, loaded.PriceMode);
        Assert.Equal(900, loaded.QualityThreshold);
    }

    [Fact]
    public void Save_WritesThePriceModeByName()
    {
        new SettingsStore(_path).Save(new Settings { PriceMode = PriceMode.MarketOnly });

        Assert.Contains("\"priceMode\": \"MarketOnly\"", File.ReadAllText(_path));
        Assert.Equal(PriceMode.MarketOnly, new SettingsStore(_path).Load().PriceMode);
    }

    // ---- A failed load never loses the file ----

    [Fact]
    public void Save_AfterALockedFileFailedToLoad_KeepsABackupOfIt()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 123 }");
        var store = new SettingsStore(_path);
        Settings loaded;
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
            loaded = store.Load();
        Assert.Equal(800, loaded.QualityThreshold); // defaults: the file could not be read
        Assert.NotNull(store.LoadProblem);

        store.Save(new Settings { QualityThreshold = 700 });

        var backup = Assert.Single(Directory.GetFiles(_dir, "settings.json.unread-*.bak"));
        Assert.Equal("{ \"qualityThreshold\": 123 }", File.ReadAllText(backup));
        Assert.Equal(700, new SettingsStore(_path).Load().QualityThreshold);
    }

    [Fact]
    public void Save_AfterAFailedLoad_BacksUpOnlyOnce()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 123 }");
        var store = new SettingsStore(_path);
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
            store.Load();

        store.Save(new Settings { QualityThreshold = 700 });
        store.Save(new Settings { QualityThreshold = 600 });

        Assert.Single(Directory.GetFiles(_dir, "settings.json.unread-*.bak"));
    }

    [Fact]
    public void Save_AfterAFailedLoad_RefusesToOverwriteWhenNoBackupCanBeMade()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 123 }");
        var store = new SettingsStore(_path);
        using var held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
        store.Load();

        Assert.ThrowsAny<IOException>(() => store.Save(new Settings { QualityThreshold = 700 }));

        held.Dispose();
        Assert.Equal("{ \"qualityThreshold\": 123 }", File.ReadAllText(_path));
    }

    [Fact]
    public void Save_AfterACorruptFileCouldNotBeSetAside_KeepsABackupOfIt()
    {
        File.WriteAllText(_path, "not json");
        File.WriteAllText(_path + ".bad", "older");
        var store = new SettingsStore(_path);
        using (new FileStream(_path + ".bad", FileMode.Open, FileAccess.Read, FileShare.None))
            store.Load(); // the .bad file is held open: the corrupt file stays where it is
        Assert.True(File.Exists(_path));
        Assert.NotNull(store.LoadProblem);

        store.Save(new Settings());

        Assert.Equal("not json", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "settings.json.unread-*.bak"))));
    }

    [Fact]
    public void Save_AfterAGoodLoad_MakesNoBackup()
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings());
        store.Load();

        store.Save(new Settings { QualityThreshold = 700 });

        Assert.Null(store.LoadProblem);
        Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
    }

    [Fact]
    public void Load_NullCollections_BecomeEmpty()
    {
        File.WriteAllText(_path, "{ \"targetOres\": null, \"qualityOverrides\": null, \"layouts\": null, "
            + "\"methodBaseYields\": null, \"stationModifierOverrides\": { \"Refinement Center - Levski\": null }, "
            + "\"refineryStation\": null }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Empty(loaded.TargetOres);
        Assert.Empty(loaded.QualityOverrides);
        Assert.Empty(loaded.MethodBaseYields);
        Assert.Empty(loaded.StationModifierOverrides);
        Assert.Equal("Refinement Center - Levski", loaded.RefineryStation);
    }

    [Fact]
    public void Load_OldFileWithRefineryYieldPercent_StillLoads()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 650, \"refineryYieldPercent\": 87.5 }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(650, loaded.QualityThreshold);
        Assert.Equal("Refinement Center - Levski", loaded.RefineryStation);
        Assert.False(File.Exists(_path + ".bad"));
    }

    [Fact]
    public void Load_OldFileWithoutMinReadableHeight_DefaultsTo1080()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 650 }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(650, loaded.QualityThreshold);
        Assert.Equal(1080, loaded.MinReadableHeight);
    }

    [Fact]
    public void Load_AFileSavedWithTheOldDefaultOf2000_MovesTo1080_ButAChosenValueStays()
    {
        File.WriteAllText(_path, "{ \"minReadableHeight\": 2000 }");
        Assert.Equal(1080, new SettingsStore(_path).Load().MinReadableHeight);

        File.WriteAllText(_path, "{ \"version\": 3, \"minReadableHeight\": 1800 }");
        Assert.Equal(1800, new SettingsStore(_path).Load().MinReadableHeight);
    }

    [Fact]
    public void Load_NegativeMinReadableHeight_BecomesZero()
    {
        File.WriteAllText(_path, "{ \"minReadableHeight\": -5 }");

        Assert.Equal(0, new SettingsStore(_path).Load().MinReadableHeight);
    }

    [Theory]
    [InlineData(0.1, 0.3)]
    [InlineData(-2.0, 0.3)]
    [InlineData(1.7, 1.0)]
    [InlineData(0.5, 0.5)]
    public void Load_ClampsOpacity(double written, double expected)
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings { OverlayOpacity = written });

        Assert.Equal(expected, store.Load().OverlayOpacity);
    }

    [Theory]
    [InlineData(0.2, 0.5)]
    [InlineData(3.0, 1.5)]
    [InlineData(1.25, 1.25)]
    public void Load_ClampsPingSize(double written, double expected)
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings { PingSize = written });

        Assert.Equal(expected, store.Load().PingSize);
    }

    [Fact]
    public void PingSize_DefaultsToOne_InTheMiddleOfTheSlider()
    {
        Assert.Equal(1.0, new Settings().PingSize);
        Assert.Equal(1.0, Settings.ClampPingSize(double.NaN));
        Assert.Equal(1.0, (Settings.MinPingSize + Settings.MaxPingSize) / 2, 6);
    }

    [Theory]
    [InlineData(1.0, 0.75)]
    [InlineData(0.5, 0.375)]
    [InlineData(1.5, 1.125)]
    public void PingTagScale_IsThreeQuartersOfTheGameTextSizeAtOneHundredPercent(double pingSize, double scale)
    {
        Assert.Equal(scale, Settings.PingTagScale(pingSize), 6);
    }

    [Theory]
    [InlineData(1.0, 1.0)]   // never changed: moves to the new 100%
    [InlineData(0.8, 1.05)]  // chosen: keeps its size, 0.8 / 0.75 to the nearest 5%
    [InlineData(0.75, 1.0)]
    [InlineData(1.1, 1.45)]
    [InlineData(2.0, 1.5)]   // larger than the new top
    public void Load_MovesAVersion3PingSizeOntoTheNewScale(double old, double expected)
    {
        File.WriteAllText(_path, $$"""{ "Version": 3, "PingSize": {{old.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(expected, loaded.PingSize, 6);
        Assert.Equal(4, loaded.Version);
    }

    [Fact]
    public void Load_KeepsAVersion4PingSize()
    {
        File.WriteAllText(_path, """{ "Version": 4, "PingSize": 0.8 }""");

        Assert.Equal(0.8, new SettingsStore(_path).Load().PingSize, 6);
    }

    // ---- Sound volume ----

    [Fact]
    public void SoundVolume_DefaultsTo02_AndMissingFromOldFileDefaultsTo02()
    {
        Assert.Equal(0.2, new Settings().SoundVolume);
        Assert.Equal(0.2, new SettingsStore(_path).Load().SoundVolume);

        File.WriteAllText(_path, "{ \"qualityThreshold\": 650 }");
        Assert.Equal(0.2, new SettingsStore(_path).Load().SoundVolume);
    }

    [Theory]
    [InlineData("0.35", 0.35)]
    [InlineData("0.9", Settings.MaxSoundVolume)]
    [InlineData("7", Settings.MaxSoundVolume)]
    [InlineData("-0.4", 0.0)]
    [InlineData("0", 0.0)]
    public void Load_ClampsSoundVolume(string written, double expected)
    {
        File.WriteAllText(_path, $"{{ \"soundVolume\": {written} }}");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(expected, loaded.SoundVolume);
        Assert.False(File.Exists(_path + ".bad"));
    }

    [Theory]
    [InlineData(1.0, Settings.MaxSoundVolume)]
    [InlineData(-1.0, 0.0)]
    [InlineData(double.NaN, 0.2)]
    [InlineData(double.PositiveInfinity, Settings.MaxSoundVolume)]
    [InlineData(0.3, 0.3)]
    public void SoundVolume_ClampsOnSet(double set, double expected)
    {
        Assert.Equal(expected, new Settings { SoundVolume = set }.SoundVolume);
    }

    [Fact]
    public void SoundVolume_RoundTrips()
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings { SoundVolume = 0.33 });

        Assert.Equal(0.33, store.Load().SoundVolume);
    }

    [Fact]
    public void MaxSoundVolume_IsHalf()
    {
        Assert.Equal(0.5, Settings.MaxSoundVolume);
    }

    [Fact]
    public void Load_OverridesDifferingOnlyInCase_DoNotThrow()
    {
        File.WriteAllText(_path, "{ \"qualityOverrides\": { \"Gold\": 500, \"GOLD\": 600 } }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Single(loaded.QualityOverrides);
        Assert.Equal(600, loaded.QualityOverrides["gold"]);
    }

    [Fact]
    public void Load_ClampsQualityThresholds()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 5000, \"qualityOverrides\": { \"Gold\": -3 } }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(1000, loaded.QualityThreshold);
        Assert.Equal(0, loaded.QualityOverrides["Gold"]);
    }

    [Fact]
    public void Load_KeepsVersionAsWritten()
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings { Version = 7 });

        Assert.Equal(7, store.Load().Version);
    }

    // ---- PanelPin ----

    private static readonly PanelPin Pin = new(new PixelRect(2380, 900, 400, 300), new PixelRect(2400, 1100, 182, 10), 20,
        new PixelRect(2400, 1000, 80, 14), 3840, 2160);

    [Fact]
    public void PanelPin_IsUsable_NeedsRealRectsAPitchAndAFrame()
    {
        Assert.True(Pin.IsUsable);
        Assert.True((Pin with { Badge = null }).IsUsable);
        Assert.False((Pin with { RowPitch = 0 }).IsUsable);
        Assert.False((Pin with { FirstRow = null }).IsUsable);
        Assert.False((Pin with { FrameHeight = 0 }).IsUsable);
        Assert.False((Pin with { Bounds = new PixelRect(1, 1, 0, 4) }).IsUsable);
        Assert.False((Pin with { Badge = new PixelRect(1, 1, 4, -1) }).IsUsable);
    }

    [Fact]
    public void Break_mode_and_active_modules_round_trip_and_old_files_default_to_solo_counting_active()
    {
        var saved = new Settings { BreakMode = Mining.Core.Loadout.BreakMode.Crew, CountActiveModules = false };
        new SettingsStore(_path).Save(saved);

        var loaded = new SettingsStore(_path).Load();
        Assert.Equal(Mining.Core.Loadout.BreakMode.Crew, loaded.BreakMode);
        Assert.False(loaded.CountActiveModules);

        File.WriteAllText(_path, "{}");
        var old = new SettingsStore(_path).Load();
        Assert.Equal(Mining.Core.Loadout.BreakMode.Solo, old.BreakMode);
        Assert.True(old.CountActiveModules);
    }

    // ---- placement keys from 1.1 ----

    private const string OldPlacement =
        "\"layouts\": { \"DISPLAY1|farTag\": { \"scale\": 1.5 } }, "
        + "\"panelPins\": { \"A\": { \"bounds\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"firstRow\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"rowPitch\": 7, \"frameWidth\": 100, \"frameHeight\": 100 } }, "
        + "\"farTagPins\": { \"A\": { \"anchor\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"frameWidth\": 100, \"frameHeight\": 100 } }, "
        + "\"followPanelDrift\": false, \"editModeHotkey\": \"Alt+Shift+E\"";

    [Fact]
    public void OldPlacementKeysAreDroppedOnSave()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 700, " + OldPlacement + " }");
        var store = new SettingsStore(_path);

        var loaded = store.Load();
        Assert.Null(store.LoadProblem);
        Assert.Equal(700, loaded.QualityThreshold);

        store.Save(loaded);
        var text = File.ReadAllText(_path);
        foreach (var key in new[] { "layouts", "panelPins", "farTagPins", "followPanelDrift", "editModeHotkey" })
            Assert.DoesNotContain($"\"{key}\"", text);
    }

    [Fact]
    public void OldPlacementKeysWithJunkStillLoad()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 700, \"panelPins\": \"oops\", \"layouts\": [1, 2], \"farTagPins\": 5 }");
        var store = new SettingsStore(_path);

        var loaded = store.Load();

        Assert.Null(store.LoadProblem);
        Assert.Equal(700, loaded.QualityThreshold);
    }

    [Fact]
    public void Refinery_orders_are_read_on_a_new_install()
    {
        Assert.True(new Settings().ReadRefineryTerminal);
    }

    [Fact]
    public void A_version_one_file_with_the_reading_off_is_switched_on_once()
    {
        File.WriteAllText(_path, "{ \"version\": 1, \"readRefineryTerminal\": false }");

        var loaded = new SettingsStore(_path).Load();

        Assert.True(loaded.ReadRefineryTerminal);
        Assert.Equal(4, loaded.Version);
    }

    [Fact]
    public void The_resolution_gate_reads_1080p_frames_by_default() =>
        Assert.Equal(1080, new Settings().MinReadableHeight);

    [Fact]
    public void A_version_two_file_at_the_old_1440_moves_to_1080_once()
    {
        File.WriteAllText(_path, "{ \"version\": 2, \"minReadableHeight\": 1440 }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(1080, loaded.MinReadableHeight);
        Assert.Equal(4, loaded.Version);
    }

    [Fact]
    public void A_version_one_file_at_the_oldest_2000_moves_to_1080()
    {
        File.WriteAllText(_path, "{ \"version\": 1, \"minReadableHeight\": 2000 }");

        Assert.Equal(1080, new SettingsStore(_path).Load().MinReadableHeight);
    }

    [Fact]
    public void A_version_three_file_keeps_a_players_chosen_1440()
    {
        File.WriteAllText(_path, "{ \"version\": 3, \"minReadableHeight\": 1440 }");

        Assert.Equal(1440, new SettingsStore(_path).Load().MinReadableHeight);
    }

    [Fact]
    public void A_version_two_file_keeps_the_players_choice_to_turn_the_reading_off()
    {
        File.WriteAllText(_path, "{ \"version\": 2, \"readRefineryTerminal\": false }");

        Assert.False(new SettingsStore(_path).Load().ReadRefineryTerminal);
    }

    [Fact]
    public void A_file_with_the_retired_text_recognition_setting_loads_and_drops_it_on_save()
    {
        File.WriteAllText(_path, "{ \"version\": 3, \"useWindowsTextRecognition\": true, \"minReadableHeight\": 1440 }");

        var store = new SettingsStore(_path);
        var loaded = store.Load();
        Assert.Equal(1440, loaded.MinReadableHeight);
        store.Save(loaded);
        Assert.DoesNotContain("TextRecognition", File.ReadAllText(_path), StringComparison.OrdinalIgnoreCase);
        Assert.Null(typeof(Settings).GetProperty("UseWindowsTextRecognition"));
    }
}
