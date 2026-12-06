using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel;

/// <summary>
/// One region of a panel for the second reader. <see cref="Region"/> is in the read frame's pixels; nothing outside it
/// reaches OCR. <see cref="KeepColour"/> keeps the crop's colours (the badge, whose text sits on a coloured fill);
/// otherwise the crop is turned into its panel ink (see <see cref="PanelLocator.Ink"/>), stretched to white on black.
/// </summary>
public sealed record PanelOcrItem(PixelRect Region, bool KeepColour = false);

/// <summary>The panel's second reader: the text of each item, in order ("" for nothing read). Never throws.</summary>
public interface IPanelTextSource
{
    /// <summary>False when the recogniser could not be created.</summary>
    bool Available { get; }

    /// <summary>Why it is unavailable or failing; null when all is well.</summary>
    string? Warning { get; }

    /// <summary>The text read in each item's region, one entry per item.</summary>
    IReadOnlyList<string> Read(Frame f, IReadOnlyList<PanelOcrItem> items);
}

/// <summary>
/// <see cref="IPanelTextSource"/> over an <see cref="ITextReader"/> in one recognition call per panel: every item's crop
/// (its region only, the margin painted with the region's own background) is stacked in one image, a cap height apart,
/// and each recognised line is given to the item it lies on. Measured on the 8 labelled panels: one call of 13-60 ms
/// against 2-7 ms per crop for 20-30 separate crops; ink crops read names better than the colour crops (BORASE,
/// INERT MATERIALS, BEXALITE (RAW) on the Hyun).
/// <para>
/// Short crops are drawn <see cref="Repeat"/> times side by side and count only when a recognised line lies over every
/// copy (<see cref="EveryCopyRead"/>) and the words read split into that many identical runs (<see cref="Consistent"/>). Measured (Task 5b, ReaderEval panel-fields, 107 labelled values on the 8 panels): the
/// recogniser drops most lines that hold only a short number (quality 597, 302, 0; mass 22788): with one copy OCR read
/// nothing for 21 of 29 qualities, with two copies of crops under 6 cap heights for 5. Inverting, enlarging, a wider gap,
/// separate calls, the tag preset, widening or thickening the glyphs did not do as well (see the Task 5b report).
/// </para>
/// </summary>
public sealed class OcrPanelText(ITextReader ocr) : IPanelTextSource
{
    /// <summary>Horizontal margin of each crop, in cap heights (less than the 0.8 H field gap).</summary>
    public const double Margin = 0.6;

    private readonly ITextReader _ocr = ocr ?? throw new ArgumentNullException(nameof(ocr));

    /// <summary>The recogniser preset for the stacked image.</summary>
    public OcrPrep Prep { get; init; } = OcrPrep.Panel;

    /// <summary>Each crop is enlarged this many times (bilinear) before stacking, on top of the recogniser preset.</summary>
    public double Enlarge { get; init; } = 1.0;

    /// <summary>Diagnostics (measured no better): ink crops drawn as dark text on white instead of white on black.</summary>
    public bool Invert { get; init; }

    /// <summary>Stretched ink below this (0-255) is drawn black: faint HUD art and glow beside the text dropped.</summary>
    public int InkFloor { get; init; } = 128;

    /// <summary>Vertical gap between stacked crops, in (estimated) cap heights.</summary>
    public double Gap { get; init; } = 1.0;

    /// <summary>Diagnostics (measured no better, and slower): one recognition call per crop instead of one stacked call.</summary>
    public bool Separate { get; init; }

    public bool Available => _ocr.Available;

    public string? Warning => _ocr.Warning;

    public IReadOnlyList<string> Read(Frame f, IReadOnlyList<PanelOcrItem> items)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(items);
        var texts = new string[items.Count];
        Array.Fill(texts, "");
        var crops = items.Select(i => Crop(f, i, Invert, InkFloor)).Select(c => c is not null && Enlarge != 1.0 ? Frames.FrameNormalizer.Resize(c, Enlarge) : c).ToList();
        var present = crops.Where(c => c is not null).Select(c => c!).ToList();
        if (present.Count == 0) return texts;
        if (Separate)
        {
            for (var k = 0; k < crops.Count; k++)
                if (crops[k] is { } c)
                    texts[k] = string.Join(" ", _ocr.ReadLines(c, new PixelRect(0, 0, c.Width, c.Height), Prep).OrderBy(l => l.Bounds.X).Select(l => l.Text));
            return texts;
        }

