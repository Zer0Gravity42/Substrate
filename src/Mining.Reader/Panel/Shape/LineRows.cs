using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel.Shape;

/// <summary>What the line model read off a panel whose label column was found.</summary>
public sealed record LineRowsResult(double? Mass, double? Resistance, double? Instability, double? Scu, IReadOnlyList<CompositionRow> Rows,
    int FiguresRead, Badge Badge, PixelRect BadgeBounds, PixelRect Bounds, IReadOnlyList<PanelFieldTrace> Lines);

/// <summary>
/// A panel read by the line model at the places its label column gives (the reference method for the Gatac Hyun: the
/// column finds the panel, the line reader reads each line). The panel's area is cut from the column's anchor, its text
/// lines found in it, each line cut into fields by ink colour (<see cref="ColourFields"/>) and every field read whole.
/// A figure counts only behind its own label (<see cref="LabelledFigure"/>) and in its range; a line that touches the
/// frame's edge is not read; a rock row needs a share of one to three digits and two places and a quality of at least
/// 100 (else it is inert matter), and the list ends when the shares make a hundred.
/// </summary>
public static class LineRows
{
    /// <summary>The panel's area from the labels' anchor, in size-1 units.</summary>
    public const double Left = 20, Above = 10, Right = 260, Below = 330;

    /// <summary>The text after a label's colon, when the line starts with the label and the colon is at most 14 characters in.</summary>
    public static string? LabelledFigure(string line, string prefix)
    {
        ArgumentNullException.ThrowIfNull(line);
        var t = line.Trim().ToUpperInvariant();
        if (!t.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var colon = t.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 || colon > 14 ? null : t[(colon + 1)..].Trim();
    }

    /// <summary>A rock row's quality is 100 or more; less only on inert matter.</summary>
    public static bool RowAccepted(string name, int quality) =>
        quality >= 100 || PanelNames.Compact(name).Contains("INERT", StringComparison.Ordinal);

    /// <summary>The list is whole when its shares make a hundred, allowing a hundredth of rounding per row.</summary>
    public static bool ListComplete(IReadOnlyList<double> shares)
    {
        var sum = shares.Sum();
        return sum > 100 - 0.01 * shares.Count - 0.006 && sum < 100.006;
    }

    public static LineRowsResult? Read(Frame f, LabelColumn column, PanelShapeLayout layout, LineModelPanelText text,
        IReadOnlyDictionary<string, string> vocabulary)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(text);
        var s = column.Scale;
        var cx = Math.Max(0, (int)Math.Round(column.X - Left * s));
        var cy = Math.Max(0, (int)Math.Round(column.Y - Above * s));
        var cw = Math.Min(f.Width, (int)Math.Round(column.X + Right * s)) - cx;
        var ch = Math.Min(f.Height, (int)Math.Round(column.Y + Below * s)) - cy;
        if (cw < 8 || ch < 8) return null;
        var sub = Crop(f, cx, cy, cw, ch);
        var capHeight = Math.Max(4, (int)Math.Round(layout.Font.DigitH * s));
        var lines = PanelLocator.LinesIn(PanelLocator.Analyse(sub), new PixelRect(0, 0, cw, ch), capHeight)
            .Where(l => l.Bottom >= (int)Math.Round(Above * s) - capHeight).ToList();
        if (lines.Count == 0) return null;

        // A line touches the frame's edge when its ink reaches a side of the area that is the frame's own side.
        bool AtEdge(PanelLine l, IReadOnlyList<(int X0, int X1)> fs) =>
            (cx + cw == f.Width && fs.Count > 0 && fs[^1].X1 >= cw - 2) || (cx == 0 && fs.Count > 0 && fs[0].X0 <= 1)
            || (cy + ch == f.Height && l.Bottom >= ch - 2);

        var fields = lines.Select(l => ColourFields.Of(sub, l, 0, cw - 1)).ToList();
        var items = new List<PanelOcrItem>();
        for (var i = 0; i < lines.Count; i++)
            foreach (var (a, b) in fields[i])
                items.Add(new PanelOcrItem(new PixelRect(a, lines[i].Top, b - a + 1, lines[i].Height)));
        var flat = text.Read(sub, items);
        var texts = new List<IReadOnlyList<string>>();
        var k = 0;
        foreach (var lineFields in fields)
        {
            texts.Add(flat.Skip(k).Take(lineFields.Count).ToList());
            k += lineFields.Count;
        }
        string Joined(int i) => string.Join(" ", texts[i].Where(t => t.Length > 0));
        string Again(int line, int field) => text.ReadStretched(sub,
            new PixelRect(fields[line][field].X0, lines[line].Top, fields[line][field].X1 - fields[line][field].X0 + 1, lines[line].Height), 2.0);

        // A figure: the first line led by its label, read in its format (once more stretched when the value is one field).
        (double? Value, int Line) Figure(string prefix, Func<string?, double?> parse, Func<double, bool> inRange)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (LabelledFigure(Joined(i), prefix) is not { } said) continue;
                if (AtEdge(lines[i], fields[i])) return (null, i);
                // The whole text after the colon, else its first word (a speck read after the figure: "26.87 ?"), else the
                // field after the label's once more, stretched.
                var v = parse(said) ?? parse(said.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
                var valueField = texts[i].Select((t, n) => (t, n)).FirstOrDefault(p => p.n > 0 && p.t.Length > 0 && !p.t.Contains(':')).n;
                if (v is null && valueField > 0) v = parse(Again(i, valueField));
                return (v is { } x && inRange(x) ? v : null, i);
            }
            return (null, -1);
        }

