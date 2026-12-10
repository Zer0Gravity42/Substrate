using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;

namespace Mining.Reader.Refinery;

/// <summary>
/// Re-reads the numbers of a PROCESSING or COMPLETED panel's table. The table's figures are small and bold, and Windows text
/// recognition read a whole panel badly: three-digit qualities lost their first digit (522 came out 22, 510 came out 21), a
/// slashed zero came out as "ø", and cells went missing, which shifted the yield into the quality's place (first real captures,
/// Levski 4K, 2026-12-07). Read one column at a time, in a strip with nothing beside it and enlarged beforehand to a few sizes,
/// each cell is right most of the time and the sizes mostly agree where it is.
/// <para>
/// So: each column of the table is read at several enlargements, a cell's value is the one two or more reads agree on, and the
/// panel's lines are rebuilt with those cells in their places. A cell with no agreed value is written "--" so it keeps its place
/// and the row is not misread by shifting. Pure parts (<see cref="Digits"/>, <see cref="Assemble"/>) are tested apart.
/// </para>
/// </summary>
internal static class RefineryTableReader
{
    // Where the columns stand, in panel widths from the bar's left edge. Measured on the first real captures.
    internal static readonly double[] ColumnCentre = [0.550, 0.681, 0.812]; // quality, yield, to do
    internal const double DoneCentre = 0.942, CellHalfWidth = 0.062;
    // The names stand left of the figures; their column number in a candidate.
    internal const double NamesLeft = 0.08, NamesRight = 0.45;
    internal const int NameColumn = -1;
    // A column is read in slices this tall (panel widths) so that the enlarged piece stays under the recogniser's size limit.
    internal const double SliceHeight = 0.47, SliceOverlap = 0.06;
    // How far a cell's middle may be from its row's (panel widths); the rows stand about 0.12 apart.
    internal const double RowTolerance = 0.03;
    // The recogniser enlarges 3 times itself while the piece stays under its size limit, so these give four different sizes (3, 6,
    // 8 and 5 times for a slice): 3 would come out the same 6 as 2 and count one misread twice.
    internal static readonly int[] Enlargements = [1, 2, 4, 5];
    // Columns read in strips: quality and yield, the two an order needs. To do comes from the whole panel's read.
    internal const int StripColumns = 2;
    // The game's qualities run 0 to 1000.
    internal const int MaxQuality = 1000;
    internal const int MinVotes = 2;

    /// <summary>One read of a cell: its column, the enlargement (0 for the whole panel's read), the value, its middle's height and its left edge in frame pixels.</summary>
    internal sealed record Candidate(int Column, int Scale, string Value, double CentreY, double Left = double.MaxValue);

    /// <summary>
    /// The panel's lines with the table's numbers re-read; the lines unchanged when the table's place cannot be made out
    /// (no header, or no total under it).
    /// </summary>
    internal static IReadOnlyList<OcrLine> Refine(ITextReader text, Frame frame, PixelRect bar, IReadOnlyList<OcrLine> lines)
    {
        if (Zone(bar, lines) is not var (top, bottom)) return lines;
        var candidates = new List<Candidate>();
        for (var c = 0; c < StripColumns; c++)
            candidates.AddRange(ReadStrip(text, frame, bar, ColumnCentre[c] - CellHalfWidth, ColumnCentre[c] + CellHalfWidth, top, bottom, c, s => Digits(s, allowSpaces: true), sides: true));
        candidates.AddRange(ReadStrip(text, frame, bar, NamesLeft, NamesRight, top, bottom, NameColumn, MaterialOf, sides: false));
        return Assemble(bar, lines, candidates, top, bottom);
    }

