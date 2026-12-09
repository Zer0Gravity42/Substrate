using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;
using Mining.Reader.Refinery;

namespace Mining.Reader.Tests;

/// <summary>
/// The refinery terminal reader on pictures drawn to its own description (no game capture exists yet): these show the
/// code does what it says, not that the game looks like this.
/// </summary>
public class RefineryTerminalReaderTests
{
    private const int W = 1920, H = 1080;

    private static Frame Ground() => Fill(new Frame(W, H, new byte[W * H * 4]), new PixelRect(0, 0, W, H), (12, 14, 18));

    private static Frame Fill(Frame f, PixelRect r, (byte R, byte G, byte B) c)
    {
        for (var y = r.Y; y < r.Y + r.Height; y++)
            for (var x = r.X; x < r.X + r.Width; x++)
            {
                var i = (y * f.Width + x) * 4;
                f.Bgra[i] = c.B;
                f.Bgra[i + 1] = c.G;
                f.Bgra[i + 2] = c.R;
                f.Bgra[i + 3] = 255;
            }
        return f;
    }

    /// <summary>A grey header bar with dark "lettering" gaps, and a coloured band under it.</summary>
    private static PixelRect Panel(Frame f, int x, int y, (byte, byte, byte)? band)
    {
        var bar = new PixelRect(x, y, (int)(0.31 * H), (int)(0.0125 * H));
        Fill(f, bar, (200, 202, 205));
        for (var lx = x + 10; lx < x + 120; lx += 9) // letters
            Fill(f, new PixelRect(lx, y + 3, 4, bar.Height - 6), (60, 60, 62));
        if (band is { } b)
            Fill(f, new PixelRect(x, y + bar.Height + 1, bar.Width, (int)(0.03 * H)), b);
        return bar;
    }

    private static readonly (byte, byte, byte) Red = (150, 30, 40), Amber = (210, 125, 60), Green = (175, 195, 100);

    // ---- Pyro's terminal (measured on Pyro Gateway at 4K, 2026-12-09): the panel's header is a hatched block in the state's
    // colour, and the sections stand under dim blue-grey bars about 0.318 of the screen height wide. Where the player stands
    // tilts and shifts the screen, so nothing here may depend on exact positions.

    private static readonly (byte, byte, byte) PyroRed = (147, 55, 46), PyroOrange = (174, 95, 34), PyroGreen = (155, 156, 70);

    /// <summary>Draws one Pyro panel's header and <paramref name="bars"/> section bars; <paramref name="tilt"/> shifts rows down by that much per pixel to the right.</summary>
    private static PixelRect PyroPanel(Frame f, int x, int y, (byte, byte, byte) hatch, int bars = 2, double tilt = 0)
    {
        int Tilt(int px) => (int)((px - x) * tilt);
        var width = (int)(0.318 * H);
        var barHeight = (int)(0.0153 * H);
        // the hatched block: diagonal stripes, bright in the state's colour and dark between
        var hx = x + (int)(0.006 * H);
        var hy = y - (int)(0.0486 * H);
        for (var px = hx; px < hx + (int)(0.1324 * H); px++)
            for (var py = 0; py < (int)(0.0218 * H); py++)
                if ((px + py) % 8 < 4) Fill(f, new PixelRect(px, hy + py + Tilt(px), 1, 1), hatch);
        for (var i = 0; i < bars; i++)
            for (var px = x; px < x + width; px++)
            {
                var lettering = px - x is > 10 and < 120 && (px - x) % 9 < 4;
                Fill(f, new PixelRect(px, y + i * (int)(0.19 * H) + Tilt(px), 1, barHeight), lettering ? ((byte)219, (byte)213, (byte)219) : ((byte)92, (byte)90, (byte)99));
            }
        return new PixelRect(x, y, width, barHeight);
    }

