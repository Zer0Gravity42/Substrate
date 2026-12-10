using Mining.App.Services;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>
/// A fresh install (no harvested templates, no fonts, no glyph network) reads pings on any HUD with the line model.
/// Uses a copy of the repo's models/textline and the Anvil frame in fixtures/line-pings (both git-ignored; skips without them).
/// </summary>
public class UniversalPingSetupTests
{
    private static string? Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MiningOverlay.sln"))) return d.FullName;
        return null;
    }

    private static string Line => Path.Combine(Root() ?? "", "models", "textline");
    private static string Anvil => Path.Combine(Root() ?? "", "fixtures", "line-pings", "anvil-0095.png");

    public sealed class LineAndAnvilFactAttribute : FactAttribute
    {
        public LineAndAnvilFactAttribute()
        {
            if (!Directory.Exists(Line)) Skip = "no models/textline";
            else if (!File.Exists(Anvil)) Skip = "no fixtures/line-pings/anvil-0095.png";
        }
    }

    /// <summary>A fresh install's folders: models\panel (empty) and, when asked, models\textline beside it.</summary>
    private static string Net => Path.Combine(Root() ?? "", "models", "glyphnet.bin");
    private static string ArgoFrame => Path.Combine(Root() ?? "", "fixtures", "line-pings", "capture-20261203-035913.png");

    private static ReaderSetup FreshInstall(TempDir dir, bool lineModel, string? net = null)
    {
        var models = Path.Combine(dir.Path, "models");
        Directory.CreateDirectory(Path.Combine(models, "panel"));
        if (lineModel)
        {
            Directory.CreateDirectory(Path.Combine(models, "textline"));
            foreach (var f in Directory.GetFiles(Line)) File.Copy(f, Path.Combine(models, "textline", Path.GetFileName(f)));
        }
        return ReaderSetup.Load(new AppPaths(dir.Path), new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(Path.Combine(dir.Path, "no-fonts"), () => new FakeOcr(false), _ => new TemplateSet(), net ?? ReaderModeTests.NoNet,
                Path.Combine(models, "panel"), GatacHud: () => false));
    }

    [LineAndAnvilFact]
    public void A_fresh_install_reads_an_anvil_ping_with_the_line_model()
    {
        using var dir = new TempDir();
        using var setup = FreshInstall(dir, lineModel: true);
        var frame = FrameLoader.FromPng(Anvil);
        var r = Assert.Single(setup.PingReader.Read(frame), p => p.Kind == PingReadKind.Number);
        Assert.Equal(11700, r.Number);
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Line model ping reader: on, reading alone", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("no ping can be read", StringComparison.Ordinal));
    }

    [LineAndAnvilFact]
    public void Without_the_line_model_the_status_says_pings_need_templates()
    {
        using var dir = new TempDir();
        using var setup = FreshInstall(dir, lineModel: false);
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Line model ping reader: off", StringComparison.Ordinal));
    }

    [LineAndAnvilFact]
    public void A_fresh_install_with_the_plate_reader_reads_an_argo_tag_the_plate_reader_leaves()
    {
        // The plate reader reads none of the labelled numbers in fixtures/line-pings (it knows the default FOV only); the
        // line model reads the tag it leaves, and alone, so the number waits for more reads.
        if (!File.Exists(Net) || !File.Exists(ArgoFrame)) return;
        using var dir = new TempDir();
        using var setup = FreshInstall(dir, lineModel: true, net: Net);
        var r = Assert.Single(setup.PingReader.Read(FrameLoader.FromPng(ArgoFrame)), p => p.Kind == PingReadKind.Number);
        Assert.Equal(11700, r.Number);
        Assert.Equal(PingReasons.LineModelAlone, r.Reason);
        Assert.Contains(setup.StatusLines, l => l.Contains("checks the plate reader's numbers", StringComparison.Ordinal));
    }
}