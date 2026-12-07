using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;
using Mining.Reader.Refinery;

namespace Mining.Reader.Tests;

/// <summary>
/// The table's figures are re-read column by column (first real captures, 2026-12-07: a whole-panel read lost the first digit of
/// three-digit qualities, read slashed zeros as "ø" and dropped cells, shifting yields into the quality's place).
/// </summary>
public class RefineryTableReaderTests
{
    private static readonly PixelRect Bar = new(1000, 400, 660, 24);
    private const int Top = 590, Bottom = 1220;

    private static RefineryTableReader.Candidate Cell(int column, int scale, string value, double y) => new(column, scale, value, y);

    private static OcrLine Name(string text, int y) => new(text, new PixelRect(1080, y, 200, 24));

    [Theory]
    [InlineData("344", "344")]
    [InlineData("16ø", "160")]
    [InlineData("75B", "758")]
    [InlineData("Slø", "510")]
    [InlineData("51 ø", "510")]
    [InlineData("løø", "100")]
    public void Look_alike_characters_are_put_back_into_the_figure(string read, string figure) =>
        Assert.Equal(figure, RefineryTableReader.Digits(read, allowSpaces: true));

    [Theory]
    [InlineData("ATERUAL")]
    [InlineData("QUALITY YIELD")]
    [InlineData("")]
    [InlineData("123456")]
    public void Words_and_overlong_runs_are_not_figures(string read) =>
        Assert.Null(RefineryTableReader.Digits(read, allowSpaces: true));

    [Fact]
    public void A_space_inside_is_dropped_only_in_a_strip_that_holds_one_figure() =>
        Assert.Null(RefineryTableReader.Digits("22 99", allowSpaces: false));

    [Fact]
    public void The_whole_figure_wins_over_its_tail_when_both_are_agreed()
    {
        // 522 read whole at three sizes and with its first digit lost at two.
        var reads = new[] { Cell(0, 1, "522", 880), Cell(0, 2, "522", 880), Cell(0, 3, "522", 880), Cell(0, 3, "22", 880), Cell(0, 4, "22", 880) };
        Assert.Equal("522", RefineryTableReader.Agreed(reads));
    }

    [Fact]
    public void The_figure_most_sizes_agree_on_wins_and_one_size_twice_is_one_vote()
    {
        var reads = new[] { Cell(1, 1, "99", 880), Cell(1, 1, "99", 881), Cell(1, 2, "gg", 880).Equals(null) ? null! : Cell(1, 2, "99", 880), Cell(1, 3, "3160", 880) };
        Assert.Equal("99", RefineryTableReader.Agreed(reads));
        Assert.Null(RefineryTableReader.Agreed([Cell(1, 1, "99", 880), Cell(1, 1, "99", 881), Cell(1, 2, "98", 880)]));
    }

    [Theory]
    [InlineData("3", false, "3")]   // small figures are what the recogniser misses; nothing else was read
    [InlineData("21", false, null)] // a lone two-digit yield may be 235 with its first digit lost
    [InlineData("510", true, "510")]
    [InlineData("22", true, null)] // a lone two-digit quality is what a lost first digit leaves
    public void A_lone_read_stands_only_when_it_cannot_be_a_figure_with_a_lost_digit(string read, bool quality, string? expected) =>
        Assert.Equal(expected, RefineryTableReader.Agreed([Cell(quality ? 0 : 1, 2, read, 1120)], quality));

    [Fact]
    public void The_whole_panels_read_does_not_vote_on_qualities_and_a_quality_over_1000_is_a_misread()
    {
        Assert.Null(RefineryTableReader.Agreed([Cell(0, 0, "22", 880), Cell(0, 2, "22", 880)], quality: true));
        Assert.Null(RefineryTableReader.Agreed([Cell(0, 2, "5522", 880), Cell(0, 4, "5522", 880)], quality: true));
    }

    [Fact]
    public void A_lone_read_does_not_stand_against_a_different_one()
    {
        Assert.Null(RefineryTableReader.Agreed([Cell(0, 1, "510", 1120), Cell(0, 2, "570", 1120)]));
    }

    [Fact]
    public void Figures_read_onto_the_end_of_a_name_are_dropped() =>
        Assert.Equal("MAT EFuAl-S", RefineryTableReader.TrimFigures("MAT EFuAl-S 16ø"));

    [Fact]
    public void The_table_stands_between_its_header_and_the_yield_total()
    {
        var lines = new[]
        {
            new OcrLine("MATERIALS YIELDED (CSCU)", new PixelRect(1010, 576, 214, 15)),
            new OcrLine("QUALITY YIELD", new PixelRect(1345, 576, 140, 15)),
            new OcrLine("YIELD", new PixelRect(1021, 1222, 69, 20)),
        };
        Assert.Equal((591, 1222), RefineryTableReader.Zone(Bar, lines));
        Assert.Null(RefineryTableReader.Zone(Bar, lines.Take(2).ToList()));
    }

