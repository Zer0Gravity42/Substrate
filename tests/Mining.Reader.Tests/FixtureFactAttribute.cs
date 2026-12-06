namespace Mining.Reader.Tests;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself when fixtures/screens (under the
/// project root) contains no *.png files. Fixtures are git-ignored and supplied locally.
/// </summary>
public sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute()
    {
        var dir = ScreensDirectory();
        if (dir is null || !Directory.EnumerateFiles(dir, "*.png").Any())
        {
            Skip = "no fixtures in fixtures/screens";
        }
    }

    /// <summary>
    /// The project root: the first ancestor of the test assembly's directory that
    /// contains MiningOverlay.sln, or null if none is found.
    /// </summary>
    public static string? ProjectRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MiningOverlay.sln")))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    /// <summary>The fixtures/screens directory if it exists, else null.</summary>
    public static string? ScreensDirectory()
    {
        var root = ProjectRoot();
        if (root is null) return null;
        var screens = Path.Combine(root, "fixtures", "screens");
        return Directory.Exists(screens) ? screens : null;
    }
}
