using Mining.Core.Reading;
using Mining.Core.Refining;

namespace Mining.Core.Tests;

public class RefineryTerminalTextTests
{
    [Theory]
    [InlineData("7m 22s", 442)]
    [InlineData("1h 2m", 3720)]
    [InlineData("45s", 45)]
    [InlineData("2d 4h", 187200)]
    [InlineData("1h O2m", 3720)]
    [InlineData("1h 2M", 3720)]
    [InlineData("7m22s", 442)]
    [InlineData(" 12m 3s ", 723)]
    [InlineData("4h 13m", 15180)]
    [InlineData("31-1 28m", 3 * 3600 + 28 * 60)] // the terminal's h read as two strokes and a dash (first real captures)
    [InlineData("3I-I 28m", 3 * 3600 + 28 * 60)]
    public void Times_read_as_seconds(string text, int seconds) => Assert.Equal(seconds, TerminalText.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("7m 22")]
    [InlineData("22s 7m")]
    [InlineData("7m 7m")]
    [InlineData("soon")]
    [InlineData("0s")]
    [InlineData("--")]
    public void Non_times_give_minus_one(string? text) => Assert.Equal(-1, TerminalText.ParseTime(text));

    [Theory]
    [InlineData("194.00", 194.0)]
    [InlineData("1,234.50 aUEC", 1234.5)]
    [InlineData("12 345", 12345.0)]
    [InlineData("194,00", 194.0)]
    [InlineData("I94.O0", 194.0)]
    [InlineData("7.77", 7.77)]
    public void Amounts_are_read(string text, double value) => Assert.Equal(value, TerminalText.ParseAmount(text), 3);

    [Theory]
    [InlineData("")]
    [InlineData("aUEC")]
    [InlineData("1.2.3")]
    [InlineData("--")]
    public void Non_amounts_give_minus_one(string text) => Assert.Equal(-1, TerminalText.ParseAmount(text));

    [Theory]
    [InlineData("103%", 103)]
    [InlineData("42804 %", 42804)]
    [InlineData("1O3%", 103)]
    [InlineData("103", -1)]
    [InlineData("%", -1)]
    public void Percents_need_their_sign(string text, int value) => Assert.Equal(value, TerminalText.ParsePercent(text));

    [Theory]
    [InlineData("874", 874)]
    [InlineData("8O4", 804)]
    [InlineData("I2S", 125)]
    [InlineData("B8", 88)]
    [InlineData("l0", 10)]
    [InlineData("1,234", 1234)]
    [InlineData("--", -1)]
    [InlineData("", -1)]
    [InlineData("IRON", -1)]
    public void Counts_put_confusable_letters_right(string text, int value) => Assert.Equal(value, TerminalText.ParseCount(text));

    [Theory]
    [InlineData("PYROMETRIC CHROMALYSIS", "Pyrometric Chromalysis")]
    [InlineData("PYR0METRIC CHR0MALYSIS", "Pyrometric Chromalysis")]
    [InlineData("Dinyx Solventaton", "Dinyx Solventation")]
    [InlineData("XCR REACTION", "XCR Reaction")]
    [InlineData("FERRON EXCHANGE", "Ferron Exchange")]
    [InlineData("SETUP WORK ORDER 0", "")]
    [InlineData("", "")]
    public void Methods_snap_to_the_known_list(string text, string method) => Assert.Equal(method, TerminalText.SnapMethod(text));

    [Theory]
    [InlineData("IRON (ORE)", "Iron", false)]
    [InlineData("IRON", "Iron", false)]
    [InlineData("QUANTAINIUM (RAW)", "Quantainium", false)]
    [InlineData("QUANTANIUM", "Quantainium", false)]
    [InlineData("TlN (ORE)", "Tin", false)]
    [InlineData("INERT MATERIALS", "Inert Materials", true)]
    [InlineData("HEPHAESTANITE (RAW)", "Hephaestanite", false)]
    [InlineData("XYZZY", "", false)]
    public void Materials_snap_to_the_catalogue(string text, string material, bool inert)
    {
        Assert.Equal(material, TerminalText.SnapMaterial(text, out var isInert));
        Assert.Equal(inert, isInert);
    }

    [Fact]
    public void A_read_equally_near_two_names_snaps_to_neither() =>
        Assert.Equal("", TerminalText.Snap("ABCE", ["ABCD", "ABCF"], 0.25));

    [Theory]
    [InlineData("LEVSKI", "Levski")]
    [InlineData("HUR-L1 GREEN GLADE STATION", "HUR-L1 Green Glade Station")]
    [InlineData("HUR L1 GREEN GLAOE STATI0N", "HUR-L1 Green Glade Station")]
    [InlineData("CRU-L1 AMBITIOUS DREAM STATION", "CRU-L1 Ambitious Dream Station")]
    [InlineData("STANTON GATEWAY", "Stanton Gateway")]
    [InlineData("WELCOME", "")]
    [InlineData("", "")]
    public void The_terminal_header_names_a_known_station(string text, string station) =>
        Assert.Equal(station, RefineryStations.FromHeader(text));

    [Theory]
    [InlineData("Refinement Center - Levski", "Levski", true)]
    [InlineData("Refinement Processing - MIC-L2", "MIC-L2 Long Forest Station", true)]
    [InlineData("levski", "LEVSKI", true)]
    [InlineData("HUR-L1 Green Glade Station", "HUR-L2 Faithful Dream Station", false)]
    [InlineData("Levski", "", false)]
    public void Picker_log_and_terminal_names_are_one_station(string a, string b, bool same) =>
        Assert.Equal(same, RefineryStations.Same(a, b));

    [Fact]
    public void A_station_unknown_to_the_list_is_kept_as_given() =>
        Assert.Equal("Some New Station", RefineryStations.Canonical("Some New Station"));

