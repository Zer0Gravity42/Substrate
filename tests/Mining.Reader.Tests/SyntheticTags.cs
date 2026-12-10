using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Tests;

/// <summary>
/// Draws tag-like boxes (an icon, then light digits) on a dark frame, for tests that need a ship
/// pair, several contacts or an unknown icon: no native screenshot of those exists yet. The glyphs
/// are blocky pixel art 12 px high (the tag digit height at the 2160 px reference), not a game font.
/// </summary>
internal sealed class SyntheticTags
{
    /// <summary>Tag colours of one ship HUD (sky behind, translucent box, text, rock pin, unknown icon).</summary>
    public sealed record Palette((byte R, byte G, byte B) Sky, (byte R, byte G, byte B) Box, (byte R, byte G, byte B) Text,
        (byte R, byte G, byte B) Pin, (byte R, byte G, byte B) Alien);

    /// <summary>Argo MOLE: orange HUD, cyan-white text (colours measured on the fixtures).</summary>
    public static readonly Palette Orange = new((0x00, 0x4b, 0x76), (0x50, 0x52, 0x58), (0xbc, 0xff, 0xff), (0xff, 0xad, 0x7d), (0x90, 0x60, 0xff));

    /// <summary>Gatac Hyun: indigo HUD, lavender-white text, indigo pin (approximate, from the reference shot).</summary>
    public static readonly Palette Indigo = new((0x05, 0x20, 0x30), (0x3a, 0x30, 0x9a), (0xe0, 0xc8, 0xff), (0x9c, 0x7c, 0xff), (0xff, 0x60, 0x40));

    /// <summary>Anvil Gladiator: teal HUD, cyan text whose weakest channel is only about 0x7e (measured on a PTU capture).</summary>
    public static readonly Palette Anvil = new((0x00, 0x15, 0x16), (0x04, 0x66, 0x5c), (0x7e, 0xfa, 0xff), (0x38, 0xff, 0xe9), (0x90, 0x60, 0xff));

    private readonly Palette _p;

    public static readonly IReadOnlyDictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
    {
        ['0'] = [".#####.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####."],
        ['1'] = ["...##..", "..###..", ".####..", "...##..", "...##..", "...##..", "...##..", "...##..", "...##..", "...##..", "...##..", ".######"],
        ['2'] = [".#####.", "##...##", ".....##", ".....##", "....##.", "...##..", "..##...", ".##....", "##.....", "##.....", "##.....", "#######"],
        ['5'] = ["#######", "##.....", "##.....", "######.", ".....##", ".....##", ".....##", ".....##", ".....##", "##...##", "##...##", ".#####."],
        ['4'] = ["....##.", "...###.", "..####.", ".##.##.", "##..##.", "##..##.", "#######", "....##.", "....##.", "....##.", "....##.", "....##."],
        ['3'] = [".#####.", "##...##", ".....##", ".....##", "....##.", "..###..", "....##.", ".....##", ".....##", ".....##", "##...##", ".#####."],
        ['6'] = ["..####.", ".##....", "##.....", "##.....", "######.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####."],
        ['7'] = ["#######", ".....##", "....##.", "....##.", "...##..", "...##..", "..##...", "..##...", "..##...", ".##....", ".##....", ".##...."],
        ['8'] = [".#####.", "##...##", "##...##", "##...##", ".##.##.", "..###..", ".##.##.", "##...##", "##...##", "##...##", "##...##", ".#####."],
        ['9'] = [".#####.", "##...##", "##...##", "##...##", "##...##", "##...##", ".######", ".....##", ".....##", ".....##", "....##.", ".####.."],
        // Comma: rows 10-13 relative to the digit top (it hangs below the baseline).
        [','] = ["##", "##", ".#", "#."],
    };

    /// <summary>
    /// Bold digits like the Gatac Hyun's (measured on 044156 and 044338: 3 px strokes, digits 9-10 px wide and
    /// 12 high, i.e. wider than <c>0.62 H</c>). The 4 is drawn as its light-text mask looks on 044338: the
    /// crossbar runs two columns past the stem, and below the crossbar only one column of the stem is light enough.
    /// </summary>
    public static readonly IReadOnlyDictionary<char, string[]> BoldGlyphs = new Dictionary<char, string[]>
    {
        ['0'] = [".#######.", "###...###", "###...###", "###...###", "###...###", "###...###", "###...###", "###...###", "###...###", "###...###", "###...###", ".#######."],
        ['1'] = ["#####.", "#####.", "..###.", "..###.", "..###.", "..###.", "..###.", "..###.", "..###.", "..###.", "..###.", "..###."],
        ['3'] = [".#######.", "###...###", "......###", "......###", "....####.", "...####..", "....####.", "......###", "......###", "......###", "###...###", ".#######."],
        ['4'] = ["....###..", "...####..", "..##.##..", ".##..##..", "##...##..", "##...##..", "#########", "#########", "......#..", "......#..", "......#..", "......#.."],
        // Comma: rows 10-13 relative to the digit top (it hangs below the baseline).
        [','] = ["###", "###", ".##", "##."],
    };

    public static readonly string[] PinIcon =
    [
        ".....######.....",
        "...##########...",
        "..####....####..",
        ".###........###.",
        ".###........###.",
        ".###........###.",
        "..###......###..",
        "...###....###...",
        "....###..###....",
        ".....######.....",
        "......####......",
        ".......##.......",
        "................",
        "................",
        "................",
        "...##########...",
        ".##############.",
        "################",
        "################",
        ".##############.",
        "...##########...",
    ];

