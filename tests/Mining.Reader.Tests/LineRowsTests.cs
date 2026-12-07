using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Reader.Panel;
using Mining.Reader.Panel.Shape;
using Mining.Reader.Templates;
using Mining.Reader.Text;

namespace Mining.Reader.Tests;

public class LineRowsRuleTests
{
    [Theory]
    [InlineData("MASS: 2614", "MASS", "2614")]
    [InlineData("RESISTANCE: 65%", "RES", "65%")]
    [InlineData("INSTABILITY: 95.74", "INST", "95.74")]
    [InlineData("MASS 2614", "MASS", null)]
    [InlineData("MASSXXXXXXXXXXXX: 1", "MASS", null)]
    [InlineData("COMPOSITION 8.58 SCU", "MASS", null)]
    public void Labelled_figure_needs_its_label_and_a_colon_within_14(string line, string prefix, string? want) =>
        Assert.Equal(want, LineRows.LabelledFigure(line, prefix));

    [Theory]
    [InlineData("9.82%", 9.82)]
    [InlineData("100.00%", 100.0)]
    [InlineData("9.8%", null)]
    [InlineData("1234.56%", null)]
    [InlineData("0.00%", null)]
    public void Share_takes_one_to_three_digits_and_two_places(string text, double? want) =>
        Assert.Equal(want, LineFigures.Share(text));

    [Theory]
    [InlineData("RICCITE (ORE)", 525, true)]
    [InlineData("RICCITE (ORE)", 50, false)]
    [InlineData("INERT MATERIALS", 0, true)]
    public void A_row_needs_a_quality_of_100_unless_inert(string name, int quality, bool want) =>
        Assert.Equal(want, LineRows.RowAccepted(name, quality));

    [Fact]
    public void The_list_ends_when_the_shares_make_a_hundred()
    {
        Assert.False(LineRows.ListComplete([9.82, 33.29, 8.30]));
        Assert.True(LineRows.ListComplete([9.82, 33.29, 8.30, 48.57]));
        Assert.True(LineRows.ListComplete([50.00, 49.99]));
        Assert.False(LineRows.ListComplete([50.00, 49.90]));
    }
}

public class OreNamesTests
{
    private static readonly IReadOnlyDictionary<string, string> Vocabulary = PanelNames.Vocabulary(OreCatalog.Default);

    [Theory]
    [InlineData("OUANTAINIUM (RA'", "QUANTAINIUM")]
    [InlineData("HEPHAESTANITE (R", "HEPHAESTANITE")]
    [InlineData("RICCITE (ORE)", "RICCITE (ORE)")]
    [InlineData("RICCITE (0RE)", "RICCITE (ORE)")]
    [InlineData("TARANITE", "TARANITE")]
    [InlineData("6QUANTAINIUM RA3", "QUANTAINIUM")]
    [InlineData("XYZW", null)]
    public void Snap_finds_the_printed_name(string read, string? want) =>
        Assert.Equal(want, OreNames.Snap(read, Vocabulary));
}

/// <summary>The Hyun read through the shape reader's column (seat A) and the line model; skips without the model, A.col or the frame.</summary>
public class LineRowsFrameTests
{
    private static string? Root => FixtureFactAttribute.ProjectRoot();

    public sealed class HyunLineFactAttribute : FactAttribute
    {
        public HyunLineFactAttribute()
        {
            if (Root is not { } r || !File.Exists(Path.Combine(r, "models", "textline", LineTextModel.ModelFile))) Skip = "no models/textline";
            else if (!File.Exists(Path.Combine(r, "models", "panel-columns", "A.col"))) Skip = "no models/panel-columns/A.col";
            else if (!File.Exists(HyunColumnFactAttribute.Hyun)) Skip = "no Hyun frame";
        }
    }

