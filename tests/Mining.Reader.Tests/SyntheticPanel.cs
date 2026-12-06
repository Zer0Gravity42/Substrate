using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Tests;

/// <summary>
/// Draws a scan-panel-like block on a frame for tests: a "SCAN RESULTS" header with a thin rule
/// under it, the header values, an optional badge box and composition rows. The glyphs are blocky
/// 5x7 pixel art drawn at 2x (14 px high, inside the reference header height range), not a game
/// font; colours follow the Argo MOLE (green header, orange labels, white values).
/// </summary>
internal sealed class SyntheticPanel
{
    public const int Scale = 2;
    public const int GlyphHeight = 7 * Scale;
    public const int Gap = 2;          // between glyphs
    public const int SpaceWidth = 8;   // a word gap (more than 0.3 glyph heights)
    public const int LineStep = 24;

    public static readonly (byte R, byte G, byte B) Sky = (0x05, 0x20, 0x40);
    public static readonly (byte R, byte G, byte B) White = (0xf0, 0xff, 0xff);
    public static readonly (byte R, byte G, byte B) Orange = (0xff, 0xa0, 0x70);
    public static readonly (byte R, byte G, byte B) Header = (0x9a, 0xff, 0xd1);
    public static readonly (byte R, byte G, byte B) GreenFill = (0x20, 0x96, 0x28);
    public static readonly (byte R, byte G, byte B) RedFill = (0xc0, 0x20, 0x20);
    public static readonly (byte R, byte G, byte B) YellowFill = (0xd0, 0xc0, 0x20);

    public static readonly IReadOnlyDictionary<char, string[]> Font = new Dictionary<char, string[]>
    {
        ['A'] = [".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#"],
        ['B'] = ["####.", "#...#", "#...#", "####.", "#...#", "#...#", "####."],
        ['C'] = [".###.", "#...#", "#....", "#....", "#....", "#...#", ".###."],
        ['D'] = ["####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####."],
        ['E'] = ["#####", "#....", "#....", "####.", "#....", "#....", "#####"],
        ['G'] = [".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###."],
        ['I'] = ["#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####"],
        ['L'] = ["#....", "#....", "#....", "#....", "#....", "#....", "#####"],
        ['M'] = ["#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#"],
        ['N'] = ["#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#"],
        ['O'] = [".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###."],
        ['P'] = ["####.", "#...#", "#...#", "####.", "#....", "#....", "#...."],
        ['R'] = ["####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#"],
        ['S'] = [".####", "#....", "#....", ".###.", "....#", "....#", "####."],
        ['T'] = ["#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.."],
        ['U'] = ["#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###."],
        ['V'] = ["#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.."],
        ['W'] = ["#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#"],
        ['Y'] = ["#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.."],
        ['0'] = [".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###."],
        ['1'] = ["..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###."],
        ['2'] = [".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####"],
        ['3'] = ["####.", "....#", "....#", ".###.", "....#", "....#", "####."],
        ['4'] = ["...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#."],
        ['5'] = ["#####", "#....", "####.", "....#", "....#", "#...#", ".###."],
        ['6'] = [".###.", "#....", "#....", "####.", "#...#", "#...#", ".###."],
        ['7'] = ["#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..."],
        ['8'] = [".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###."],
        ['9'] = [".###.", "#...#", "#...#", ".####", "....#", "....#", ".###."],
        ['.'] = [".", ".", ".", ".", ".", ".", "#"],
        [':'] = [".", "#", ".", ".", ".", "#", "."],
        ['%'] = ["##...#", "##..#.", "...#..", "..#...", ".#....", "#...##", "#...##"],
        ['('] = [".#", "#.", "#.", "#.", "#.", "#.", ".#"],
        [')'] = ["#.", ".#", ".#", ".#", ".#", ".#", "#."],
    };

    private readonly int _w;
    private readonly int _h;
    private readonly byte[] _bgra;

