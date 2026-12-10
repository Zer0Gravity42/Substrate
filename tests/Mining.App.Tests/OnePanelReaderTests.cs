using Mining.App.Services;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>
/// One panel reader for every seat, built from a copy of the repo's own models (git-ignored; skips without them). A
/// missing line model or Hyun column leaves the MOLE's seats reading and says which file is missing.
/// </summary>
public class OnePanelReaderTests
{
    private static string? Models()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MiningOverlay.sln")))
                return Directory.Exists(Path.Combine(d.FullName, "models", "panel-columns")) ? Path.Combine(d.FullName, "models") : null;
        return null;
    }

    public sealed class ModelsFactAttribute : FactAttribute
    {
        public ModelsFactAttribute()
        {
            if (Models() is null) Skip = "no models folder with panel shapes";
        }
    }

    private static string CopyModels(TempDir dir, params string[] leaveOut)
    {
        var to = Path.Combine(dir.Path, "models");
        foreach (var sub in new[] { "panel", "panel-columns", "panel-numerals", "textline" })
        {
            var from = Path.Combine(Models()!, sub);
            if (!Directory.Exists(from) || leaveOut.Contains(sub)) continue;
            Directory.CreateDirectory(Path.Combine(to, sub));
            foreach (var f in Directory.GetFiles(from))
                if (!leaveOut.Contains(sub + "/" + Path.GetFileName(f)))
                    File.Copy(f, Path.Combine(to, sub, Path.GetFileName(f)));
        }
        return Path.Combine(to, "panel");
    }

    private static ReaderSetup Load(TempDir dir, string panelFolder) =>
        ReaderSetup.Load(new AppPaths(dir.Path), new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(Path.Combine(dir.Path, "no-fonts"), () => new FakeOcr(false), _ => new TemplateSet(), ReaderModeTests.NoNet,
                panelFolder, GatacHud: () => false));

    [ModelsFact]
    public void Without_the_line_model_the_mole_seats_still_read_and_the_status_names_the_file()
    {
        using var dir = new TempDir();
        using var setup = Load(dir, CopyModels(dir, "textline"));
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Panel reader: label-column shapes for seats", StringComparison.Ordinal) && l.Contains('Q'));
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Line model:", StringComparison.Ordinal) && l.Contains("textline", StringComparison.Ordinal));
    }

    [ModelsFact]
    public void Without_the_hyun_column_the_mole_seats_still_read_and_the_status_names_the_file()
    {
        using var dir = new TempDir();
        using var setup = Load(dir, CopyModels(dir, "panel-columns/A.col"));
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Panel reader: label-column shapes for seats", StringComparison.Ordinal) && l.Contains('Q'));
        Assert.Contains(setup.StatusLines, l => l.Contains("A.col", StringComparison.Ordinal));
    }

    [ModelsFact]
    public void With_the_line_model_reading_names_there_is_no_letter_set_warning()
    {
        using var dir = new TempDir();
        using var setup = Load(dir, CopyModels(dir));
        Assert.Contains(setup.StatusLines, l => l.Contains("names by the line model", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("letter set incomplete", StringComparison.Ordinal));
    }

    [ModelsFact]
    public void Without_the_line_model_or_text_recognition_the_letter_set_warning_stays()
    {
        using var dir = new TempDir();
        using var setup = Load(dir, CopyModels(dir, "textline"));
        Assert.Contains(setup.StatusLines, l => l.Contains("names by template letters", StringComparison.Ordinal));
        Assert.Contains(setup.Warnings, w => w.Contains("letter set incomplete", StringComparison.Ordinal));
    }
}