    [Theory]
    [InlineData(147, 55, 46, RefineryPanelKind.Setup)]
    [InlineData(174, 95, 34, RefineryPanelKind.Processing)]
    [InlineData(155, 156, 70, RefineryPanelKind.Completed)]
    public void A_Pyro_panel_is_found_by_its_bars_and_its_state_by_the_hatched_block(int r, int g, int b, RefineryPanelKind kind)
    {
        var f = Ground();
        var bar = PyroPanel(f, 520, 300, ((byte)r, (byte)g, (byte)b));
        var bars = new RefineryTerminalReader(null).FindBars(f);

        var found = Assert.Single(bars);
        Assert.Equal(kind, found.Kind);
        Assert.InRange(found.Bar.X, bar.X - 6, bar.X + 6);
        Assert.InRange(found.Bar.Y, bar.Y - 6, bar.Y + 6);
        Assert.InRange(found.Bar.Width, bar.Width - 8, bar.Width + 8);
    }

    [Fact]
    public void A_tilted_and_shifted_Pyro_screen_is_still_found()
    {
        var f = Ground();
        PyroPanel(f, 640, 330, PyroRed, bars: 3, tilt: 0.025);
        var found = Assert.Single(new RefineryTerminalReader(null).FindBars(f));
        Assert.Equal(RefineryPanelKind.Setup, found.Kind);
    }

    [Fact]
    public void Two_Pyro_panels_side_by_side_are_found_left_to_right()
    {
        var f = Ground();
        PyroPanel(f, 1100, 300, PyroGreen);
        PyroPanel(f, 300, 300, PyroOrange);
        var bars = new RefineryTerminalReader(null).FindBars(f);
        Assert.Equal([RefineryPanelKind.Processing, RefineryPanelKind.Completed], bars.Select(b => b.Kind));
    }

    [Fact]
    public void Narrow_section_bars_orange_lettering_and_a_lone_dim_bar_are_not_Pyro_panels()
    {
        var f = Ground();
        // the station-profile column: bars 0.24 of the height wide with orange lettering above them
        var narrow = (int)(0.24 * H);
        for (var i = 0; i < 3; i++) Fill(f, new PixelRect(100, 300 + i * 150, narrow, 16), (92, 90, 99));
        for (var x = 100; x < 100 + narrow; x += 6) Fill(f, new PixelRect(x, 270, 3, 12), PyroOrange);
        // one panel-wide dim bar on its own is a heading, not a work order
        Fill(f, new PixelRect(900, 300, (int)(0.318 * H), 16), (92, 90, 99));
        Assert.Empty(new RefineryTerminalReader(null).FindBars(f));
    }

    [Fact]
    public void Panel_wide_dim_bars_with_no_hatched_block_above_say_nothing()
    {
        var f = Ground();
        var width = (int)(0.318 * H);
        for (var i = 0; i < 2; i++) Fill(f, new PixelRect(520, 300 + i * 200, width, 16), (92, 90, 99));
        Assert.Empty(new RefineryTerminalReader(null).FindBars(f));
    }

    [Fact]
    public void Pyros_station_is_read_from_the_big_title_far_over_the_panel_not_from_the_profile_column_beside_it()
    {
        var f = Ground();
        var bar = PyroPanel(f, 520, 400, PyroOrange);
        var unit = bar.Width;
        var titleY = bar.Y - (int)(0.31 * unit);   // the terminal's title: "PYRO GATEWAY" (measured 0.28 to 0.34 of the bar's width over it)
        var profileY = bar.Y - (int)(0.10 * unit); // the station-profile column's "// MATERIAL SPECIALIZATIONS"
        var reader = new RefineryTerminalReader(new FakeText(region =>
        {
            var lines = new List<OcrLine>();
            if (region.Y <= titleY && titleY < region.Y + region.Height) lines.Add(new OcrLine("PYRO GATEWAY", new PixelRect(region.X + 40, titleY, 200, 24)));
            if (region.Y <= profileY && profileY < region.Y + region.Height) lines.Add(new OcrLine("// MATERIAL SPECIALIZATIONS", new PixelRect(region.X + 40, profileY, 260, 14)));
            return lines;
        }));

        var read = reader.Read(f, reader.FindBars(f), lookForNotice: false);

        Assert.Equal("PYRO GATEWAY", read.StationText);
    }

