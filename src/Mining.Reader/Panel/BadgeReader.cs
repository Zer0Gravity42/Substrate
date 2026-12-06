using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel;

/// <summary>
/// Reads the difficulty badge by the fill colour of its box. The box is translucent, so its colour is
/// judged as a tint: each pixel less the median colour of its column over the search band (the
/// background, since the box covers a small share of the band). A box is a band at least
/// <see cref="MinBoxHeight"/> cap heights tall in which at least <see cref="MinRowCover"/> of each row
/// across the rule's width carries one saturated tint. Green is <see cref="Badge.Easy"/>, red
/// <see cref="Badge.Impossible"/>, any other tint <see cref="Badge.Other"/>; no box is
/// <see cref="Badge.Unknown"/>. Thin HUD rules (1-2 px) are never a box; text rows cover too little.
/// Measured: Argo red c7 1b 14 over dark space (tint +b3 +0b -06), ca 75 92 over bright sky (tint about
/// +a0 -0c -0f); Hyun red 68 2b 2e over dark (+61 +0b -06), 69 5a 7c over bright blue (+65 +0c -04),
/// green over dark (+09 +58 -14).
/// </summary>
public static class BadgeReader
{
    /// <summary>A box is at least this many cap heights tall (measured 1.2-1.5).</summary>
    public const double MinBoxHeight = 0.6;

    /// <summary>A box row has a tint across at least this share of the rule's width (the box ends are rounded).</summary>
    public const double MinRowCover = 0.5;

    private const int MinTint = 0x30;   // the strongest channel of a tint rises at least this much, and its channels spread this much

    public enum Fill { None, Red, Green, Other }

    /// <summary>The badge text that makes <see cref="Badge.Medium"/>.</summary>
    public const string MediumText = "MEDIUM";

    /// <summary>
    /// The badge with its OCR text taken into account: text within one edit of "MEDIUM" (spaces and case ignored) makes
    /// <see cref="Badge.Medium"/>, unless the colour already read Easy or Impossible (colour wins: text never drops or
    /// adds a cannot-mine alert). Any other text, or none, leaves the colour's badge, so an unread badge stays Unknown.
    /// </summary>
    public static Badge WithText(Badge colour, string? text)
    {
        if (colour is Badge.Easy or Badge.Impossible || string.IsNullOrWhiteSpace(text)) return colour;
        return PanelNames.Distance(PanelNames.Compact(text), MediumText) <= 1 ? Badge.Medium : colour;
    }

    /// <summary>
    /// The class of one tint (a pixel less its background, per channel): saturated and not towards blue,
    /// then by hue: red from -35 to 12 degrees, green from 75 to 165 degrees, anything else (orange,
    /// yellow) other.
    /// </summary>
    public static Fill Classify(int dr, int dg, int db)
    {
        var max = Math.Max(dr, Math.Max(dg, db));
        var min = Math.Min(dr, Math.Min(dg, db));
        if (max < MinTint || max - min < MinTint || db >= Math.Max(dr, dg)) return Fill.None;
        double d = max - min;
        var hue = max == dr ? 60 * ((dg - db) / d) : 60 * ((db - dr) / d + 2);
        if (hue < 0) hue += 360;
        if (hue >= 325 || hue <= 12) return Fill.Red;
        if (hue is >= 75 and <= 165) return Fill.Green;
        return Fill.Other;
    }

    /// <summary>The badge in rows [<paramref name="yFrom"/>, <paramref name="yTo"/>) across columns [<paramref name="xFrom"/>, <paramref name="xTo"/>).</summary>
    public static (Badge Badge, PixelRect Bounds) Read(Frame f, int xFrom, int xTo, int yFrom, int yTo, int capHeight)
    {
        ArgumentNullException.ThrowIfNull(f);
        xFrom = Math.Max(0, xFrom);
        xTo = Math.Min(f.Width, xTo);
        yFrom = Math.Max(0, yFrom);
        yTo = Math.Min(f.Height, yTo);
        var width = xTo - xFrom;
        if (width <= 0 || yTo <= yFrom) return (Badge.Unknown, default);

        // Background per column: the median of each channel over the band.
        var background = new int[width, 3];
        var values = new List<byte>(yTo - yFrom);
        for (var x = xFrom; x < xTo; x++)
            for (var ch = 0; ch < 3; ch++)
            {
                values.Clear();
                for (var y = yFrom; y < yTo; y++) values.Add(f.Bgra[(y * f.Width + x) * 4 + ch]);
                values.Sort();
                background[x - xFrom, ch] = values[values.Count / 2];
            }

        Fill Tint(int x, int y)
        {
            var o = (y * f.Width + x) * 4;
            var bg = x - xFrom;
            return Classify(f.Bgra[o + 2] - background[bg, 2], f.Bgra[o + 1] - background[bg, 1], f.Bgra[o] - background[bg, 0]);
        }

        // Per row: the dominant tint, when tints cover enough of the row.
        var rowFill = new Fill[yTo - yFrom];
        var counts = new int[4];
        for (var y = yFrom; y < yTo; y++)
        {
            Array.Clear(counts);
            for (var x = xFrom; x < xTo; x++) counts[(int)Tint(x, y)]++;
            var best = Fill.None;
            for (var k = 1; k < 4; k++)
                if (counts[k] > (best == Fill.None ? 0 : counts[(int)best])) best = (Fill)k;
            var any = counts[1] + counts[2] + counts[3];
            rowFill[y - yFrom] = any >= MinRowCover * width ? best : Fill.None;
        }

        // The tallest run of covered rows of one fill.
        int runStart = -1, bestStart = -1, bestLen = 0;
        for (var i = 0; i <= rowFill.Length; i++)
        {
            var on = i < rowFill.Length && rowFill[i] != Fill.None && (runStart < 0 || rowFill[i] == rowFill[runStart]);
            if (on)
            {
                if (runStart < 0) runStart = i;
                continue;
            }
            if (runStart >= 0 && i - runStart > bestLen)
            {
                bestLen = i - runStart;
                bestStart = runStart;
            }
            runStart = i < rowFill.Length && rowFill[i] != Fill.None ? i : -1;
        }
        if (bestLen < MinBoxHeight * capHeight) return (Badge.Unknown, default);

        var fill = rowFill[bestStart];
        int left = int.MaxValue, right = -1;
        for (var y = yFrom + bestStart; y < yFrom + bestStart + bestLen; y++)
            for (var x = xFrom; x < xTo; x++)
            {
                if (Tint(x, y) != fill) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
        var bounds = new PixelRect(left, yFrom + bestStart, right - left + 1, bestLen);
        var badge = fill switch
        {
            Fill.Green => Badge.Easy,
            Fill.Red => Badge.Impossible,
            _ => Badge.Other,
        };
        return (badge, bounds);
    }
}
