using System.Text.RegularExpressions;
using Mining.Core.Reading;

namespace Mining.Core.Refining;

/// <summary>
/// Makes a <see cref="RefineryPanelReading"/> out of the text lines read off one work-order panel, by the panel's own
/// labels rather than by where things stand, so it does not hang on a layout no capture has confirmed yet:
/// <code>
/// SETUP                         WORK ORDER 0
/// PYROMETRIC CHROMALYSIS
/// MATERIALS SELECTED   QUALITY  QTY  YIELD
/// IRON (ORE)               874  484    235
/// TOTAL COST 194.00 aUEC     PROCESSING TIME 7m 22s
///
/// PROCESSING                    WORK ORDER 1
/// MATERIALS YIELDED (CSCU) QUALITY  YIELD  TO DO  DONE
/// IRON                         874    235    228     7
/// YIELD 7.77 cSCU            TIME REMAINING 7m 7s
/// </code>
/// Lines are put into rows by their height on the panel first (text recognition may give a table row as one line or as
/// one line per column). Pure; never throws.
/// </summary>
public static partial class TerminalPanelText
{
    [GeneratedRegex(@"WORK\s*ORDER\s*#?\s*([0-9OoIl|SB]{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex OrderNumber();

    [GeneratedRegex(@"TOTAL\s*COST\s*:?\s*([0-9OoIl|SB][0-9OoIl|SB.,\s]*)", RegexOptions.IgnoreCase)]
    private static partial Regex TotalCost();

    [GeneratedRegex(@"(?:PROCESSING\s*TIME|TIME\s*REMAINING)\s*:?\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TimeField();

    [GeneratedRegex(@"^\s*YIELD\s*:?\s*([0-9OoIl|SB][0-9OoIl|SB.,]*)\s*c?SCU", RegexOptions.IgnoreCase)]
    private static partial Regex YieldSoFar();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static readonly string[] HeaderWords = ["QUALITY", "MATERIALSSELECTED", "MATERIALSYIELDED", "TODO", "MANIFEST", "RAWMATERIALS", "PROCESSINGSELECTION"];

    /// <summary>The panel of kind <paramref name="kind"/> (from its band) the lines say.</summary>
    public static RefineryPanelReading Parse(RefineryPanelKind kind, IReadOnlyList<OcrLine> lines, IReadOnlyList<string>? materials = null)
    {
        var rows = Rows(lines);
        var number = -1;
        var method = "";
        double cost = -1;
        var seconds = -1;
        double yieldSoFar = -1;
        var materialRows = new List<RefineryRowReading>();

        foreach (var text in rows)
        {
            if (number < 0 && OrderNumber().Match(text) is { Success: true } n)
                number = TerminalText.ParseCount(n.Groups[1].Value);
            if (cost < 0 && TotalCost().Match(text) is { Success: true } c)
                cost = TerminalText.ParseAmount(TrimAmount(c.Groups[1].Value));
            if (seconds < 0 && TimeField().Match(text) is { Success: true } t)
                seconds = TerminalText.ParseTime(t.Groups[1].Value);
            if (yieldSoFar < 0 && YieldSoFar().Match(text) is { Success: true } y)
                yieldSoFar = TerminalText.ParseAmount(y.Groups[1].Value);
            if (kind == RefineryPanelKind.Setup && method.Length == 0 && TerminalText.SnapMethod(text) is { Length: > 0 } m)
                method = m;
            if (MaterialRow(kind, text, materials) is { } row)
                materialRows.Add(row);
        }

        return new RefineryPanelReading(kind, number, method, cost, seconds, yieldSoFar, materialRows);
    }

    /// <summary>
    /// A table row: a material's name, then its numbers. SETUP: quality, quantity, yield. PROCESSING and COMPLETED: quality,
    /// yield, to do, done. "--" stands for a number not given and keeps its place. Null for anything else.
    /// </summary>
    internal static RefineryRowReading? MaterialRow(RefineryPanelKind kind, string text, IReadOnlyList<string>? materials)
    {
        var key = TerminalText.Key(text);
        if (HeaderWords.Any(h => key.Contains(h, StringComparison.Ordinal)) || key.Contains("WORKORDER", StringComparison.Ordinal)
            || key.Contains("TOTALCOST", StringComparison.Ordinal) || key.Contains("REMAINING", StringComparison.Ordinal))
            return null;
        var tokens = Spaces().Split(text.Trim()).Where(s => s.Length > 0).ToList();
        // The name runs up to the first token that is a number (or "--") with only numbers after it.
        var split = -1;
        for (var i = 1; i < tokens.Count; i++)
        {
            if (tokens.Skip(i).All(IsNumberToken))
            {
                split = i;
                break;
            }
        }
        if (split < 0) return null;
        var material = TerminalText.SnapMaterial(string.Join(' ', tokens.Take(split)), out _, materials);
        if (material.Length == 0) return null;
        var numbers = tokens.Skip(split).Select(s => s.Trim('-').Length == 0 ? -1 : TerminalText.ParseCount(s)).ToList();
        int At(int i) => i < numbers.Count ? numbers[i] : -1;
        return kind == RefineryPanelKind.Setup
            ? new RefineryRowReading(material, At(0), At(1), At(2)) { Text = text }
            : new RefineryRowReading(material, At(0), -1, At(1), At(2), At(3)) { Text = text };
    }

    private static bool IsNumberToken(string s) => s.Trim('-').Length == 0 || TerminalText.ParseCount(s) >= 0;

    /// <summary>The amount's own characters: "194.00 aUEC PROCESSING" → "194.00".</summary>
    private static string TrimAmount(string s) => Spaces().Split(s.Trim()).FirstOrDefault() ?? "";

    /// <summary>The lines put into rows, top to bottom, each row's pieces left to right joined by two spaces.</summary>
    internal static IReadOnlyList<string> Rows(IReadOnlyList<OcrLine> lines)
    {
        var ordered = lines.Where(l => !string.IsNullOrWhiteSpace(l.Text)).OrderBy(l => l.Bounds.Y + l.Bounds.Height / 2.0).ToList();
        var rows = new List<List<OcrLine>>();
        foreach (var line in ordered)
        {
            var centre = line.Bounds.Y + line.Bounds.Height / 2.0;
            var row = rows.LastOrDefault();
            if (row is not null)
            {
                var first = row[0];
                var rowCentre = first.Bounds.Y + first.Bounds.Height / 2.0;
                var smaller = Math.Min(first.Bounds.Height, line.Bounds.Height);
                // The same row when the centres are close, or when the lettering overlaps by half of the smaller piece: a large
                // value beside its small label starts at the same height but its centre is lower (TIME REMAINING, 3h 31m).
                var overlap = Math.Min(first.Bounds.Y + first.Bounds.Height, line.Bounds.Y + line.Bounds.Height) - Math.Max(first.Bounds.Y, line.Bounds.Y);
                // Only between pieces of like size: a stray read far taller than the lettering (a border read as "|") would otherwise take
                // in every row it stands beside.
                var alike = Math.Max(first.Bounds.Height, line.Bounds.Height) <= 3 * Math.Max(1, smaller);
                if (Math.Abs(centre - rowCentre) <= Math.Max(2, smaller / 2.0) || (alike && overlap >= smaller / 2.0))
                {
                    row.Add(line);
                    continue;
                }
            }
            rows.Add([line]);
        }
        return rows.Select(r => string.Join("  ", r.OrderBy(l => l.Bounds.X).Select(l => l.Text.Trim()))).ToList();
    }
}