    /// <summary>The table's top and bottom: under the header line, over the "YIELD" total. Null when either is not found.</summary>
    internal static (int Top, int Bottom)? Zone(PixelRect bar, IReadOnlyList<OcrLine> lines)
    {
        var headers = lines.Where(l => TerminalText.Key(l.Text) is var k && (k.Contains("QUALITY") || k.Contains("MATERIALSYIELDED"))).ToList();
        if (headers.Count == 0) return null;
        var top = headers.Max(l => l.Bounds.Y + l.Bounds.Height);
        var total = lines.Where(l => l.Bounds.Y > top && l.Bounds.X < bar.X + 0.3 * bar.Width && TerminalText.Key(l.Text).StartsWith("YIELD"))
            .OrderBy(l => l.Bounds.Y).FirstOrDefault();
        return total is null ? null : (top, total.Bounds.Y);
    }

    /// <summary>A vertical strip of the table (from <paramref name="left"/> to <paramref name="right"/>, in panel widths) read in slices at every enlargement; what <paramref name="parse"/> makes of each line is a candidate for <paramref name="column"/>.</summary>
    internal static IEnumerable<Candidate> ReadStrip(ITextReader text, Frame frame, PixelRect bar, double left, double right, int top, int bottom, int column, Func<string, string?> parse, bool sides)
    {
        var width = bar.Width;
        var x0 = bar.X + (int)(left * width);
        var w = (int)((right - left) * width);
        var slice = Math.Max(1, (int)(SliceHeight * width));
        var step = Math.Max(1, slice - (int)(SliceOverlap * width));
        for (var y = top; y < bottom; y += step)
        {
            var h = Math.Min(slice, bottom - y);
            var first = y == top;
            var last = y + h >= bottom;
            var rect = new PixelRect(x0, y, w, h);
            foreach (var k in Enlargements)
            {
                var big = FrameScale.Enlarge(frame, rect, k);
                if (big is null) continue;
                foreach (var line in text.ReadLines(big, new PixelRect(0, 0, big.Width, big.Height), OcrPrep.Panel))
                {
                    var b = line.Bounds;
                    var cutTop = !first && b.Y <= 1;
                    var cutBottom = !last && b.Y + b.Height >= big.Height - 1;
                    if (cutTop || cutBottom) continue; // the neighbouring slice has it whole
                    // A figure stands clear of a number strip's sides; what touches them is a long name or a neighbour reaching in.
                    if (sides && (b.X <= 1 || b.X + b.Width >= big.Width - 1)) continue;
                    if (parse(line.Text) is { } value)
                        yield return new Candidate(column, k, value, y + (b.Y + b.Height / 2.0) / k, x0 + b.X / (double)k);
                }
            }
            if (last) yield break;
        }
    }

