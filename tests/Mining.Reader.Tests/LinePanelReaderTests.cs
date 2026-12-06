using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;
using Mining.Reader.Text;

namespace Mining.Reader.Tests;

public class LineTextModelDecodeTests
{
    // Classes: 0 blank, 1 'A', 2 '1', 3 a non-ASCII character, 4 space.
    private static readonly string[] Chars = LineTextModel.Characters(["A", "1", "\u3002", ""]);

    private static float[] Steps(params (int Best, float Score)[] steps)
    {
        var scores = new float[steps.Length * 5];
        for (var s = 0; s < steps.Length; s++)
        {
            for (var k = 0; k < 5; k++) scores[s * 5 + k] = (1 - steps[s].Score) / 4;
            scores[s * 5 + steps[s].Best] = steps[s].Score;
        }
        return scores;
    }

    [Fact]
    public void Characters_are_blank_then_the_keys_then_space()
    {
        Assert.Equal(["", "A", "1", "\u3002", " "], Chars);
    }

    [Fact]
    public void Repeats_join_and_a_blank_between_them_keeps_both()
    {
        var (text, least) = LineTextModel.Decode(Steps((1, 0.9f), (1, 0.8f), (0, 0.9f), (1, 0.95f), (2, 0.7f)), 5, 5, Chars);

        Assert.Equal("AA1", text);
        Assert.Equal(0.7, least, 3);
    }

    [Fact]
    public void Characters_the_hud_never_writes_are_dropped_and_spaces_trimmed()
    {
        var (text, _) = LineTextModel.Decode(Steps((4, 0.9f), (1, 0.9f), (3, 0.9f), (4, 0.9f), (2, 0.9f), (4, 0.9f)), 6, 5, Chars);

        Assert.Equal("A 1", text);
    }

    [Fact]
    public void Nothing_read_has_no_certainty()
    {
        Assert.Equal(("", 0.0), LineTextModel.Decode(Steps((0, 0.99f), (0, 0.99f)), 2, 5, Chars));
    }
}

public class LinePanelReaderParseTests
{
    [Theory]
    [InlineData("2614", 2614.0)]
    [InlineData("26 14", 2614.0)]
    [InlineData("1O0", 100.0)]   // the HUD's 0 read as a letter O
    [InlineData("l0l", 101.0)]
    [InlineData("26a4", null)]
    [InlineData("", null)]
    public void Whole(string text, double? expected) => Assert.Equal(expected, LinePanelReader.Whole(text));

    [Theory]
    [InlineData("65%", 65.0)]
    [InlineData("0%", 0.0)]
    [InlineData("O%", 0.0)]
    [InlineData("%", null)]
    [InlineData("165%", null)]
    [InlineData("65", null)]
    public void Percent(string text, double? expected) => Assert.Equal(expected, LinePanelReader.Percent(text));

    [Theory]
    [InlineData("9.82%", 9.82)]
    [InlineData("48.57%", 48.57)]
    [InlineData("2.", null)]
    [InlineData("0.00%", null)]
    [InlineData("101.00%", null)]
    public void Share(string text, double? expected) => Assert.Equal(expected, LinePanelReader.Share(text));

    [Theory]
    [InlineData("95.74", 95.74)]
    [InlineData("848.05", 848.05)]
    [InlineData("44.5", null)]
    public void Decimal(string text, double? expected) => Assert.Equal(expected, LinePanelReader.Decimal(text));

    [Theory]
    [InlineData("8.58 SCU", 8.58)]
    [InlineData("27. 03SCU", 27.03)]   // the value read in two fields, joined
    [InlineData("754.38m SCU", 0.75438)]
    [InlineData(".58SC0", null)]
    public void Volume(string text, double? expected)
    {
        var v = LinePanelReader.Volume(text);
        if (expected is null) Assert.Null(v);
        else Assert.Equal(expected.Value, v!.Value, 6);
    }

    [Theory]
    [InlineData("LARANITE (RAW)", "LARANITE (RAW)")]
    [InlineData("TARANITE(RAW)", "TARANITE (RAW)")]
    [InlineData("HEPHAESTANITE (R", "HEPHAESTANITE")]   // cut at the panel's edge
    [InlineData("RAW SILICON", "RAW SILICON")]
    [InlineData("INERT MATERIALS", "INERT MATERIALS")]
    [InlineData("II IRON (ORE)", null)]
    public void Exact_names(string read, string? expected)
    {
        var vocabulary = PanelNames.Vocabulary(OreCatalog.Default);
        Assert.Equal(expected, LinePanelReader.ExactName(read, vocabulary));
    }
}

public class ColourFieldsTests
{
    private const int H = 14;
    private static readonly byte[] White = [255, 255, 255];
    private static readonly byte[] Purple = [255, 143, 190];   // B, G, R
    private static readonly byte[] Green = [76, 255, 54];

    private static Frame Blank(int width) => new(width, 40, new byte[width * 40 * 4]);