        var h = Math.Max(4, (int)Math.Round(present.Select(c => c.Height).Order().ElementAt(present.Count / 2) / 1.6));
        var gap = Math.Max(1, (int)Math.Round(Gap * h));
        var left = 2 * h;
        var repeated = crops.Select(c => Repeat > 1 && c is not null && c.Width < RepeatBelow * h).ToArray();
        var copyWidths = crops.Select(c => c?.Width ?? 0).ToArray();
        var tileGap = (int)Math.Round(RepeatGap * h);
        crops = crops.Select((c, k) => repeated[k] ? Tile(c!, Repeat, tileGap) : c).ToList();
        present = crops.Where(c => c is not null).Select(c => c!).ToList();
        var width = present.Max(c => c.Width) + 2 * left;
        var height = crops.Sum(c => c is null ? 0 : c.Height + gap) + gap;
        var bgra = new byte[width * height * 4];
        if (Invert) Array.Fill(bgra, (byte)255);
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        var tops = new int[crops.Count];
        var y = gap;
        for (var k = 0; k < crops.Count; k++)
        {
            tops[k] = -1;
            if (crops[k] is not { } c) continue;
            tops[k] = y;
            for (var r = 0; r < c.Height; r++)
                Array.Copy(c.Bgra, r * c.Width * 4, bgra, ((y + r) * width + left) * 4, c.Width * 4);
            y += c.Height + gap;
        }

