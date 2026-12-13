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
        Assert.Equal("1080", vm.MinReadableHeightText);
        vm.MinReadableHeightText = "1200";
        Assert.Equal(1200, _settings.MinReadableHeight);
        vm.MinReadableHeightText = "-5";
        Assert.Equal(1200, _settings.MinReadableHeight);
        Assert.Equal("1200", vm.MinReadableHeightText);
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
    public void The_game_files_notice_shows_only_after_a_look_that_found_nothing()
    {
        var vm = Vm();
        Assert.False(vm.GameFilesNoticeVisible); // not looked yet
        vm.GameFolderLookedFor(null);
        Assert.True(vm.GameFilesNoticeVisible);
        vm.LiveFolder = @"C:\Games\StarCitizen\LIVE";
        Assert.False(vm.GameFilesNoticeVisible);

        var found = Vm();
        found.GameFolderLookedFor(@"C:\Games\StarCitizen\LIVE");
        Assert.False(found.GameFilesNoticeVisible);
    }

    [Fact]
    public void Not_now_puts_the_game_files_notice_away()
    {
        var vm = Vm();
        vm.GameFolderLookedFor(null);
        vm.DismissGameFilesNoticeCommand.Execute(null);
        Assert.False(vm.GameFilesNoticeVisible);
    }

    [Fact]
    public void A_chosen_game_folder_is_saved_and_used_and_can_be_cleared()
    {
        var dir = Path.Combine(Path.GetTempPath(), "game-folder-" + Guid.NewGuid().ToString("N"), "LIVE");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Game.log"), "log");
            var vm = Vm();
            vm.GameFolderLookedFor(null);
            vm.ChooseGameFolderPath = () => dir;

            vm.ChooseGameFolderCommand.Execute(null);

            Assert.Equal(dir, _settings.GameFolder);
            Assert.True(vm.HasGameFolderChoice);
            Assert.Equal(dir, vm.LiveFolder);
            Assert.False(vm.GameFilesNoticeVisible);

            vm.ClearGameFolderCommand.Execute(null);
            Assert.Equal("", _settings.GameFolder);
            Assert.False(vm.HasGameFolderChoice);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(dir)!, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Cancelling_the_folder_dialog_changes_nothing()
    {
        var vm = Vm();
        vm.ChooseGameFolderPath = () => null;
        vm.ChooseGameFolderCommand.Execute(null);
        Assert.Equal("", _settings.GameFolder);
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
