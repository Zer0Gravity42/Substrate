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
