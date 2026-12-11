using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// The rock list read twice: the numeral shapes read each figure glyph by glyph, and the line model reads the whole line
/// (the reference method). At a small size both lose a 6, 8 or 9 to a 0, the shapes in the hundredths and the qualities,
/// the line model in a leading numeral, so where they differ a 0 gives way to the other reader's numeral, and otherwise the
/// line model is taken. The shares then still have to add to 100.
/// </summary>
public static partial class RowAgreement
{
    [GeneratedRegex(@"^\s*(\d{1,3})[.,](\d{2})\s*%")]
    private static partial Regex ShareAtStart();

    [GeneratedRegex(@"(?<![\d.,])(\d{1,4})[^\dA-Za-z]*$")]
    private static partial Regex QualityAtEnd();

    /// <summary>A line as the line model read it ("62.80% TORITE(ORE) 262"): its share and its quality, each null when it is not there.</summary>
    public static (string? Share, string? Quality) Split(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return (null, null);
        string? share = null;
        var rest = line;
        if (ShareAtStart().Match(line) is { Success: true } s)
        {
            share = $"{s.Groups[1].Value}.{s.Groups[2].Value}%";
            rest = line[s.Length..];
        }
        // a quality ends the line after the name: digits with no letter after them and a letter somewhere before
        var q = QualityAtEnd().Match(rest);
        string? quality = q.Success && rest[..q.Index].Any(char.IsAsciiLetter) ? q.Groups[1].Value : null;
        return (share, quality);
    }

    [GeneratedRegex(@"^[^A-Za-z]+|[^A-Za-z)]+$")]
    private static partial Regex FiguresRound();

    /// <summary>A whole line's name: what is left once the share before it and the quality after it are taken off; null when no letters are left.</summary>
    public static string? NamePart(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var rest = ShareAtStart().Match(line) is { Success: true } s ? line[s.Length..] : line;
        var name = FiguresRound().Replace(rest, "").Trim();
        return name.Any(char.IsAsciiLetter) ? name : null;
    }

    [GeneratedRegex(@"^[^\dA-Za-z]*([1-9]\d{0,6}|0)[^\dA-Za-z]*$")]
    private static partial Regex OneWholeNumber();

    /// <summary>A figure box read by the line model as one whole number ("2169"), else null (letters, two numbers, a leading zero).</summary>
    public static string? WholeFigure(string? line) =>
        line is not null && OneWholeNumber().Match(line) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// A name read bare ("TORITE") when the whole line names the same ore with its tag ("TORITE (ORE)"): the tagged name.
    /// A tie between the forms of one ore snaps to the bare one, so the tag comes and goes from look to look otherwise.
    /// </summary>
    public static string Tagged(string name, string? lineName) =>
        lineName is not null && !name.Contains('(', StringComparison.Ordinal)
            && lineName.StartsWith(name + " (", StringComparison.Ordinal) ? lineName : name;

    /// <summary>
    /// The figure to use from the shapes' reading (sure or not) and the line model's, or null when neither will do: the line
    /// model's when the shapes read nothing usable, the shapes' only when sure and the line model has nothing, and where
    /// both read a figure of the same length each numeral from the line model unless it is a 0.
    /// </summary>
    public static string? Pick(string? shape, bool shapeSure, string? line, FigureFormat format)
    {
        var shapeOk = Valid(shape, format);
        // a line reading that is no figure ("3100" for a quality) leaves the shapes' reading only when it is of its length
        if (!Valid(line, format)) return shapeOk && shapeSure && (line is null || line.Length == shape!.Length) ? shape : null;
        if (!shapeOk || shape == line || shape!.Length != line!.Length) return line;
        var merged = new char[line.Length];
        for (var i = 0; i < line.Length; i++)
            merged[i] = line[i] == '0' && char.IsAsciiDigit(shape[i]) ? shape[i] : line[i];
        var text = new string(merged);
        return Valid(text, format) ? text : line;
    }