    public SyntheticPanel(int width, int height)
    {
        _w = width;
        _h = height;
        _bgra = new byte[width * height * 4];
        Fill(0, 0, width, height, Sky);
    }

    public Frame Frame => new(_w, _h, (byte[])_bgra.Clone());

    private readonly List<(PixelRect Box, char Ch)> _drawn = [];

    /// <summary>
    /// What a perfect text reader would read in <paramref name="region"/> of this panel drawn at
    /// <paramref name="scale"/> (the frame resized by that factor): every drawn character whose centre lies
    /// inside, left to right, a space wherever the drawing left a word gap. Lines are joined by a space.
    /// </summary>
    public string TextIn(PixelRect region, double scale = 1.0)
    {
        var inside = _drawn.Where(d =>
        {
            var cx = (d.Box.X + d.Box.Width / 2.0) * scale;
            var cy = (d.Box.Y + d.Box.Height / 2.0) * scale;
            return cx >= region.X && cx < region.X + region.Width && cy >= region.Y && cy < region.Y + region.Height;
        }).OrderBy(d => d.Box.Y).ThenBy(d => d.Box.X).ToList();
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < inside.Count; i++)
        {
            if (i > 0 && (inside[i].Box.Y != inside[i - 1].Box.Y || inside[i].Box.X - (inside[i - 1].Box.X + inside[i - 1].Box.Width) > Gap))
                sb.Append(' ');
            sb.Append(inside[i].Ch);
        }
        return sb.ToString();
    }

    public void Fill(int x, int y, int w, int h, (byte R, byte G, byte B) c)
    {
        for (var yy = Math.Max(0, y); yy < Math.Min(_h, y + h); yy++)
            for (var xx = Math.Max(0, x); xx < Math.Min(_w, x + w); xx++)
            {
                var o = (yy * _w + xx) * 4;
                _bgra[o] = c.B;
                _bgra[o + 1] = c.G;
                _bgra[o + 2] = c.R;
                _bgra[o + 3] = 0xff;
            }
    }

    /// <summary>Draws text with its top-left at (x, y); returns the x after it. <paramref name="touch"/> draws the given character index flush against the previous one.</summary>
    public int Text(int x, int y, string text, (byte R, byte G, byte B) c, int touch = -1)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == ' ')
            {
                x += SpaceWidth - Gap;
                continue;
            }
            if (i == touch) x -= Gap;
            var rows = Font[ch];
            _drawn.Add((new PixelRect(x, y, rows[0].Length * Scale, GlyphHeight), ch));
            for (var r = 0; r < rows.Length; r++)
                for (var col = 0; col < rows[r].Length; col++)
                    if (rows[r][col] == '#')
                        Fill(x + col * Scale, y + r * Scale, Scale, Scale, c);
            x += rows[0].Length * Scale + Gap;
        }
        return x;
    }

    public static int TextWidth(string text) =>
        text.Sum(ch => ch == ' ' ? SpaceWidth - Gap : Font[ch][0].Length * Scale + Gap) - Gap;

    /// <summary>What <see cref="Draw"/> puts on the panel.</summary>
    public sealed record Content(string Mass, string Resistance, string Instability, string Scu,
        IReadOnlyList<(string Percent, string Name, string Quality)> Rows, (byte R, byte G, byte B)? BadgeFill,
        string OreLine = "SAVRILIUM (ORE)", int TouchRow = -1, int TouchIndex = -1, string? BadgeText = null);

    public static Content Default(params (string, string, string)[] rows) => new("21832", "68%", "214.07", "14.74",
        rows.Length > 0 ? rows : [("14.41%", "SAVRILIUM (ORE)", "636"), ("34.66%", "SAVRILIUM (ORE)", "322"), ("5.40%", "GOLD (ORE)", "553"), ("45.51%", "INERT MATERIALS", "0")],
        GreenFill);

    /// <summary>The located lines of a drawn panel, header first, as transcriptions for <see cref="Panel.PanelHarvester"/>.</summary>
    public static IReadOnlyList<string> Labels(Content c) =>
    [
        "SCAN RESULTS", c.OreLine, "MASS: " + c.Mass, "RESISTANCE: " + c.Resistance, "INSTABILITY: " + c.Instability,
        "COMPOSITION " + c.Scu + " SCU", .. c.Rows.Select(r => $"{r.Percent} {r.Name} {r.Quality}"),
    ];

    /// <summary>Draws the panel with its header's top-left at (x, y).</summary>
    public void Draw(int x, int y, Content c)
    {
        var headerWidth = Text(x, y, "SCAN RESULTS", Header) - Gap - x;
        var ruleWidth = headerWidth * 23 / 10;
        Fill(x - 3, y + GlyphHeight + 6, ruleWidth, 1, Orange);

        var valueX = x + 150;
        var ly = y + 34;
        Text(x, ly, c.OreLine, Orange);
        ly += LineStep;
        Text(x, ly, "MASS:", Orange);
        Text(valueX, ly, c.Mass, White);
        ly += LineStep;
        Text(x, ly, "RESISTANCE:", Orange);
        Text(valueX, ly, c.Resistance, White);
        ly += LineStep;
        Text(x, ly, "INSTABILITY:", Orange);
        Text(valueX, ly, c.Instability, White);
        ly += LineStep;
        if (c.BadgeFill is { } fill) Fill(x - 3, ly + 2, ruleWidth, 18, fill);
        if (c.BadgeText is { } badgeText) Text(x - 3 + (ruleWidth - TextWidth(badgeText)) / 2, ly + 4, badgeText, White);
        ly += 30;
        Text(x, ly, "COMPOSITION", Orange);
        var scu = c.Scu + " SCU";
        Text(x - 3 + ruleWidth - TextWidth(scu), ly, scu, White);
        ly += 4 * GlyphHeight;
        for (var i = 0; i < c.Rows.Count; i++)
        {
            var (pct, name, quality) = c.Rows[i];
            var after = Text(x, ly, pct, Orange, i == c.TouchRow ? c.TouchIndex : -1);
            Text(Math.Max(after + SpaceWidth, x + 90), ly, name, White);
            Text(x - 3 + ruleWidth - TextWidth(quality), ly, quality, Orange);
            ly += LineStep;
        }
    }
}

