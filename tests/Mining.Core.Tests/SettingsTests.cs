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
            MaxMassKg = 25000,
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
        s.Layouts[$"DISPLAY1|{OverlayElements.FarTag}"] = new ElementLayout(1.5, 10, -20);
        s.Layouts[$"DISPLAY2|{OverlayElements.BreakPill}"] = new ElementLayout(0.8, -5, 7);

        store.Save(s);
        var loaded = store.Load();

        Assert.Equal(1, loaded.Version);
        Assert.Equal(650, loaded.QualityThreshold);
        Assert.False(loaded.SoundsOn);
        Assert.True(loaded.SpeakQuality);
        Assert.Equal(25000, loaded.MaxMassKg);
        Assert.False(loaded.ShowSellValue);
        Assert.True(loaded.ShowRawRead);
        Assert.Equal("Refinement Processing - MIC-L5", loaded.RefineryStation);
        Assert.Equal(96, loaded.MethodBaseYields["ferron exchange"]);
        Assert.Equal(-3, loaded.StationModifierOverrides["refinement center - levski"]["GOLD"]);
        Assert.Equal(0.6, loaded.OverlayOpacity);
        Assert.Equal(1400, loaded.MinReadableHeight);
        Assert.Equal(new[] { "Bexalite", "Quantanium" }, loaded.TargetOres.Order(StringComparer.Ordinal));
        Assert.Equal(500, loaded.QualityOverrides["Gold"]);
        Assert.Equal(new ElementLayout(1.5, 10, -20), loaded.LayoutFor("DISPLAY1", OverlayElements.FarTag));
        Assert.Equal(new ElementLayout(0.8, -5, 7), loaded.LayoutFor("DISPLAY2", OverlayElements.BreakPill));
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
    public void Load_NullMaxMass_StaysNull()
    {
        var store = new SettingsStore(_path);
        store.Save(new Settings());

        Assert.Null(store.Load().MaxMassKg);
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
        Assert.Null(loaded.MaxMassKg);
        Assert.True(loaded.ShowSellValue);
        Assert.False(loaded.ShowRawRead);
        Assert.Equal("Refinement Center - Levski", loaded.RefineryStation);
        Assert.Empty(loaded.MethodBaseYields);
        Assert.Empty(loaded.StationModifierOverrides);
        Assert.Equal(1.0, loaded.OverlayOpacity);
        Assert.Equal(2000, loaded.MinReadableHeight);
        Assert.Empty(loaded.TargetOres);
        Assert.Empty(loaded.QualityOverrides);
        Assert.Empty(loaded.Layouts);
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
        Assert.Empty(loaded.Layouts);
        Assert.Empty(loaded.MethodBaseYields);
        Assert.Empty(loaded.StationModifierOverrides);
        Assert.Equal("Refinement Center - Levski", loaded.RefineryStation);
        Assert.Equal(new ElementLayout(), loaded.LayoutFor("DISPLAY1", OverlayElements.TopLine));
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
    public void Load_OldFileWithoutMinReadableHeight_DefaultsTo2000()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 650 }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Equal(650, loaded.QualityThreshold);
        Assert.Equal(2000, loaded.MinReadableHeight);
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
    public void Load_ClampsStoredLayouts()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.Layouts[$"DISPLAY1|{OverlayElements.CloseNotes}"] = new ElementLayout(4.0, 5000, -5000);
        store.Save(s);

        Assert.Equal(new ElementLayout(3.0, 1200, -1200), store.Load().LayoutFor("DISPLAY1", OverlayElements.CloseNotes));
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

    // ---- ElementLayout ----

    [Fact]
    public void Clamped_OutOfRange_IsPulledToLimits()
    {
        Assert.Equal(new ElementLayout(3.0, 1200, -1200), new ElementLayout(4.0, 5000, -5000).Clamped());
    }

    [Fact]
    public void Clamped_SmallScale_Is075()
    {
        Assert.Equal(new ElementLayout(0.75, 0, 0), new ElementLayout(0.1, 0, 0).Clamped());
    }

    [Fact]
    public void Clamped_InRange_IsUnchanged()
    {
        var layout = new ElementLayout(1.25, -150, 199);

        Assert.Equal(layout, layout.Clamped());
    }

    [Fact]
    public void Clamped_NaNScale_IsDefaultScale()
    {
        Assert.Equal(1.0, new ElementLayout(double.NaN, 0, 0).Clamped().Scale);
    }

    // ---- LayoutFor ----

    [Fact]
    public void LayoutFor_UnknownKey_ReturnsDefault()
    {
        var s = new Settings();

        Assert.Equal(new ElementLayout(), s.LayoutFor("DISPLAY9", OverlayElements.TopLine));
    }

    [Fact]
    public void LayoutFor_UsesMonitorPipeElementKey()
    {
        var s = new Settings();
        s.Layouts["MON-A|farTag"] = new ElementLayout(1.2, 3, 4);

        Assert.Equal(new ElementLayout(1.2, 3, 4), s.LayoutFor("MON-A", OverlayElements.FarTag));
        Assert.Equal(new ElementLayout(), s.LayoutFor("MON-B", OverlayElements.FarTag));
    }

    // ---- Panel pins ----

    private static readonly PanelPin Pin = new(new PixelRect(2380, 900, 400, 300), new PixelRect(2400, 1100, 182, 10), 20,
        new PixelRect(2400, 1000, 80, 14), 3840, 2160);

    [Fact]
    public void SaveThenLoad_RoundTripsPanelPinsPerMonitor()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.PanelPins[@"\\.\DISPLAY1|3840x2160"] = Pin;
        s.PanelPins[@"\\.\DISPLAY2|2560x1440"] = Pin with { Badge = null, FrameWidth = 2560, FrameHeight = 1440, PitchGuessed = true };
        store.Save(s);

        var loaded = store.Load();

        Assert.Equal(2, loaded.PanelPins.Count);
        Assert.Equal(Pin, loaded.PanelPins[@"\\.\DISPLAY1|3840x2160"]);
        Assert.Null(loaded.PanelPins[@"\\.\DISPLAY2|2560x1440"].Badge);
        Assert.True(loaded.PanelPins[@"\\.\DISPLAY2|2560x1440"].PitchGuessed);
        Assert.False(loaded.PanelPins[@"\\.\DISPLAY1|3840x2160"].PitchGuessed);
        Assert.Contains("\"panelPins\"", File.ReadAllText(_path));
    }

    [Fact]
    public void Load_WithoutPanelPins_HasNone()
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 700 }");

        var loaded = new SettingsStore(_path).Load();

        Assert.Empty(loaded.PanelPins);
        Assert.Equal(700, loaded.QualityThreshold);
    }

    [Theory]
    [InlineData("\"panelPins\": 5")]
    [InlineData("\"panelPins\": null")]
    [InlineData("\"panelPins\": { \"A\": \"garbage\" }")]
    [InlineData("\"panelPins\": { \"A\": { \"bounds\": \"x\", \"firstRow\": [1, 2] } }")]
    [InlineData("\"panelPins\": { \"A\": { \"bounds\": { \"x\": 1, \"y\": 1, \"width\": 0, \"height\": 5 }, \"firstRow\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"rowPitch\": 7, \"frameWidth\": 100, \"frameHeight\": 100 } }")]
    [InlineData("\"panelPins\": { \"A\": { \"bounds\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"rowPitch\": 7, \"frameWidth\": 100, \"frameHeight\": 100 } }")]
    [InlineData("\"panelPins\": { \"A\": { \"bounds\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"firstRow\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"rowPitch\": 0, \"frameWidth\": 100, \"frameHeight\": 100 } }")]
    [InlineData("\"panelPins\": { \"A\": { \"bounds\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"firstRow\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"rowPitch\": 7, \"frameWidth\": 0, \"frameHeight\": 100 } }")]
    public void Load_CorruptPanelPin_IsDroppedAndTheRestOfTheFileKept(string pins)
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 700, " + pins + ", \"layouts\": { \"M|farTag\": { \"scale\": 1.5 } } }");

        var store = new SettingsStore(_path);
        var loaded = store.Load();

        Assert.Null(store.LoadProblem);
        Assert.Empty(loaded.PanelPins);
        Assert.Equal(700, loaded.QualityThreshold);
        Assert.Equal(1.5, loaded.LayoutFor("M", OverlayElements.FarTag).Scale);
    }

    [Fact]
    public void Load_KeepsGoodPanelPinsBesideACorruptOne()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.PanelPins["GOOD"] = Pin;
        store.Save(s);
        var text = File.ReadAllText(_path).Replace("\"panelPins\": {", "\"panelPins\": { \"BAD\": [1, 2, 3],");
        File.WriteAllText(_path, text);

        var loaded = store.Load();

        Assert.Equal(Pin, Assert.Single(loaded.PanelPins).Value);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsFarTagPinsPerMonitor()
    {
        var store = new SettingsStore(_path);
        var s = new Settings();
        s.FarTagPins[@"\\.\DISPLAY1|3840x2160"] = new FarTagPin(new PixelRect(1800, 1000, 36, 14), 3840, 2160);
        s.FarTagPins[@"\\.\DISPLAY2|2560x1440"] = new FarTagPin(new PixelRect(1200, 660, 24, 9), 2560, 1440);
        store.Save(s);

        var loaded = store.Load();

        Assert.Equal(s.FarTagPins, loaded.FarTagPins);
        Assert.Contains("\"farTagPins\"", File.ReadAllText(_path));
    }

    [Theory]
    [InlineData("\"farTagPins\": \"x\"")]
    [InlineData("\"farTagPins\": { \"A\": 7, \"B\": { \"anchor\": [1] } }")]
    [InlineData("\"farTagPins\": { \"A\": { \"anchor\": { \"x\": 1, \"y\": 1, \"width\": 0, \"height\": 5 }, \"frameWidth\": 100, \"frameHeight\": 100 } }")]
    [InlineData("\"farTagPins\": { \"A\": { \"anchor\": { \"x\": 1, \"y\": 1, \"width\": 5, \"height\": 5 }, \"frameWidth\": 100 } }")]
    [InlineData("\"farTagPins\": { \"A\": { \"frameWidth\": 100, \"frameHeight\": 100 } }")]
    public void Load_CorruptFarTagPin_IsDroppedAndTheRestOfTheFileKept(string pins)
    {
        File.WriteAllText(_path, "{ \"qualityThreshold\": 700, " + pins + ", \"panelPins\": { \"P\": "
            + System.Text.Json.JsonSerializer.Serialize(Pin, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase })
            + " } }");

        var store = new SettingsStore(_path);
        var loaded = store.Load();

        Assert.Null(store.LoadProblem);
        Assert.Empty(loaded.FarTagPins);
        Assert.Equal(700, loaded.QualityThreshold);
        Assert.Equal(Pin, Assert.Single(loaded.PanelPins).Value);
    }

    [Fact]
    public void FarTagPin_IsUsable_NeedsARealRectAndAFrame()
    {
        Assert.True(new FarTagPin(new PixelRect(1, 2, 3, 4), 10, 10).IsUsable);
        Assert.False(new FarTagPin(new PixelRect(1, 2, 0, 4), 10, 10).IsUsable);
        Assert.False(new FarTagPin(new PixelRect(1, 2, 3, 4), 10, 0).IsUsable);
    }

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
    public void OverlayElements_HaveExpectedKeys()
    {
        Assert.Equal("farTag", OverlayElements.FarTag);
        Assert.Equal("closeNotes", OverlayElements.CloseNotes);
        Assert.Equal("topLine", OverlayElements.TopLine);
        Assert.Equal("breakPill", OverlayElements.BreakPill);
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
}