        var lines = _ocr.ReadLines(new Frame(width, height, bgra), new PixelRect(0, 0, width, height), Prep);
        var found = crops.Select(_ => new List<OcrLine>()).ToList();
        foreach (var line in lines)
        {
            var centre = line.Bounds.Y + line.Bounds.Height / 2.0;
            for (var k = 0; k < crops.Count; k++)
            {
                if (tops[k] < 0) continue;
                if (centre >= tops[k] - gap / 2.0 && centre < tops[k] + crops[k]!.Height + gap / 2.0)
                {
                    found[k].Add(line);
                    break;
                }
            }
        }
        for (var k = 0; k < crops.Count; k++)
        {
            texts[k] = string.Join(" ", found[k].OrderBy(l => l.Bounds.X).Select(l => l.Text));
            if (repeated[k])
                texts[k] = EveryCopyRead(found[k], left, copyWidths[k], tileGap, Repeat) ? Consistent(texts[k], Repeat) : "";
        }
        return texts;
    }

    /// <summary>
    /// Whether every copy of a repeated crop lies under a recognised line: copy i spans
    /// <paramref name="left"/> + i (<paramref name="width"/> + <paramref name="gap"/>) for <paramref name="width"/> pixels,
    /// and some line's bounds must overlap its middle third (where its text is; the rest is margin).
    /// </summary>
    internal static bool EveryCopyRead(IReadOnlyList<OcrLine> lines, int left, int width, int gap, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var from = left + i * (width + gap) + width / 3;
            var to = left + i * (width + gap) + width - width / 3;
            if (!lines.Any(l => l.Bounds.X < to && l.Bounds.X + l.Bounds.Width > from)) return false;
        }
        return true;
    }

    /// <summary>Each crop drawn this many times side by side (a longer line for the recogniser); the copies must read alike.</summary>
    public int Repeat { get; init; } = 2;

    /// <summary>Only crops narrower than this many cap heights (margins included) are repeated.</summary>
    public double RepeatBelow { get; init; } = 6;

    /// <summary>Gap between the copies of a repeated crop, in cap heights.</summary>
    public double RepeatGap { get; init; } = 1.5;

    /// <summary>
    /// The first of <paramref name="n"/> equal runs of the words read when every run is the same, else "". This is a
    /// check on the words alone: "53 53" gives "53" whether it came from two copies of 53 or from one copy of 5353 read
    /// as two words with the other copy dropped. <see cref="Read"/> rules the second case out by position: it counts the
    /// text only when every copy lies under a recognised line (<see cref="EveryCopyRead"/>). Words run together
    /// ("597597") are never split.
    /// </summary>
    internal static string Consistent(string text, int n)
    {
        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length % n != 0) return "";
        var per = tokens.Length / n;
        var first = string.Join(" ", tokens.Take(per));
        for (var i = 1; i < n; i++)
            if (string.Join(" ", tokens.Skip(i * per).Take(per)) != first) return "";
        return first;
    }

    private static Frame Tile(Frame c, int n, int gap)
    {
        var w = c.Width * n + gap * (n - 1);
        var bgra = new byte[w * c.Height * 4];
        // The gap takes the crop's own left column colour (its painted margin: the region's border median or its ink).
        for (var r = 0; r < c.Height; r++)
        {
            for (var x = 0; x < w; x++)
                Array.Copy(c.Bgra, r * c.Width * 4, bgra, (r * w + x) * 4, 4);
            for (var i = 0; i < n; i++)
                Array.Copy(c.Bgra, r * c.Width * 4, bgra, (r * w + i * (c.Width + gap)) * 4, c.Width * 4);
        }
        return new Frame(w, c.Height, bgra);
    }

    /// <summary>
    /// The item's region with <see cref="Margin"/> cap heights either side, every pixel outside the region painted with
    /// the per-channel median of the region's border; ink crops stretched from the median ink (background) to the 98th
    /// percentile (text) as white on black. Null when the region misses the frame.
    /// </summary>
    internal static Frame? Crop(Frame f, PanelOcrItem item, bool invert = false, int inkFloor = 0)
    {
        var r = item.Region;
        var x0 = Math.Max(0, r.X);
        var y0 = Math.Max(0, r.Y);
        var x1 = Math.Min(f.Width, r.X + r.Width);
        var y1 = Math.Min(f.Height, r.Y + r.Height);
        if (x1 <= x0 || y1 <= y0) return null;
        var m = (int)Math.Round(Margin * (y1 - y0) / 1.6);
        int w = x1 - x0 + 2 * m, h = y1 - y0;

        var border = new List<int>();
        for (var x = x0; x < x1; x++) { border.Add(y0 * f.Width + x); border.Add((y1 - 1) * f.Width + x); }
        for (var yy = y0; yy < y1; yy++) { border.Add(yy * f.Width + x0); border.Add(yy * f.Width + x1 - 1); }
        var fill = new byte[3];
        var channel = new byte[border.Count];
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < border.Count; i++) channel[i] = f.Bgra[border[i] * 4 + c];
            Array.Sort(channel);
            fill[c] = channel[channel.Length / 2];
        }

        var bgra = new byte[w * h * 4];
        for (var yy = 0; yy < h; yy++)
            for (var xx = 0; xx < w; xx++)
            {
                var o = (yy * w + xx) * 4;
                var fx = x0 - m + xx;
                if (fx >= x0 && fx < x1) Array.Copy(f.Bgra, ((y0 + yy) * f.Width + fx) * 4, bgra, o, 4);
                else (bgra[o], bgra[o + 1], bgra[o + 2]) = (fill[0], fill[1], fill[2]);
                bgra[o + 3] = 255;
            }
        if (item.KeepColour) return new Frame(w, h, bgra);

        var ink = new int[w * h];
        for (var i = 0; i < ink.Length; i++) ink[i] = PanelLocator.Ink(bgra[i * 4 + 2], bgra[i * 4 + 1], bgra[i * 4]);
        var sorted = (int[])ink.Clone();
        Array.Sort(sorted);
        int lo = sorted[sorted.Length / 2], hi = sorted[sorted.Length - 1 - sorted.Length / 50];
        for (var i = 0; i < ink.Length; i++)
        {
            var v = hi <= lo ? 0 : Math.Clamp((ink[i] - lo) * 255 / (hi - lo), 0, 255);
            if (v < inkFloor) v = 0;
            if (invert) v = 255 - v;
            bgra[i * 4] = bgra[i * 4 + 1] = bgra[i * 4 + 2] = (byte)v;
        }
        return new Frame(w, h, bgra);
    }
}