    private static void Bar(Frame f, int x0, int x1, byte[] bgr)
    {
        for (var y = 10; y < 10 + H; y++)
            for (var x = x0; x <= x1; x++)
            {
                var i = (y * f.Width + x) * 4;
                f.Bgra[i] = bgr[0];
                f.Bgra[i + 1] = bgr[1];
                f.Bgra[i + 2] = bgr[2];
                f.Bgra[i + 3] = 255;
            }
    }

    private static PanelLine Line(int width) => new(new PixelRect(0, 10, width, H), 10, H, []);

    [Fact]
    public void A_label_and_its_value_a_field_apart_are_two_fields()
    {
        var f = Blank(200);
        Bar(f, 10, 18, White); Bar(f, 20, 28, White);     // "MA" letters 1 px apart
        Bar(f, 80, 88, White); Bar(f, 91, 99, White);     // the value, 50 px (3.6 H) right
        Assert.Equal([(10, 28), (80, 99)], ColourFields.Of(f, Line(200), 0, 199));
    }

    [Fact]
    public void A_purple_figure_a_word_gap_after_a_white_name_is_its_own_field()
    {
        var f = Blank(200);
        Bar(f, 10, 18, White); Bar(f, 21, 29, White);     // "(R"
        Bar(f, 35, 43, Purple); Bar(f, 46, 54, Purple);   // "57", 5 px (0.36 H) on: a word gap, another colour
        Assert.Equal([(10, 29), (35, 54)], ColourFields.Of(f, Line(200), 0, 199));
    }

    [Fact]
    public void Glyphs_a_letter_gap_apart_stay_one_field_whatever_their_colour()
    {
        var f = Blank(200);
        Bar(f, 10, 18, White); Bar(f, 20, 28, Purple); Bar(f, 30, 38, White);   // white-cored purple figure over a lit rock
        Assert.Equal([(10, 38)], ColourFields.Of(f, Line(200), 0, 199));
    }

    [Fact]
    public void A_green_value_is_ink()
    {
        var f = Blank(200);
        Bar(f, 10, 18, White);
        Bar(f, 80, 88, Green);
        Assert.Equal([(10, 18), (80, 88)], ColourFields.Of(f, Line(200), 0, 199));
    }

    [Fact]
    public void Specks_are_dropped()
    {
        var f = Blank(200);
        Bar(f, 10, 18, White);
        Bar(f, 80, 80, White);   // one column: under a quarter of a cap height
        Assert.Equal([(10, 18)], ColourFields.Of(f, Line(200), 0, 199));
    }
}

/// <summary>The line reader on the owner's own Hyun frames (C:\MiningTraining\raw); skipped where they or the model are not on this machine.</summary>
public class LinePanelReaderFrameTests
{
    private const string Raw = @"C:\MiningTraining\raw";

    private static string? ModelFolder() =>
        FixtureFactAttribute.ProjectRoot() is { } root && File.Exists(Path.Combine(root, "models", "textline", LineTextModel.ModelFile))
            ? Path.Combine(root, "models", "textline") : null;

    public sealed class HyunFrameFactAttribute : FactAttribute
    {
        public HyunFrameFactAttribute()
        {
            if (ModelFolder() is null) Skip = "no line reader model in models/textline";
            else if (!File.Exists(Path.Combine(Raw, "gatac-fov85-0086.png"))) Skip = "no Hyun frames in " + Raw;
        }
    }

    [HyunFrameFact]
    public void Reads_a_riccite_panel_whole()
    {
        using var model = LineTextModel.TryLoad(ModelFolder()!, out _)!;
        var r = new LinePanelReader(model, OreCatalog.Default).Read(FrameLoader.FromPng(Path.Combine(Raw, "gatac-fov85-0086.png")));

        Assert.NotNull(r);
        Assert.Equal((2614.0, 65.0, 95.74, 8.58), (r.MassKg, r.ResistancePct, r.Instability, r.TotalScu));
        Assert.Equal([(9.82, "RICCITE (ORE)", 525), (33.29, "RICCITE (ORE)", 325), (8.30, "LARANITE (RAW)", 510), (48.57, "INERT MATERIALS", 0)],
            r.Rows.Select(x => (x.Percent, x.OreText, x.Quality)));
        Assert.True(PanelValidator.Validate(r, OreCatalog.Default).IsValid);
    }

    [HyunFrameFact]
    public void Reads_a_green_resistance()
    {
        var frame = Path.Combine(Raw, "gatac-misread-0001.png");
        if (!File.Exists(frame)) return;
        using var model = LineTextModel.TryLoad(ModelFolder()!, out _)!;
        var r = new LinePanelReader(model, OreCatalog.Default).Read(FrameLoader.FromPng(frame));

        Assert.Equal(41.0, r?.ResistancePct);
        Assert.Equal(1362.0, r?.MassKg);
    }
}
