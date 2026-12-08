using Mining.App.Services;

namespace Mining.App.Tests;

public class OverlayOptionsTests
{
    [Fact]
    public void Overlay_debug_is_off_by_default()
    {
        var o = AppOptions.Parse(["--replay", "x"]);

        Assert.False(o.OverlayDebug);
        Assert.Null(o.OverlayShots);
    }

    [Fact]
    public void Overlay_debug_and_shots_parse_with_replay()
    {
        var o = AppOptions.Parse(["--replay", "x", "--overlay-debug", "--overlay-shots", "shots"]);

        Assert.Null(o.Error);
        Assert.True(o.OverlayDebug);
        Assert.Equal(Path.GetFullPath("shots"), o.OverlayShots);
        Assert.Equal(Path.GetFullPath("x"), o.ReplayFolder);
    }

    [Fact]
    public void Shots_imply_debug()
    {
        Assert.True(AppOptions.Parse(["--replay", "x", "--overlay-shots", "s"]).OverlayDebug);
    }

    [Fact]
    public void Replay_can_use_its_own_settings_file()
    {
        Assert.Null(AppOptions.Parse(["--replay", "x"]).SettingsFile);
        Assert.Equal(Path.GetFullPath("test-settings.json"), AppOptions.Parse(["--replay", "x", "--settings", "test-settings.json"]).SettingsFile);
        Assert.Contains("--settings <file>", AppOptions.Usage);
    }

    [Fact]
    public void Replay_can_read_the_fonts_from_another_folder()
    {
        Assert.Null(AppOptions.Parse(["--replay", "x"]).FontsFolder);
        Assert.Equal(Path.GetFullPath("tools/webfonts"), AppOptions.Parse(["--replay", "x", "--fonts", "tools/webfonts"]).FontsFolder);
        Assert.Contains("--fonts <folder>", AppOptions.Usage);
    }

    [Theory]
    [InlineData("--overlay-debug")]
    [InlineData("--overlay-shots", "s")]
    [InlineData("--settings", "s.json")]
    [InlineData("--fonts", "tools/webfonts")]
    public void Overlay_debug_only_applies_to_replay(params string[] args)
    {
        var o = AppOptions.Parse(args);

        Assert.NotNull(o.Error);
        Assert.False(o.OverlayDebug);
        Assert.Null(o.ReplayFolder);
    }

    [Fact]
    public void EditDemoIsNotAnOption()
    {
        var o = AppOptions.Parse(["--replay", "x", "--edit-demo"]);

        Assert.NotNull(o.Error);
        Assert.Contains("usage:", o.Error);
    }
}
