using Mining.App.Services;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>Windows text recognition is off by default: no recogniser is started unless the setting is on.</summary>
public class TextRecognitionSettingTests
{
    private static bool[,] Shape(char seed)
    {
        var m = new bool[12, 8];
        for (var y = 0; y < 12; y++)
            for (var x = 0; x < 8; x++)
                m[y, x] = (x * 7 + y * 3 + seed) % 5 < 2;
        return m;
    }

    /// <summary>A stand-in for the font-synthesised digit set: one template per character, so the fonts count as found.</summary>
    private static TemplateSet FontDigits(string folder)
    {
        var set = new TemplateSet();
        foreach (var c in "0123456789,") set.Add(new GlyphTemplate(c.ToString(), Shape((char)(c + 1))));
        return set;
    }

    [Fact]
    public void Windows_text_recognition_is_off_by_default()
    {
        Assert.False(new Settings().UseWindowsTextRecognition);
    }

    [Fact]
    public void With_it_off_no_recogniser_is_started_even_when_the_fonts_are_there()
    {
        using var dir = new TempDir();
        var created = 0;
        using var setup = ReaderSetup.Load(new AppPaths(dir.Path), new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(dir.Path, () => { created++; return new FakeOcr(true); }, FontDigits, ReaderModeTests.NoNet,
                TextRecognition: false));

        Assert.Equal(0, created);
        Assert.Null(setup.TextReader);
        Assert.False(setup.TwoReaderMode);
        Assert.StartsWith("v1 mode: Windows text recognition is off", setup.ModeText, StringComparison.Ordinal);
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Text recognition (OCR): off", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("text recognition", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void With_it_on_the_recogniser_starts_and_the_fonts_read_as_before()
    {
        using var dir = new TempDir();
        var created = 0;
        using var setup = ReaderSetup.Load(new AppPaths(dir.Path), new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(dir.Path, () => { created++; return new FakeOcr(true); }, FontDigits, ReaderModeTests.NoNet,
                TextRecognition: true));

        Assert.Equal(1, created);
        Assert.True(setup.TwoReaderMode);
    }

    [Fact]
    public void The_switch_in_settings_changes_and_saves_the_choice()
    {
        var settings = new Settings();
        var saved = 0;
        var vm = new Mining.App.ViewModels.MainViewModel(() => settings, _ => saved++, OreCatalog.Default);

        Assert.False(vm.UseWindowsTextRecognition);
        vm.UseWindowsTextRecognition = true;

        Assert.True(settings.UseWindowsTextRecognition);
        Assert.True(saved > 0);
    }
}