    [Fact]
    public void A_setup_panel_is_read_by_its_labels()
    {
        var lines = new List<OcrLine>
        {
            Line("SETUP", 0, 0), Line("WORK ORDER 0", 300, 0),
            Line("PYROMETRIC CHROMALYSIS", 0, 40),
            Line("MATERIALS SELECTED", 0, 80), Line("QUALITY", 200, 80), Line("QTY", 260, 80), Line("YIELD", 320, 80),
            Line("IRON (ORE)", 0, 110), Line("874", 200, 110), Line("484", 260, 110), Line("235", 320, 110),
            Line("INERT MATERIALS  0  120  --", 0, 140),
            Line("TOTAL COST 194.00 aUEC", 0, 200), Line("PROCESSING TIME 7m 22s", 250, 201),
        };
        var panel = TerminalPanelText.Parse(RefineryPanelKind.Setup, lines);

        Assert.Equal(0, panel.OrderNumber);
        Assert.Equal("Pyrometric Chromalysis", panel.Method);
        Assert.Equal(194.0, panel.Cost);
        Assert.Equal(442, panel.Seconds);
        Assert.Equal(2, panel.Rows.Count);
        Assert.Equal(new RefineryRowReading("Iron", 874, 484, 235), panel.Rows[0]);
        Assert.Equal("Inert Materials", panel.Rows[1].Material);
        Assert.Equal(-1, panel.Rows[1].Yield);
    }

    [Fact]
    public void A_processing_panel_is_read_by_its_labels()
    {
        var lines = new List<OcrLine>
        {
            Line("PROCESSING   WORK ORDER 1", 0, 0),
            Line("MATERIALS YIELDED (CSCU)  QUALITY  YIELD  TO DO  DONE", 0, 60),
            Line("IRON  874  235  228  7", 0, 90),
            Line("GOLD  6O2  12  I2  --", 0, 120),
            Line("YIELD 7.77 cSCU", 0, 200), Line("TIME REMAINING 7m 7s", 250, 199),
        };
        var panel = TerminalPanelText.Parse(RefineryPanelKind.Processing, lines);

        Assert.Equal(1, panel.OrderNumber);
        Assert.Equal(427, panel.Seconds);
        Assert.Equal(7.77, panel.YieldSoFar, 3);
        Assert.Equal(new RefineryRowReading("Iron", 874, -1, 235, 228, 7), panel.Rows[0]);
        Assert.Equal(new RefineryRowReading("Gold", 602, -1, 12, 12, -1), panel.Rows[1]);
        Assert.True(RefineryTracker.Usable(panel));
    }

    [Fact]
    public void A_tall_stray_read_does_not_swallow_the_rows_beside_it()
    {
        // A border read as "|" from the header down past two rows: by overlap alone it would take both rows into one.
        var lines = new List<OcrLine>
        {
            new("|", new PixelRect(1012, 700, 6, 300)),
            new("QUARTZ", new PixelRect(1082, 874, 101, 24)), new("522", new PixelRect(1359, 878, 30, 14)), new("99", new PixelRect(1451, 878, 19, 14)),
            new("SILICON", new PixelRect(1082, 954, 97, 20)), new("510", new PixelRect(1359, 958, 30, 14)), new("21", new PixelRect(1451, 958, 18, 14)),
        };

        var panel = TerminalPanelText.Parse(RefineryPanelKind.Processing, lines);

        Assert.Equal(["Quartz", "Silicon"], panel.Rows.Select(r => r.Material));
    }

    [Fact]
    public void A_tall_value_beside_its_label_is_one_row()
    {
        // From the first real capture (Levski, 4K, 2026-12-07): TIME REMAINING is small lettering and "3h 31m" large, both
        // starting at the same height, so their centres are 13 px apart. They are one row; as two, the time was never read.
        var lines = new List<OcrLine>
        {
            new("PROCESSING", new PixelRect(1035, 468, 204, 24)), new("WORK ORDER", new PixelRect(1381, 471, 143, 18)),
            new("1", new PixelRect(1560, 468, 9, 22)),
            new("YIELD", new PixelRect(1021, 1226, 69, 20)), new("1.03", new PixelRect(1466, 1227, 92, 34)), new("cSCU", new PixelRect(1566, 1226, 40, 13)),
            new("TIME REMAINING", new PixelRect(1021, 1376, 212, 20)), new("3h 31m", new PixelRect(1464, 1376, 199, 46)),
        };

        var panel = TerminalPanelText.Parse(RefineryPanelKind.Processing, lines);

        Assert.Equal(3 * 3600 + 31 * 60, panel.Seconds);
        Assert.Equal(1.03, panel.YieldSoFar, 3);
        Assert.Equal(1, panel.OrderNumber);
    }

    [Fact]
    public void Rows_stay_apart_when_their_lettering_does_not_overlap()
    {
        var rows = TerminalPanelText.Rows([new("IRON", new PixelRect(0, 100, 80, 20)), new("GOLD", new PixelRect(0, 130, 80, 20))]);
        Assert.Equal(["IRON", "GOLD"], rows);
    }

    [Fact]
    public void Junk_lines_give_an_empty_panel_the_book_will_not_take()
    {
        var panel = TerminalPanelText.Parse(RefineryPanelKind.Processing, [Line("WELCOME TO LEVSKI", 0, 0), Line("~~ ## ~~", 0, 30)]);
        Assert.Equal(-1, panel.OrderNumber);
        Assert.Equal(-1, panel.Seconds);
        Assert.Empty(panel.Rows);
        Assert.False(RefineryTracker.Usable(panel));
    }

    private static OcrLine Line(string text, int x, int y) => new(text, new PixelRect(x, y, Math.Max(10, text.Length * 9), 18));
}
