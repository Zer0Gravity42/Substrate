using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;

namespace Mining.Reader.Tests;

/// <summary>
/// A composition row of the Gatac panel: dim purple figures (low green, so low in the locator's ink measure) on the same
/// line as bright letters. The line's level comes from the letters; the figures must not drop out of the line.
/// </summary>
public class PanelLocatorDimGlyphTests
{
    private const int W = 260, H = 40, Top = 12, Cap = 14;

    private static Frame Row(bool withLetters)
    {
        var bgra = new byte[W * H * 4];
        for (var i = 0; i < W * H; i++) Set(bgra, i, 0x40, 0x15, 0x30); // dark violet space
        foreach (var x in new[] { 10, 22, 34 }) Fill(bgra, x, 8, 0xE0, 0x9A, 0xFF); // purple figures: ink 0x9A
        if (withLetters)
            foreach (var x in new[] { 80, 94, 108, 122, 136, 150 }) Fill(bgra, x, 10, 0xF0, 0xF0, 0xF0); // white letters
        return new Frame(W, H, bgra);
    }

    private static void Fill(byte[] bgra, int x0, int width, byte r, byte g, byte b)
    {
        for (var y = Top; y < Top + Cap; y++)
            for (var x = x0; x < x0 + width; x++)
                Set(bgra, y * W + x, r, g, b);
    }

    private static void Set(byte[] bgra, int i, byte r, byte g, byte b)
    {
        bgra[i * 4] = b;
        bgra[i * 4 + 1] = g;
        bgra[i * 4 + 2] = r;
        bgra[i * 4 + 3] = 0xFF;
    }

    private static PanelLine OneLine(Frame f) =>
        Assert.Single(PanelLocator.LinesIn(PanelLocator.Analyse(f), new PixelRect(0, 0, W, H), Cap));

    [Fact]
    public void Dim_figures_stay_in_a_line_whose_level_comes_from_bright_letters()
    {
        var line = OneLine(Row(withLetters: true));

        Assert.Equal(9, line.Glyphs.Count);
        Assert.Equal([10, 22, 34], line.Glyphs.Take(3).Select(g => g.Bounds.X));
        Assert.All(line.Glyphs.Take(3), g => Assert.Equal(Cap, g.Bounds.Height));
    }

    [Fact]
    public void Dim_figures_alone_read_at_their_own_level_as_before()
    {
        var line = OneLine(Row(withLetters: false));

        Assert.Equal([10, 22, 34], line.Glyphs.Select(g => g.Bounds.X));
    }
}
