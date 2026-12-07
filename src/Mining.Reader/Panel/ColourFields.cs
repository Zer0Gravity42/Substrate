using Mining.Core.Pipeline;

namespace Mining.Reader.Panel;

/// <summary>
/// A panel line's fields by the colour of its ink, for the Gatac Hyun's panel: its labels and names are white, its
/// shares and qualities purple and a resistance in reach green. The glyph pieces cannot place the fields there: the
/// purple figures break into fragments under the locator's ink measure (false gaps inside "2.31%") and a green figure
/// is no piece at all. So the line's cap band is scanned across the whole panel with white, purple and green all taken
/// as ink, and a field ends where a gap wider than <see cref="SameColourGap"/> cap heights opens (letters stand under
/// 0.2 H apart, words about 0.33 H, fields 0.8 H or more).
/// </summary>
public static class ColourFields
{
    /// <summary>The widest gap, in cap heights, inside one field of one colour (a word space is about 0.33 H).</summary>
    public const double SameColourGap = 0.6;

    /// <summary>A run narrower than this many cap heights is glow or a speck, not a field.</summary>
    public const double MinRun = 0.25;

    /// <summary>Pieces this close (in cap heights) are letters of one word and never split by colour (letters stand under 0.2 H apart).</summary>
    public const double LetterGap = 0.25;

    /// <summary>The share of a piece's ink in purple (or green) that makes it a purple (green) piece.</summary>
    public const double ColouredShare = 0.25;

    internal enum InkColour { None, White, Purple, Green, Red }

    /// <summary>The colour of one pixel's ink; None for background, glow and anything else.</summary>
    internal static InkColour Classify(byte b, byte g, byte r)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        if (max < 150) return InkColour.None;
        if (g >= 170 && g - r >= 70 && g - b >= 70) return InkColour.Green;
        if (b >= 215 && b - g >= 50) return InkColour.Purple;
        // Red names: a hazardous ore (QUANTAINIUM, about 240,60,30; gatac-fov85-0102). Dark in green and blue, so none of the others.
        if (r >= 170 && r - g >= 90 && r - b >= 110) return InkColour.Red;
        if (min >= 150 && max - min <= 70) return InkColour.White;
        return InkColour.None;
    }

    /// <summary>The fields of <paramref name="line"/> between columns <paramref name="fromX"/> and <paramref name="toX"/>, left to right.</summary>
    public static List<(int X0, int X1)> Of(Frame f, PanelLine line, int fromX, int toX)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(line);
        var y0 = Math.Max(0, line.Top);
        var y1 = Math.Min(f.Height - 1, line.Bottom);
        var x0 = Math.Max(0, fromX);
        var x1 = Math.Min(f.Width - 1, toX);
        var h = Math.Max(1, line.Height);
        var maxGap = (int)Math.Round(SameColourGap * h);
        var minRun = Math.Max(2, (int)Math.Round(MinRun * h));

        // Pieces: runs of columns holding ink (white, purple, green or red), with the ink of each colour counted.
        var pieces = new List<(int X0, int X1, int[] Ink)>();
        var counts = new int[5];
        for (var x = x0; x <= x1; x++)
        {
            Array.Clear(counts);
            for (var y = y0; y <= y1; y++)
            {
                var i = (y * f.Width + x) * 4;
                counts[(int)Classify(f.Bgra[i], f.Bgra[i + 1], f.Bgra[i + 2])]++;
            }
            if (counts[1] + counts[2] + counts[3] + counts[4] == 0) continue;
            if (pieces.Count > 0 && pieces[^1].X1 == x - 1)
            {
                var ink = pieces[^1].Ink;
                for (var c = 1; c < 5; c++) ink[c] += counts[c];
                pieces[^1] = (pieces[^1].X0, x, ink);
            }
            else
                pieces.Add((x, x, (int[])counts.Clone()));
        }

        // A piece's colour: purple or green where at least ColouredShare of its ink is (over a lit rock a purple figure
        // is drawn with white cores and purple edges, gatac-fov85-0088), else white. A field is a run of pieces of one
        // colour with no gap wider than SameColourGap; a change of colour always starts a new field ("(R 572").
        static InkColour ColourOf(int[] ink)
        {
            var total = (double)(ink[1] + ink[2] + ink[3] + ink[4]);
            return ink[3] >= ColouredShare * total ? InkColour.Green : ink[2] >= ColouredShare * total ? InkColour.Purple
                : ink[4] >= ColouredShare * total ? InkColour.Red : InkColour.White;
        }
        // Letters of one word (gaps under LetterGap) stay together whatever their colour: a white letter's glow can make
        // one of its pieces look purple, and a split word reads as junk ("COMPOSI | TI | ION").
        var letterGap = (int)Math.Round(LetterGap * h);
        var words = new List<(int X0, int X1, int[] Ink)>();
        foreach (var (a, b, ink) in pieces)
        {
            if (words.Count > 0 && a - words[^1].X1 - 1 <= letterGap)
            {
                var sum = words[^1].Ink;
                for (var c = 1; c < 5; c++) sum[c] += ink[c];
                words[^1] = (words[^1].X0, b, sum);
            }
            else
                words.Add((a, b, ink));
        }
        var runs = new List<(int X0, int X1, InkColour Colour)>();
        foreach (var (a, b, ink) in words)
        {
            var colour = ColourOf(ink);
            if (runs.Count > 0 && runs[^1].Colour == colour && a - runs[^1].X1 - 1 <= maxGap)
                runs[^1] = (runs[^1].X0, b, colour);
            else
                runs.Add((a, b, colour));
        }
        return runs.Where(r => r.X1 - r.X0 + 1 >= minRun).Select(r => (r.X0, r.X1)).ToList();
    }
}