/// <summary>Synthetic panels at other HUD scales.</summary>
internal static class SyntheticScale
{
    /// <summary>
    /// The frame at <paramref name="scale"/>: enlarged <paramref name="up"/> times (each pixel a block), brightened
    /// over a square of <paramref name="radius"/> enlarged pixels (a per-channel maximum, so the 5x7 art's diagonal
    /// joints overlap instead of touching at a corner, which a resampled frame would break), then area-averaged down.
    /// Glyphs come out bolder and anti-aliased, a little like the game's own text.
    /// </summary>
    public static Frame Render(Frame f, double scale, int up = 2, int radius = 1)
    {
        int w = f.Width * up, h = f.Height * up;
        var big = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                Array.Copy(f.Bgra, ((y / up) * f.Width + x / up) * 4, big, (y * w + x) * 4, 4);
        var tmp = new byte[big.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                for (var c = 0; c < 4; c++)
                {
                    byte m = 0;
                    for (var d = -radius; d <= radius; d++)
                    {
                        var xx = Math.Clamp(x + d, 0, w - 1);
                        m = Math.Max(m, big[(y * w + xx) * 4 + c]);
                    }
                    tmp[(y * w + x) * 4 + c] = m;
                }
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                for (var c = 0; c < 4; c++)
                {
                    byte m = 0;
                    for (var d = -radius; d <= radius; d++)
                    {
                        var yy = Math.Clamp(y + d, 0, h - 1);
                        m = Math.Max(m, tmp[(yy * w + x) * 4 + c]);
                    }
                    big[(y * w + x) * 4 + c] = m;
                }
        return Mining.Reader.Frames.FrameNormalizer.Resize(new Frame(w, h, big), scale / up);
    }
}