    /// <summary>
    /// The shares as chosen, unless they do not add to 100 and exactly one change (one line taking the other reader's
    /// figure, or the whole list taking one reader's) makes them add up.
    /// </summary>
    public static IReadOnlyList<string> Balance(IReadOnlyList<(string? Shape, string? Line, string Chosen)> shares)
    {
        var chosen = shares.Select(s => s.Chosen).ToList();
        if (chosen.Count < 2 || chosen.Any(c => ShareValue(c) is null)) return chosen;
        if (AddsUp(chosen)) return chosen;

        var fixes = new List<List<string>>();
        void Try(List<string> list)
        {
            if (list.All(t => ShareValue(t) is not null) && AddsUp(list) && !fixes.Any(f => f.SequenceEqual(list))) fixes.Add(list);
        }
        for (var i = 0; i < shares.Count; i++)
            foreach (var other in new[] { shares[i].Shape, shares[i].Line })
                if (other is not null && other != chosen[i] && ShareValue(other) is not null)
                    Try(chosen.Select((c, k) => k == i ? other : c).ToList());
        Try(shares.Select((s, k) => ShareValue(s.Shape) is not null ? s.Shape! : chosen[k]).ToList());
        Try(shares.Select((s, k) => ShareValue(s.Line) is not null ? s.Line! : chosen[k]).ToList());
        return fixes.Count == 1 ? fixes[0] : chosen;
    }

    /// <summary>The shares add to 100, to within the rounding of each (see <see cref="ShareRepair.ToleranceEach"/>).</summary>
    public static bool AddsUp(IReadOnlyList<string> shares) =>
        shares.Count > 0 && Math.Abs(shares.Sum(t => ShareValue(t) ?? double.NaN) - 100) <= ShareRepair.ToleranceEach * shares.Count;

    /// <summary>
    /// Shares that fall short of 100 by what one 0 read in place of a 6, 8 or 9 would make up (both readers lose those
    /// numerals to a 0 at a small size): that 0 put right, when exactly one 0 and numeral do it; else null.
    /// </summary>
    public static IReadOnlyList<string>? FillZero(IReadOnlyList<string> shares)
    {
        if (shares.Count == 0 || shares.Any(s => ShareValue(s) is null) || AddsUp(shares)) return null;
        var fixes = new List<List<string>>();
        for (var i = 0; i < shares.Count; i++)
            for (var at = 0; at < shares[i].Length; at++)
            {
                if (shares[i][at] != '0') continue;
                foreach (var digit in "689")
                {
                    var text = shares[i][..at] + digit + shares[i][(at + 1)..];
                    var list = shares.Select((s, k) => k == i ? text : s).ToList();
                    if (ShareValue(text) is not null && AddsUp(list)) fixes.Add(list);
                }
            }
        return fixes.Count == 1 ? fixes[0] : null;
    }

    private static bool Valid(string? text, FigureFormat format) => format switch
    {
        FigureFormat.PercentTwoPlaces => ShareValue(text) is not null,
        FigureFormat.Whole => QualityValue(text) is not null,
        _ => false,
    };

    /// <summary>A share's value: two places and a per cent sign, 0 to 100, a leading zero only for "0.dd".</summary>
    private static double? ShareValue(string? text)
    {
        if (text is null || !text.EndsWith('%')) return null;
        var t = text[..^1];
        var dot = t.IndexOf('.');
        if (dot is < 1 or > 3 || t.Length != dot + 3 || (dot > 1 && t[0] == '0')) return null;
        if (!t.Where((c, i) => i != dot).All(char.IsAsciiDigit)) return null;
        var v = double.Parse(t, CultureInfo.InvariantCulture);
        return v <= 100 ? v : null;
    }

    /// <summary>A quality's value: a whole number 0 to 1000 with no leading zero.</summary>
    private static int? QualityValue(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 4 || !text.All(char.IsAsciiDigit) || (text.Length > 1 && text[0] == '0')) return null;
        var v = int.Parse(text, CultureInfo.InvariantCulture);
        return v <= 1000 ? v : null;
    }
}
