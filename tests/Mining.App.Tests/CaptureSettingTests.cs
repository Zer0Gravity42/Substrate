using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;

namespace Mining.App.Tests;

/// <summary>The player's choice to read the screen instead of the game window (no Windows capture border).</summary>
public class CaptureSettingTests
{
    [Fact]
    public void The_screen_copy_is_off_by_default()
    {
        Assert.False(new Settings().CaptureScreenCopy);
    }

    [Fact]
    public void A_copy_of_the_settings_keeps_the_screen_copy_choice()
    {
        var copy = SettingsCopy.Clone(new Settings { CaptureScreenCopy = true });

        Assert.True(copy.CaptureScreenCopy);
    }

    [Fact]
    public void The_switch_in_settings_changes_and_saves_the_choice()
    {
        var settings = new Settings();
        var saved = 0;
        var vm = new MainViewModel(() => settings, _ => saved++, OreCatalog.Default);

        Assert.False(vm.CaptureScreenCopy);
        vm.CaptureScreenCopy = true;

        Assert.True(settings.CaptureScreenCopy);
        Assert.True(vm.CaptureScreenCopy);
        Assert.True(saved > 0);
    }
}
