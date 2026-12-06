using Mining.App.Services;

namespace Mining.App.Tests;

public sealed class PanelTemplatesFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mining-panel-folder-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Make(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Templates_beside_the_app_win_when_there_are_any()
    {
        var paths = new AppPaths(Make("data"));
        var app = Make("app");
        var beside = Make(Path.Combine("app", "models", "panel"));
        File.WriteAllBytes(Path.Combine(beside, "0-1.glyph"), [1]);

        Assert.Equal(beside, ReaderSetup.DefaultPanelTemplatesFolder(paths, app));
    }

    [Fact]
    public void An_empty_or_missing_folder_beside_the_app_falls_back_to_the_users_folder()
    {
        var paths = new AppPaths(Make("data"));
        var app = Make("app");

        Assert.Equal(paths.PanelTemplates, ReaderSetup.DefaultPanelTemplatesFolder(paths, app));   // no models\panel at all

        Make(Path.Combine("app", "models", "panel"));
        Assert.Equal(paths.PanelTemplates, ReaderSetup.DefaultPanelTemplatesFolder(paths, app));   // there, but empty
    }
}
