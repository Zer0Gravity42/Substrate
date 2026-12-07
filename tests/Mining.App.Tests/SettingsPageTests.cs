using System.Windows.Input;
using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public class SettingsPageTests
{
    private readonly Settings _settings = new();

    private MainViewModel Vm() => new(() => _settings, _ => { }, OreCatalog.Default);

    [Fact]
    public void Theme_swatches_list_every_theme_and_a_click_picks_one()
    {
        var vm = Vm();
        Assert.Equal(["Graphite Gold", "Lilac", "Foundry", "Deep Space", "Steel", "Verdant", "Ember"], vm.ThemeSwatches.Select(s => s.Name));
        Assert.True(vm.ThemeSwatches[0].IsSelected);
        Assert.Equal("#FBC02D", vm.ThemeSwatches[0].Accent);

        vm.SelectThemeCommand.Execute("steel");

        Assert.Equal("steel", _settings.Theme);
        Assert.True(vm.ThemeSwatches.Single(s => s.Id == "steel").IsSelected);
        Assert.Equal(4, vm.ThemeIndex);
    }

    [Fact]
    public void A_quality_threshold_can_be_set_per_ore_changed_and_removed()
    {
        var vm = Vm();
        Assert.Empty(vm.QualityOverrideRows);
        Assert.Contains("Gold", vm.OverridableOres);

        vm.AddQualityOverrideCommand.Execute("Gold");

        var row = Assert.Single(vm.QualityOverrideRows);
        Assert.Equal("Gold", row.Ore);
        Assert.Equal(_settings.QualityThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture), row.ThresholdText);
        Assert.DoesNotContain("Gold", vm.OverridableOres);

        row.ThresholdText = "650";
        Assert.Equal(650, _settings.QualityOverrides["Gold"]);
        row.ThresholdText = "abc";
        Assert.Equal(650, _settings.QualityOverrides["Gold"]); // not a number: kept

        vm.RemoveQualityOverrideCommand.Execute("Gold");
        Assert.Empty(vm.QualityOverrideRows);
        Assert.False(_settings.QualityOverrides.ContainsKey("Gold"));
    }

    [Fact]
    public void The_minimum_readable_height_is_a_whole_number_of_pixels()
    {
        var vm = Vm();
        Assert.Equal("2000", vm.MinReadableHeightText);
        vm.MinReadableHeightText = "1440";
        Assert.Equal(1440, _settings.MinReadableHeight);
        vm.MinReadableHeightText = "-5";
        Assert.Equal(1440, _settings.MinReadableHeight);
        Assert.Equal("1440", vm.MinReadableHeightText);
    }

    [Fact]
    public void Reset_overlay_positions_clears_every_saved_place_and_pin()
    {
        _settings.Layouts[Settings.LayoutKey("m", "farTag")] = new ElementLayout(1.5, 10, -20);
        _settings.PanelPins["m"] = new PanelPin(new Mining.Core.Reading.PixelRect(1, 2, 300, 400), new Mining.Core.Reading.PixelRect(5, 6, 100, 10), 18,
            new Mining.Core.Reading.PixelRect(7, 8, 60, 12), 3840, 2160);
        var vm = Vm();

        vm.ResetOverlayPositionsCommand.Execute(null);

        Assert.Empty(_settings.Layouts);
        Assert.Empty(_settings.PanelPins);
        Assert.Empty(_settings.FarTagPins);
        Assert.Contains("reset", vm.ResetOverlayText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_game_folder_line_says_whether_the_log_was_found()
    {
        var vm = Vm();
        Assert.Contains("not found", vm.GameFolderText);
        vm.LiveFolder = @"C:\Games\StarCitizen\LIVE";
        Assert.Contains(@"C:\Games\StarCitizen\LIVE", vm.GameFolderText);
    }

    [Fact]
    public void Open_data_folder_reveals_the_apps_folder()
    {
        var vm = Vm();
        vm.DataFolder = @"C:\Data\MiningOverlay";
        var shown = new List<string>();
        vm.RevealRequested = shown.Add;
        vm.OpenDataFolderCommand.Execute(null);
        Assert.Equal([@"C:\Data\MiningOverlay"], shown);
    }

    [Fact]
    public void The_version_line_names_the_build()
    {
        Assert.StartsWith("Version ", Vm().VersionText);
    }
}

public class HotkeyRecorderTests
{
    [Theory]
    [InlineData(ModifierKeys.Alt | ModifierKeys.Shift, Key.E, "Alt+Shift+E")]
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, Key.F5, "Ctrl+Alt+F5")]
    [InlineData(ModifierKeys.Control, Key.D7, "Ctrl+7")]
    public void A_pressed_combination_is_written_the_way_the_settings_read_it(ModifierKeys mods, Key key, string want)
    {
        Assert.Equal(want, HotkeyRecorder.Text(mods, key));
        Assert.True(HotkeyCombo.TryParse(want, out _, out _));
    }

    [Theory]
    [InlineData(ModifierKeys.Alt, Key.LeftAlt)]
    [InlineData(ModifierKeys.Shift, Key.LeftShift)]
    [InlineData(ModifierKeys.Control, Key.RightCtrl)]
    public void A_modifier_on_its_own_is_not_a_combination_yet(ModifierKeys mods, Key key)
    {
        Assert.Null(HotkeyRecorder.Text(mods, key));
    }
}