    private static (ShapePanelReader Reader, LineTextModel Model) Reader()
    {
        var models = Path.Combine(Root!, "models");
        var model = LineTextModel.TryLoad(Path.Combine(models, "textline"), out _)!;
        var reader = new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")), LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")),
            NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")), catalog: OreCatalog.Default,
            words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")), lineText: new LineModelPanelText(model));
        return (reader, model);
    }

    [HyunLineFact]
    public void Hyun_0086_reads_as_labelled()
    {
        var (reader, model) = Reader();
        using var _ = model;
        var r = reader.Read(FrameLoader.FromPng(HyunColumnFactAttribute.Hyun));
        Assert.NotNull(r);
        Assert.Equal(2614, r!.MassKg);
        Assert.Equal(65, r.ResistancePct);
        Assert.Equal(95.74, r.Instability!.Value, 3);
        Assert.Equal(8.58, r.TotalScu!.Value, 3);
        Assert.True(r.Anchored);
        Assert.Equal(["9.82", "33.29", "8.30", "48.57"], r.Rows.Select(x => x.Percent.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).ToList());
        Assert.Equal([525, 325, 510, 0], r.Rows.Select(x => x.Quality).ToList());
    }

    [HyunLineFact]
    public void A_figure_cut_by_the_frame_edge_is_not_read()
    {
        var (reader, model) = Reader();
        using var _ = model;
        var full = FrameLoader.FromPng(HyunColumnFactAttribute.Hyun);
        reader.Read(full);
        var column = reader.LastStages.Column!;
        // Cut the frame a few units into the mass figure: the figure touches the right edge.
        var w = (int)Math.Round(column.X + 125 * column.Scale);
        var cut = new Frame(w, full.Height, new byte[w * full.Height * 4]);
        for (var y = 0; y < full.Height; y++) Array.Copy(full.Bgra, y * full.Width * 4, cut.Bgra, y * w * 4, w * 4);
        var r = reader.Read(cut);
        Assert.True(r is null || r.MassKg is null || r.MassKg == 2614, $"mass {r?.MassKg}");
        Assert.True(r is null || r.MassKg is null, "a cut figure must not be read");
    }

    [HyunLineFact]
    public void A_figure_cut_anywhere_along_it_is_never_read_short()
    {
        var (reader, model) = Reader();
        using var _ = model;
        var full = FrameLoader.FromPng(HyunColumnFactAttribute.Hyun);
        reader.Read(full);
        var column = reader.LastStages.Column!;
        for (var units = 117; units <= 160; units += 3)
        {
            reader.Forget();
            var w = (int)Math.Round(column.X + units * column.Scale);
            var cut = new Frame(w, full.Height, new byte[w * full.Height * 4]);
            for (var y = 0; y < full.Height; y++) Array.Copy(full.Bgra, y * full.Width * 4, cut.Bgra, y * w * 4, w * 4);
            var r = reader.Read(cut);
            Assert.True(r?.MassKg is null or 2614, $"cut at {units} units: mass {r?.MassKg}");
        }
    }
}

/// <summary>The MOLE's rows named by the line model (the reference method), on frames Windows OCR named as junk.</summary>
public class LineNamesFrameTests
{
    public sealed class ArgoLineFactAttribute : FactAttribute
    {
        public ArgoLineFactAttribute()
        {
            var root = FixtureFactAttribute.ProjectRoot();
            if (root is null || !File.Exists(Path.Combine(root, "models", "textline", LineTextModel.ModelFile))) Skip = "no models/textline";
            else if (!File.Exists(Path.Combine(root, "models", "panel-columns", "Q.col"))) Skip = "no models/panel-columns/Q.col";
            else if (!File.Exists(@"C:\MiningTraining\raw\argo-fov85-0045.png")) Skip = "no Argo frames";
        }
    }

    [ArgoLineFact]
    public void Argo_0045_quantainium_rows_read_with_the_line_model()
    {
        var models = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "models");
        using var model = LineTextModel.TryLoad(Path.Combine(models, "textline"), out _)!;
        var reader = new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")), LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")),
            NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")), catalog: OreCatalog.Default,
            words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")), lineText: new LineModelPanelText(model));
        var frame = FrameLoader.FromPng(@"C:\MiningTraining\raw\argo-fov85-0045.png");
        Assert.Equal(2160, frame.Height);
        var r = reader.Read(frame);
        Assert.NotNull(r);
        Assert.Equal(48154, r!.MassKg);
        Assert.Equal(29.94, r.TotalScu!.Value, 3);
        Assert.Contains(r.Rows, x => OreCatalog.Default.ResolvePanelName(x.OreText).Ore?.Name == "Quantainium");
    }
}