    /// <summary>
    /// The figure the text stands for, or null when it is not one. The look-alikes the recogniser gives for the game's numerals are
    /// put back (a slashed zero reads "ø", an 8 reads "B", a 1 reads "l"). Spaces inside are dropped only when asked (a strip holds
    /// one number, so "51 ø" is 510 there; on a whole panel's line it could be two).
    /// </summary>
    internal static string? Digits(string? text, bool allowSpaces)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        if (!allowSpaces && s.Contains(' ')) return null;
        var o = new System.Text.StringBuilder();
        foreach (var ch in s)
        {
            if (ch == ' ') continue;
            var d = ch switch
            {
                >= '0' and <= '9' => ch,
                'ø' or 'Ø' or 'O' or 'o' => '0',
                'l' or 'I' or '|' or 'i' => '1',
                'S' or 's' => '5',
                'B' => '8',
                'g' => '9',
                _ => '\0',
            };
            if (d == '\0') return null;
            o.Append(d);
        }
        return o.Length is >= 1 and <= 5 ? o.ToString() : null;
    }

    /// <summary>
    /// The panel's lines rebuilt: those outside the table as they were, the table's names as read (with any figures read onto the
    /// end of them dropped), the Done column as read, and for each row a quality, yield and to-do cell from <paramref name="cells"/>
    /// (and from the lines' own figures as one more read), "--" where fewer than <see cref="MinVotes"/> reads agree.
    /// </summary>
    internal static IReadOnlyList<OcrLine> Assemble(PixelRect bar, IReadOnlyList<OcrLine> lines, IReadOnlyList<Candidate> cells, int top, int bottom)
    {
        var width = bar.Width;
        double CentreX(OcrLine l) => l.Bounds.X + l.Bounds.Width / 2.0;
        double CentreY(OcrLine l) => l.Bounds.Y + l.Bounds.Height / 2.0;
        var kept = new List<OcrLine>();
        var names = new List<OcrLine>();
        var own = new List<Candidate>(cells);
        foreach (var l in lines)
        {
            var y = CentreY(l);
            if (y <= top || y >= bottom)
            {
                kept.Add(l);
                continue;
            }
            if (CentreX(l) > bar.X + (DoneCentre - CellHalfWidth) * width)
            {
                kept.Add(l); // the Done column is read as it was
                continue;
            }
            if (Digits(l.Text, allowSpaces: false) is { } value)
            {
                // a bare figure: one more read of the nearest column
                var column = NearestColumn((CentreX(l) - bar.X) / width);
                if (column >= 0) own.Add(new Candidate(column, 0, value, y, l.Bounds.X));
                continue;
            }
            var trimmed = TrimFigures(l.Text);
            if (trimmed.Count(char.IsLetter) < 3) continue;
            // Figures dropped off the end take their share of the width with them, so the name ends where its letters do.
            var share = (double)trimmed.Length / Math.Max(1, l.Text.Trim().Length);
            names.Add(new OcrLine(trimmed, l.Bounds with { Width = (int)Math.Ceiling(l.Bounds.Width * share) }));
        }

        var tolerance = RowTolerance * width;
        var rows = new List<(double Centre, OcrLine Name)>();
        // The names the whole panel's read gave, the pieces of one row put together; a row it garbled past recognition is left to
        // the name strip's reads.
        var pieces = new List<List<OcrLine>>();
        foreach (var n in names.OrderBy(CentreY))
        {
            var row = pieces.LastOrDefault();
            if (row is not null && Math.Abs(CentreY(n) - CentreY(row[0])) <= tolerance) row.Add(n);
            else pieces.Add([n]);
        }
        foreach (var piece in pieces)
        {
            var ordered = piece.OrderBy(l => l.Bounds.X).ToList();
            var joined = string.Join(' ', ordered.Select(l => l.Text));
            if (MaterialOf(joined) is null) continue;
            var left = ordered.Min(l => l.Bounds.X);
            var right = ordered.Max(l => l.Bounds.X + l.Bounds.Width);
            var y0 = ordered.Min(l => l.Bounds.Y);
            var y1 = ordered.Max(l => l.Bounds.Y + l.Bounds.Height);
            rows.Add(((y0 + y1) / 2.0, new OcrLine(joined, new PixelRect(left, y0, right - left, y1 - y0))));
        }
        // The name strip's reads: a material two enlargements agree on, for each row the whole read has no name for.
        var strip = cells.Where(k => k.Column == NameColumn).OrderBy(k => k.CentreY).ToList();
        var groups = new List<List<Candidate>>();
        foreach (var k in strip)
        {
            var g = groups.LastOrDefault();
            if (g is not null && Math.Abs(k.CentreY - g.Average(x => x.CentreY)) <= tolerance) g.Add(k);
            else groups.Add([k]);
        }
        foreach (var g in groups)
        {
            var centre = g.Average(x => x.CentreY);
            if (rows.Any(r => Math.Abs(r.Centre - centre) <= tolerance)) continue;
            var material = g.GroupBy(x => x.Value).Select(v => (Name: v.Key, Votes: v.Select(x => x.Scale).Distinct().Count()))
                .OrderByDescending(v => v.Votes).ToList() is var named && (named.Count == 1 || (named.Count > 1 && named[0].Votes >= MinVotes && named[0].Votes > named[1].Votes))
                ? named[0].Name : null; // one name read alone, or one most sizes agree on
            if (material is null) continue;
            var h = Math.Max(8, (int)(0.035 * width));
            rows.Add((centre, new OcrLine(material, new PixelRect(bar.X + (int)(NamesLeft * width), (int)centre - h / 2, (int)(0.3 * width), h))));
        }

        var height = Math.Max(8, (int)(0.02 * width));
        foreach (var (centre, name) in rows.OrderBy(r => r.Centre))
        {
            kept.Add(name);
            var inert = MaterialOf(name.Text) is "Construction Materials" or "Recycled Material Composite";
            for (var c = 0; c < ColumnCentre.Length; c++)
            {
                // A long name runs into the strips beside it (CONSTRUCTION MATERIALS reaches the yield's): a read that starts on its
                // lettering takes a letter for a digit (160 read as 3160), so it is not counted.
                var nameRight = name.Bounds.X + name.Bounds.Width;
                var value = Agreed(own.Where(k => k.Column == c && Math.Abs(k.CentreY - centre) <= tolerance && k.Left >= nameRight), quality: c == 0, anyLone: c >= StripColumns);
                if (value is null && c == 0 && inert) value = "0"; // drawn as a 0 under the name's lettering, which hides it from the reader
                var cx = bar.X + (int)(ColumnCentre[c] * width);
                kept.Add(new OcrLine(value ?? "--", new PixelRect(cx - height, (int)centre - height / 2, 2 * height, height)));
            }
        }
        return kept;
    }

    /// <summary>The material a read of a name stands for, or null.</summary>
    internal static string? MaterialOf(string text) => TerminalText.SnapMaterial(text, out _) is { Length: > 0 } m ? m : null;

    /// <summary>
    /// The value two or more of the reads (counted once per enlargement) agree on; of several such, the one with more votes, and
    /// the whole figure over one that is only its tail (a lost first digit reads 522 as 22). With no two agreeing, a lone read
    /// stands only when nothing else was read there and it is a whole quality (three digits or more: a lost first digit leaves
    /// two), a single-digit figure (the small ones the recogniser misses at most sizes), or in a column read only once (<paramref name="anyLone"/>). Qualities over the game's 1000 are misreads. Null for none.
    /// </summary>
    internal static string? Agreed(IEnumerable<Candidate> reads, bool quality = false, bool anyLone = false)
    {
        // The whole panel's read (scale 0) is the one that drops a quality's first digit: it does not vote on qualities.
        var tally = reads.Where(r => !quality || r.Scale != 0).Where(r => !quality || int.Parse(r.Value, System.Globalization.CultureInfo.InvariantCulture) <= MaxQuality).GroupBy(r => r.Value).Select(g => (Value: g.Key, Count: g.Select(r => r.Scale).Distinct().Count())).ToList();
        var sure = tally.Where(t => t.Count >= MinVotes).OrderByDescending(t => t.Count).ThenByDescending(t => t.Value.Length).ToList();
        if (sure.Count > 0)
        {
            var best = sure[0].Value;
            return sure.Where(t => t.Value.Length > best.Length && t.Value.EndsWith(best, StringComparison.Ordinal))
                .OrderByDescending(t => t.Value.Length).Select(t => t.Value).FirstOrDefault() ?? best;
        }
        return tally.Count == 1 && (anyLone || (quality ? tally[0].Value.Length >= 3 : tally[0].Value.Length == 1)) ? tally[0].Value : null;
    }

    private static int NearestColumn(double fraction)
    {
        var best = -1;
        var bestDistance = CellHalfWidth * 1.5;
        for (var c = 0; c < ColumnCentre.Length; c++)
        {
            var d = Math.Abs(fraction - ColumnCentre[c]);
            if (d < bestDistance)
            {
                best = c;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>The text without figures read onto its end ("MAT EFuAl-S 16ø" → "MAT EFuAl-S").</summary>
    internal static string TrimFigures(string text)
    {
        var tokens = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (tokens.Count > 1 && (Digits(tokens[^1], allowSpaces: false) is not null || tokens[^1].Trim('-').Length == 0)) tokens.RemoveAt(tokens.Count - 1);
        return string.Join(' ', tokens);
    }

    /// <summary>
    /// The time remaining, read again on its own when the whole panel's read did not give one: the value beside the
    /// "TIME REMAINING" label, at several enlargements, the figure most of them agree on. -1 for none.
    /// </summary>
    internal static int ReadTime(ITextReader text, Frame frame, PixelRect bar, IReadOnlyList<OcrLine> lines)
    {
        var label = lines.FirstOrDefault(l => TerminalText.Key(l.Text).Contains("REMAINING"));
        if (label is null) return -1;
        var width = bar.Width;
        var x0 = bar.X + (int)(0.55 * width);
        var rect = new PixelRect(x0, label.Bounds.Y - (int)(0.012 * width), bar.X + width - x0, (int)(0.12 * width));
        var seen = new List<int>();
        foreach (var k in Enlargements)
        {
            var big = FrameScale.Enlarge(frame, rect, k);
            if (big is null) continue;
            var read = string.Join(' ', text.ReadLines(big, new PixelRect(0, 0, big.Width, big.Height), OcrPrep.Panel)
                .OrderBy(l => l.Bounds.X).Select(l => l.Text.Trim()));
            if (TerminalText.ParseTime(read) is > 0 and var s) seen.Add(s);
        }
        // One time read alone, or the one most sizes agree on; two different ones with nothing between them say nothing.
        var times = seen.GroupBy(s => s).OrderByDescending(g => g.Count()).ToList();
        return times.Count == 1 || (times.Count > 1 && times[0].Count() > times[1].Count()) ? times[0].Key : -1;
    }
}

/// <summary>Enlarges a piece of a frame (bilinear) before text recognition, for pieces too small for it to read well.</summary>
internal static class FrameScale
{
    /// <summary>The part of <paramref name="f"/> in <paramref name="r"/> (clipped), <paramref name="k"/> times as large; null when nothing is left.</summary>
    internal static Frame? Enlarge(Frame f, PixelRect r, int k)
    {
        var x0 = Math.Clamp(r.X, 0, f.Width);
        var y0 = Math.Clamp(r.Y, 0, f.Height);
        var x1 = Math.Clamp(r.X + r.Width, 0, f.Width);
        var y1 = Math.Clamp(r.Y + r.Height, 0, f.Height);
        var w = x1 - x0;
        var h = y1 - y0;
        if (w <= 0 || h <= 0 || k < 1) return null;
        if (k == 1)
        {
            var same = new byte[w * h * 4];
            for (var y = 0; y < h; y++) Buffer.BlockCopy(f.Bgra, ((y0 + y) * f.Width + x0) * 4, same, y * w * 4, w * 4);
            return new Frame(w, h, same);
        }
        var bw = w * k;
        var bh = h * k;
        var o = new byte[bw * bh * 4];
        for (var y = 0; y < bh; y++)
        {
            var sy = (y + 0.5) / k - 0.5;
            var ya = (int)Math.Floor(sy);
            var fy = sy - ya;
            var yb = Math.Clamp(ya + 1, 0, h - 1);
            ya = Math.Clamp(ya, 0, h - 1);
            for (var x = 0; x < bw; x++)
            {
                var sx = (x + 0.5) / k - 0.5;
                var xa = (int)Math.Floor(sx);
                var fx = sx - xa;
                var xb = Math.Clamp(xa + 1, 0, w - 1);
                xa = Math.Clamp(xa, 0, w - 1);
                for (var c = 0; c < 4; c++)
                {
                    double P(int xx, int yy) => f.Bgra[((y0 + yy) * f.Width + x0 + xx) * 4 + c];
                    var v = P(xa, ya) * (1 - fx) * (1 - fy) + P(xb, ya) * fx * (1 - fy) + P(xa, yb) * (1 - fx) * fy + P(xb, yb) * fx * fy;
                    o[(y * bw + x) * 4 + c] = (byte)Math.Round(v);
                }
            }
        }
        return new Frame(bw, bh, o);
    }
}