    [Fact]
    public void Bars_with_a_state_band_are_found_left_to_right()
    {
        var f = Ground();
        var a = Panel(f, 900, 300, Amber);
        var s = Panel(f, 300, 300, Red);
        var bars = new RefineryTerminalReader(null).FindBars(f);

        Assert.Equal(2, bars.Count);
        Assert.Equal(RefineryPanelKind.Setup, bars[0].Kind);
        Assert.Equal(RefineryPanelKind.Processing, bars[1].Kind);
        Assert.InRange(bars[0].Bar.X, s.X - 2, s.X + 2);
        Assert.InRange(bars[0].Bar.Width, s.Width - 4, s.Width + 4);
        Assert.InRange(bars[1].Bar.Y, a.Y - 2, a.Y + 2);
    }

    [Fact]
    public void A_bar_without_a_band_and_an_empty_screen_give_nothing()
    {
        var f = Ground();
        Panel(f, 300, 300, null);
        Assert.Empty(new RefineryTerminalReader(null).FindBars(f));
        Assert.Empty(new RefineryTerminalReader(null).FindBars(Ground()));
    }

    [Fact]
    public void A_wide_lit_wall_is_not_a_bar()
    {
        var f = Ground();
        Fill(f, new PixelRect(0, 500, W, 14), (200, 200, 200));
        Fill(f, new PixelRect(0, 515, W, 30), Red);
        Assert.Empty(new RefineryTerminalReader(null).FindBars(f));
    }

    [Theory]
    [InlineData(150, 30, 40, RefineryPanelKind.Setup)]
    [InlineData(210, 125, 60, RefineryPanelKind.Processing)]
    [InlineData(175, 195, 100, RefineryPanelKind.Completed)]
    [InlineData(120, 120, 125, RefineryPanelKind.None)]
    [InlineData(40, 80, 200, RefineryPanelKind.None)]
    [InlineData(20, 10, 10, RefineryPanelKind.None)]
    public void Band_colours_say_the_panel_state(int r, int g, int b, RefineryPanelKind kind) =>
        Assert.Equal(kind, RefineryTerminalReader.KindOfColour(r, g, b));

    [Fact]
    public void Read_parses_each_panel_and_finds_the_station_over_them()
    {
        var f = Ground();
        Panel(f, 300, 300, Amber);
        var reader = new RefineryTerminalReader(new FakeText(region =>
            region.Y < 300
                ? [new OcrLine("REFINEMENT CENTER", new PixelRect(300, 200, 200, 20)), new OcrLine("LEVSKI", new PixelRect(300, 240, 100, 20))]
                : [
                    new OcrLine("PROCESSING  WORK ORDER 1", new PixelRect(300, 300, 300, 18)),
                    new OcrLine("IRON  874  235  228  7", new PixelRect(300, 360, 300, 18)),
                    new OcrLine("TIME REMAINING 7m 7s", new PixelRect(300, 400, 300, 18)),
                ]));
        var bars = reader.FindBars(f);
        var read = reader.Read(f, bars, lookForNotice: false);

        var panel = Assert.Single(read.Panels);
        Assert.Equal(RefineryPanelKind.Processing, panel.Kind);
        Assert.Equal(1, panel.OrderNumber);
        Assert.Equal(427, panel.Seconds);
        Assert.Equal("LEVSKI", read.StationText);
        Assert.False(read.Delivered);
    }

    [Fact]
    public void Without_text_recognition_nothing_is_read()
    {
        var f = Ground();
        Panel(f, 300, 300, Amber);
        var reader = new RefineryTerminalReader(new FakeText(_ => [], available: false));
        Assert.Same(RefineryScreenReading.Empty, reader.Read(f, reader.FindBars(f), lookForNotice: true));
    }

    [Theory]
    [InlineData("WORK ORDER DELIVERED", true)]
    [InlineData("W0RK 0RDER DELIVERED", true)]
    [InlineData("work order delivered.", true)]
    [InlineData("ORDER DELIVERED", true)]
    [InlineData("DELIVERED", false)]
    [InlineData("WORK ORDER", false)]
    public void The_delivered_notice_is_known_by_its_words(string text, bool delivered) =>
        Assert.Equal(delivered, RefineryTerminalReader.IsDeliveredText(text));

    private sealed class FakeText(Func<PixelRect, IReadOnlyList<OcrLine>> answer, bool available = true) : ITextReader
    {
        public bool Available => available;
        public string? Warning => null;
        public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep) => answer(region);
    }
}
