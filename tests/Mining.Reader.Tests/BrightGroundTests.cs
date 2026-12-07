using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;
using Mining.Reader.Ping;

namespace Mining.Reader.Tests;

/// <summary>
/// A close-up rock on sunlit sand: the ground's own ink (the lesser of red and green, about 133) is above the 128 level that
/// joins pixels into components, so the panel's text fused with the ground; and a ping tag over a pale sky has a plate
/// brighter than the level its band teaches.
/// </summary>
public class BrightGroundTests
{
    private static void Set(byte[] bgra, int i, byte r, byte g, byte b)
    {
        bgra[i * 4] = b;
        bgra[i * 4 + 1] = g;
        bgra[i * 4 + 2] = r;
        bgra[i * 4 + 3] = 0xFF;
    }

    private static void Fill(Frame f, int x0, int y0, int w, int h, byte r, byte g, byte b)
    {
        for (var y = y0; y < y0 + h; y++)
            for (var x = x0; x < x0 + w; x++)
                Set(f.Bgra, y * f.Width + x, r, g, b);
    }

    private static Frame Ground(int w, int h, byte r, byte g, byte b)
    {
        var f = new Frame(w, h, new byte[w * h * 4]);
        Fill(f, 0, 0, w, h, r, g, b);
        return f;
    }

    [Fact]
    public void Sunlit_sand_does_not_swallow_a_panels_text_lines()
    {
        const int W = 300, H = 120, Cap = 14;
        var f = Ground(W, H, 165, 133, 108); // measured on the 2026-12-07 close-up: min(R,G) about 133
        foreach (var top in new[] { 10, 40, 70 })
            for (var x = 20; x < 20 + 8 * 18; x += 18)
                Fill(f, x, top, 10, Cap, 255, 255, 255);

        var lines = PanelLocator.LinesIn(PanelLocator.Analyse(f), new PixelRect(0, 0, W, H), Cap);

        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.Equal(8, l.Glyphs.Count));
    }

    [Fact]
    public void A_dark_backdrop_keeps_the_fixed_level_and_a_bright_one_lifts_it()
    {
        static byte[] Plane(byte v) => Enumerable.Repeat(v, 1000).ToArray();

        Assert.Equal(PanelLocator.ComponentInk, PanelLocator.ComponentLevel(Plane(20)));
        Assert.Equal(PanelLocator.ComponentInk, PanelLocator.ComponentLevel(Plane(109)));
        Assert.Equal(133 + PanelLocator.BrightMargin, PanelLocator.ComponentLevel(Plane(133)));
        Assert.Equal(PanelLocator.BrightCeiling, PanelLocator.ComponentLevel(Plane(250)));
    }

    [Fact]
    public void A_pale_pink_pin_and_a_plate_brighter_than_the_band_still_give_the_glyphs()
    {
        // Pale sky behind, a violet plate (value 170) and white digits on it, a pin blown out to pale pink beside it.
        var f = Ground(3840, 2160, 120, 120, 125);
        Fill(f, 1871, 663, 26, 32, 255, 208, 255);   // the pin: hue 150, saturation 47, value 255
        Fill(f, 1904, 657, 100, 46, 120, 90, 170);   // the plate: hue 131, value 170, above the level the band teaches (160)
        for (var i = 0; i < 5; i++) Fill(f, 1912 + i * 17, 672, 13, 19, 255, 255, 255);

        var reading = Assert.Single(new PlateTagReader(GlyphNet.FromBytes(ZeroNet()), null).Read(f));

        Assert.Equal(PlateTagReader.ReasonUnsureGlyph, reading.Reason); // glyphs were cut (a zero network cannot name them)
        Assert.Equal(5, reading.Raw!.Length);
    }

    private static byte[] ZeroNet()
    {
        var floats = 16 * 9 + 16 + 32 * 16 * 9 + 32 + 48 * 32 * 9 + 48 + 96 * 435 + 96 + 12 * 96 + 12;
        var data = new byte[8 + floats * 4];
        "GNET"u8.CopyTo(data);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 1);
        return data;
    }
}