        // Ranges as the reference reads this HUD: mass above 0, resistance 0 to 100, instability 0 or more.
        var (mass, _) = Figure("MASS", LineFigures.Whole, v => v > 0);
        var (resistance, _) = Figure("RES", LineFigures.Percent, v => v is >= 0 and <= 100);
        var (instability, instabilityLine) = Figure("INST", LineFigures.Decimal, v => v >= 0);

        // COMPOSITION: of the lines that say it (within two edits), the first whose volume reads, else the first.
        var composition = -1;
        var compositionReads = false;
        for (var i = 0; i < lines.Count && !compositionReads; i++)
            for (var j = 1; j <= Math.Min(3, texts[i].Count); j++)
                if (PanelNames.Distance(PanelNames.Compact(string.Concat(texts[i].Take(j))), "COMPOSITION") <= LineFigures.LabelEdits)
                {
                    compositionReads = LineFigures.Volume(string.Join(" ", texts[i].Skip(j))) is not null;
                    if (composition < 0 || compositionReads) composition = i;
                    break;
                }
        double? scu = null;
        if (composition >= 0 && !AtEdge(lines[composition], fields[composition]))
        {
            var rest = string.Join(" ", texts[composition].Skip(1));
            scu = LineFigures.Volume(rest);
            if (scu is null && fields[composition].Count >= 2) scu = LineFigures.Volume(Again(composition, fields[composition].Count - 1) is var a && !a.Contains("SCU", StringComparison.OrdinalIgnoreCase) ? a + " SCU" : a);
        }

        var rows = new List<CompositionRow>();
        if (composition >= 0)
            for (var i = composition + 1; i < lines.Count; i++)
            {
                if (AtEdge(lines[i], fields[i])) break;
                var at = i;
                var row = Row(texts[i], lines[i], fields[i], field => Again(at, field), vocabulary, cx, cy);
                if (row is null)
                {
                    if (rows.Count > 0) break;
                    continue;
                }
                rows.Add(row);
                if (ListComplete(rows.Select(r => r.Percent).ToList())) break;
            }

        var badgeFrom = instabilityLine >= 0 ? lines[instabilityLine].Bottom + 2 : (int)Math.Round((Above + layout.FirstBottom + 2 * layout.Pitch) * s);
        var badgeTo = composition >= 0 ? lines[composition].Top : badgeFrom + (int)Math.Round(2 * layout.Pitch * s);
        var (badge, badgeBounds) = BadgeReader.Read(sub, 0, cw - 1, badgeFrom, Math.Min(ch - 1, badgeTo), capHeight);
        var figures = (mass is null ? 0 : 1) + (resistance is null ? 0 : 1) + (instability is null ? 0 : 1);
        return new LineRowsResult(mass, resistance, instability, scu, rows, figures, badge,
            badgeBounds with { X = badgeBounds.X + cx, Y = badgeBounds.Y + cy }, new PixelRect(cx, cy, cw, ch),
            lines.Select((l, i) => new PanelFieldTrace($"line {i}", new PixelRect(cx, l.Top + cy, cw, l.Height), string.Join(" | ", texts[i]), null, null)).ToList());
    }

    private static CompositionRow? Row(IReadOnlyList<string> t, PanelLine line, IReadOnlyList<(int X0, int X1)> fields, Func<int, string> again,
        IReadOnlyDictionary<string, string> vocabulary, int cx, int cy)
    {
        if (t.Count < 3) return null;
        // A speck read before the share ("2 | 2.57% | ..."): the row from its second field.
        if (t.Count >= 4 && LineFigures.Share(t[0]) is null && LineFigures.Share(t[1]) is not null)
            return Row(t.Skip(1).ToList(), line, fields.Skip(1).ToList(), n => again(n + 1), vocabulary, cx, cy);
        if ((LineFigures.Share(t[0]) ?? LineFigures.Share(again(0))) is not { } share) return null;
        if ((LineFigures.Whole(t[^1]) ?? LineFigures.Whole(again(t.Count - 1))) is not { } quality) return null;
        // The name, with any specks read before it dropped: the longest tail that is a printed name, else the snapped whole.
        string? name = null;
        for (var j = 1; j <= t.Count - 2 && name is null; j++)
            name = LineFigures.ExactName(string.Join(" ", t.Skip(j).Take(t.Count - 1 - j)), vocabulary);
        name ??= OreNames.Snap(string.Join(" ", t.Skip(1).Take(t.Count - 2)), vocabulary);
        if (name is null || !RowAccepted(name, (int)quality)) return null;
        var bounds = new PixelRect(fields[0].X0 + cx, line.Top + cy, fields[^1].X1 - fields[0].X0 + 1, line.Height);
        return new CompositionRow(share, name, (int)quality, bounds);
    }

    private static Frame Crop(Frame f, int x0, int y0, int w, int h)
    {
        var bytes = new byte[w * h * 4];
        for (var y = 0; y < h; y++) Array.Copy(f.Bgra, ((y0 + y) * f.Width + x0) * 4, bytes, y * w * 4, w * 4);
        return new Frame(w, h, bytes);
    }
}