    [Fact]
    public void Rows_are_rebuilt_from_the_agreed_cells_and_parse_into_the_table()
    {
        // As read on the first real capture of a running order: the quality of the Quartz row lost its first digit, the
        // Silicon row has a quality only from the strip, a name was garbled past recognition (the strip names it), and a
        // yield was missed (kept as "--" so it keeps its place).
        var lines = new List<OcrLine>
        {
            new("MATERIALS YIELDED (CSCU)", new PixelRect(1010, 576, 214, 15)),
            Name("QUARTZ", 874),
            new("22", new PixelRect(1369, 878, 20, 14)),
            new("99", new PixelRect(1451, 878, 19, 14)),
            Name("SILICON", 1110),
            new("21", new PixelRect(1452, 1115, 18, 14)),
            Name("QI-JANTAINIIJM", 708), // garbled
            new("YIELD", new PixelRect(1021, 1222, 69, 20)),
        };
        var cells = new List<RefineryTableReader.Candidate>
        {
            Cell(0, 1, "522", 880), Cell(0, 2, "522", 880), Cell(0, 3, "522", 880),
            Cell(0, 2, "510", 1122),
            Cell(1, 2, "21", 1122), Cell(1, 4, "21", 1122),
            Cell(0, 1, "344", 720), Cell(0, 2, "344", 720),
            Cell(1, 1, "99", 880), Cell(1, 2, "99", 880),
            Cell(1, 1, "285", 720), Cell(1, 2, "285", 720),
            Cell(2, 2, "96", 880), Cell(2, 3, "96", 880),
            // names from the strip
            Cell(RefineryTableReader.NameColumn, 1, "Quantainium", 720), Cell(RefineryTableReader.NameColumn, 2, "Quantainium", 720),
        };

        var rebuilt = RefineryTableReader.Assemble(Bar, lines, cells, Top, Bottom);
        var panel = TerminalPanelText.Parse(RefineryPanelKind.Processing, rebuilt);

        Assert.Collection(panel.Rows,
            r => Assert.Equal(("Quantainium", 344, 285), (r.Material, r.Quality, r.Yield)),
            r => Assert.Equal(("Quartz", 522, 99, 96), (r.Material, r.Quality, r.Yield, r.ToDo)),
            r => Assert.Equal(("Silicon", 510, 21), (r.Material, r.Quality, r.Yield)));
    }

    [Fact]
    public void A_missing_cell_keeps_its_place_instead_of_shifting_the_yield_into_the_quality()
    {
        var lines = new List<OcrLine> { Name("HEPHAESTANITE", 1035) };
        var cells = new List<RefineryTableReader.Candidate> { Cell(1, 1, "3", 1042), Cell(2, 1, "4", 1042) };

        var row = Assert.Single(TerminalPanelText.Parse(RefineryPanelKind.Processing, RefineryTableReader.Assemble(Bar, lines, cells, Top, Bottom)).Rows);

        Assert.Equal(("Hephaestanite", -1, 3, 4), (row.Material, row.Quality, row.Yield, row.ToDo));
    }

    [Fact]
    public void Construction_materials_have_the_quality_the_game_draws_under_the_name()
    {
        var lines = new List<OcrLine> { Name("CONSTRUCTION MATEFUALS", 632) };
        var cells = new List<RefineryTableReader.Candidate> { Cell(1, 1, "160", 640), Cell(1, 2, "160", 640) };

        var row = Assert.Single(TerminalPanelText.Parse(RefineryPanelKind.Processing, RefineryTableReader.Assemble(Bar, lines, cells, Top, Bottom)).Rows);

        Assert.Equal(("Construction Materials", 0, 160), (row.Material, row.Quality, row.Yield));
    }

    [Fact]
    public void A_read_that_starts_on_a_long_names_lettering_is_not_counted()
    {
        // CONSTRUCTION MATERIALS reaches into the yield's strip: its last letter was read as a 3 (160 came out 3160) at two sizes.
        var lines = new List<OcrLine> { new("CONSTRUCTION MATEFUALS", new PixelRect(1082, 632, 347, 20)) };
        var cells = new List<RefineryTableReader.Candidate>
        {
            new(1, 3, "3160", 641, 1420), new(1, 4, "3160", 641, 1421),
            new(1, 1, "160", 642, 1447), new(1, 2, "160", 642, 1446),
        };

        var row = Assert.Single(TerminalPanelText.Parse(RefineryPanelKind.Processing, RefineryTableReader.Assemble(Bar, lines, cells, Top, Bottom)).Rows);

        Assert.Equal(160, row.Yield);
    }

    [Fact]
    public void Lines_outside_the_table_and_the_done_column_are_kept_as_read()
    {
        var outside = new OcrLine("TIME REMAINING", new PixelRect(1020, 1372, 213, 21));
        var done = new OcrLine("5", new PixelRect(1632, 631, 10, 14));
        var lines = new List<OcrLine> { outside, done, Name("CONSTRUCTION MATERIALS", 627) };

        var rebuilt = RefineryTableReader.Assemble(Bar, lines, [], Top, Bottom);

        Assert.Contains(outside, rebuilt);
        Assert.Contains(done, rebuilt);
    }

    [Fact]
    public void An_enlarged_piece_is_the_piece_times_k_and_keeps_its_colours()
    {
        var bgra = new byte[10 * 10 * 4];
        for (var i = 0; i < 100; i++) { bgra[i * 4] = 200; bgra[i * 4 + 1] = 100; bgra[i * 4 + 2] = 50; bgra[i * 4 + 3] = 255; }
        var f = new Frame(10, 10, bgra);

        var big = FrameScale.Enlarge(f, new PixelRect(2, 3, 4, 5), 3)!;

        Assert.Equal((12, 15), (big.Width, big.Height));
        Assert.Equal(new byte[] { 200, 100, 50, 255 }, big.Bgra[..4]);
        Assert.Equal((4, 5), (FrameScale.Enlarge(f, new PixelRect(2, 3, 4, 5), 1)!.Width, FrameScale.Enlarge(f, new PixelRect(2, 3, 4, 5), 1)!.Height));
        Assert.Null(FrameScale.Enlarge(f, new PixelRect(20, 20, 4, 4), 2));
    }
}
