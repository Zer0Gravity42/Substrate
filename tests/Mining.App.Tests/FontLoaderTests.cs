using Mining.App.Overlay;

namespace Mining.App.Tests;

public class FontLoaderTests
{
    [Fact]
    public void Missing_folder_falls_back_to_Bahnschrift_then_Segoe_UI()
    {
        var family = FontLoader.Load(Path.Combine(Path.GetTempPath(), "no-such-fonts-" + Guid.NewGuid().ToString("N")), FontLoader.BoldFile);

        Assert.Equal(FontLoader.Fallback, family.Source);
    }

    [Fact]
    public void Corrupt_font_file_never_throws_and_keeps_the_fallbacks()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, FontLoader.MediumFile), "not a font");

        var family = FontLoader.Load(dir.Path, FontLoader.MediumFile);

        Assert.Equal(FontLoader.Fallback, family.Source);
    }

    [Fact]
    public void Default_families_load_without_throwing()
    {
        Assert.NotNull(FontLoader.Bold());
        Assert.NotNull(FontLoader.Medium());
    }
}