    public static readonly string[] AlienIcon =
    [
        "################",
        "################",
        "##............##",
        "##............##",
        "##..########..##",
        "##..########..##",
        "##..##....##..##",
        "##..##....##..##",
        "##..##....##..##",
        "##..##....##..##",
        "##..##....##..##",
        "##..########..##",
        "##..########..##",
        "##............##",
        "##............##",
        "################",
        "################",
        "################",
        "################",
        "##............##",
        "################",
    ];

    /// <summary>A targeted-ship strip icon (three slanted IR bars), 12 x 14 px: shorter than a rock pin.</summary>
    public static readonly string[] StripIcon =
    [
        "..##..##..##",
        "..##..##..##",
        ".##..##..##.",
        ".##..##..##.",
        ".##..##..##.",
        "##..##..##..",
        "##..##..##..",
        "##..##..##..",
        ".##..##..##.",
        ".##..##..##.",
        ".##..##..##.",
        "..##..##..##",
        "..##..##..##",
        "..##..##..##",
    ];

    /// <summary>Strip colours measured on the Argo captures: dark-violet box, violet icon.</summary>
    public static readonly (byte R, byte G, byte B) StripBox = (0x28, 0x23, 0x69);
    public static readonly (byte R, byte G, byte B) StripViolet = (0x93, 0x6c, 0xf3);

    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _bgra;
    private readonly double _scale;

    /// <param name="scale">Draws everything this many times larger (nearest neighbour), to imitate a different HUD scale.</param>
    public SyntheticTags(int width = 400, int height = 120, double scale = 1.0, Palette? palette = null)
    {
        _p = palette ?? Orange;
        _scale = scale;
        _width = (int)Math.Round(width * scale);
        _height = (int)Math.Round(height * scale);
        _bgra = new byte[_width * _height * 4];
        Fill(0, 0, width, height, _p.Sky);
    }

    public Frame Frame => new(_width, _height, _bgra);

    /// <summary>
    /// Draws a tag whose box starts at (x, y) in unscaled pixels; returns the box rectangle (unscaled).
    /// <paramref name="iconGap"/> is the blank columns between the icon and the text (8 = 0.67 digit heights;
    /// the game measures about 0.55).
    /// <paramref name="font"/> is the glyph art (default <see cref="Glyphs"/>; <see cref="BoldGlyphs"/> for Hyun-like digits).
    /// The text starts at (x + 22 + iconGap, y + 7).
    /// </summary>
    public PixelRect AddTag(int x, int y, string text, bool rockIcon = true, int iconGap = 8, IReadOnlyDictionary<char, string[]>? font = null)
    {
        font ??= Glyphs;
        var textWidth = text.Sum(c => font[c][0].Length + 2) - 2;
        var box = new PixelRect(x, y, 6 + 16 + iconGap + textWidth + 6, 26);
        Fill(box.X, box.Y, box.Width, box.Height, _p.Box);
        Art(x + 6, y + 3, rockIcon ? PinIcon : AlienIcon, rockIcon ? _p.Pin : _p.Alien);
        var cx = x + 6 + 16 + iconGap;
        foreach (var c in text)
        {
            var art = font[c];
            Art(cx, c == ',' ? y + 7 + 10 : y + 7, art, _p.Text);
            cx += art[0].Length + 2;
        }
        return box;
    }

    /// <summary>
    /// Draws one box of the targeted-ship strip at (x, y), unscaled: a 20 px dark-violet box, a small violet
    /// icon, then the value. Returns the box's content (icon and text, without the box's padding).
    /// </summary>
    public PixelRect AddStripTag(int x, int y, string text)
    {
        var textWidth = text.Sum(c => Glyphs[c][0].Length + 2) - 2;
        var iconWidth = StripIcon[0].Length;
        Fill(x, y, 6 + iconWidth + 6 + textWidth + 6, 20, StripBox);
        Art(x + 6, y + 3, StripIcon, StripViolet);
        var cx = x + 6 + iconWidth + 6;
        foreach (var c in text)
        {
            var art = Glyphs[c];
            Art(cx, c == ',' ? y + 4 + 10 : y + 4, art, _p.Text);
            cx += art[0].Length + 2;
        }
        return new PixelRect(x + 6, y + 3, iconWidth + 6 + textWidth, 15);
    }

    /// <summary>Light text with no icon in front of it, like a HUD readout.</summary>
    public void AddBareText(int x, int y, string text, IReadOnlyDictionary<char, string[]>? font = null)
    {
        font ??= Glyphs;
        var cx = x;
        foreach (var c in text)
        {
            var art = font[c];
            Art(cx, c == ',' ? y + 10 : y, art, _p.Text);
            cx += art[0].Length + 2;
        }
    }

    /// <summary>A solid rectangle in the text colour (unscaled), e.g. a light HUD bar beside a tag.</summary>
    public void AddBar(int x, int y, int w, int h) => Fill(x, y, w, h, _p.Text);

    private void Art(int x, int y, string[] rows, (byte R, byte G, byte B) colour)
    {
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] == '#')
                    Fill(x + c, y + r, 1, 1, colour);
    }

    /// <summary>Fills an unscaled rectangle, scaled to the frame.</summary>
    private void Fill(int x, int y, int w, int h, (byte R, byte G, byte B) colour)
    {
        var x0 = (int)Math.Round(x * _scale);
        var y0 = (int)Math.Round(y * _scale);
        var x1 = (int)Math.Round((x + w) * _scale);
        var y1 = (int)Math.Round((y + h) * _scale);
        for (var py = Math.Max(0, y0); py < Math.Min(_height, y1); py++)
            for (var px = Math.Max(0, x0); px < Math.Min(_width, x1); px++)
            {
                var o = (py * _width + px) * 4;
                _bgra[o] = colour.B;
                _bgra[o + 1] = colour.G;
                _bgra[o + 2] = colour.R;
                _bgra[o + 3] = 255;
            }
    }
}
