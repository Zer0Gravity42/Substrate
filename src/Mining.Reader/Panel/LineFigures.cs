using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Reader.Panel;

/// <summary>
/// The line model's text taken as a panel's figures and names: the HUD's 0 read as O and 1 as I or l, a whole number,
/// a per cent, a share (one to three digits and two places), a two-place decimal, a volume ("8.58 SCU", "754.38m SCU"),
/// and a printed name exactly.
/// </summary>
public static partial class LineFigures
{
    /// <summary>A label may be this many edits from its word ("RESISTANCE:" read "RESISTANCE").</summary>
    public const int LabelEdits = 2;

    /// <summary>The vocabulary name <paramref name="read"/> is exactly (spaces aside), or null.</summary>
    internal static string? ExactName(string read, IReadOnlyDictionary<string, string> vocabulary)
    {
        var compact = PanelNames.Compact(read);
        if (compact.Length == 0) return null;
        // A long name cut at the panel's edge ("HEPHAESTANITE (R"): the ore without its form.
        var open = compact.IndexOf('(', StringComparison.Ordinal);
        if (open > 0 && !compact.EndsWith(')')) compact = compact[..open];
        return vocabulary.TryGetValue(compact, out var exact) ? exact : null;
    }

    /// <summary>A figure's characters as digits: the HUD's 0 read as a letter O, its 1 as I or l.</summary>
    internal static string Digits(string? text) =>
        new((text ?? "").Where(c => !char.IsWhiteSpace(c)).Select(c => c switch { 'O' or 'o' => '0', 'I' or 'l' or '|' => '1', _ => c }).ToArray());

    internal static double? Whole(string? text) =>
        WholeShape().Match(Digits(text)) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    internal static double? Percent(string? text) =>
        PercentShape().Match(Digits(text)) is { Success: true } m && double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var v && v <= 100 ? v : null;

    internal static double? Share(string? text) =>
        ShareShape().Match(RestoreShare(Digits(text))) is { Success: true } m && double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var v && v > 0 && v <= 100 ? v : null;

    /// <summary>
    /// The HUD always prints two places, so a share read with its point dropped ("334%", "4159%") has one reading: the point
    /// goes two places from the end. Other text is returned unchanged.
    /// </summary>
    internal static string RestoreShare(string digits) =>
        PointlessShareShape().Match(digits) is { Success: true } m ? m.Groups[1].Value.Insert(m.Groups[1].Value.Length - 2, ".") + "%" : digits;

    internal static double? Decimal(string? text) =>
        DecimalShape().Match(Digits(text)) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    /// <summary>"8.58 SCU", or under one SCU "754.38m SCU" (milli-SCU). A volume read with its point dropped ("3229SCU") is 32.29.</summary>
    internal static double? Volume(string? text)
    {
        var t = (text ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        var m = VolumeShape().Match(t);
        string number;
        if (m.Success) number = Digits(m.Groups[1].Value);
        else if (PointlessVolumeShape().Match(t) is { Success: true } p)
        {
            var d = Digits(p.Groups[1].Value);
            number = d.Insert(d.Length - 2, ".");
            m = p;
        }
        else return null;
        var v = double.Parse(number, CultureInfo.InvariantCulture);
        return m.Groups[2].Value == "M" ? v / 1000 : v;
    }

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex WholeShape();

    [GeneratedRegex(@"^([+-]?\d+)%$")]
    private static partial Regex PercentShape();

    [GeneratedRegex(@"^(\d{1,3}\.\d\d)%$")]
    private static partial Regex ShareShape();

    [GeneratedRegex(@"^-?\d+\.\d\d$")]
    private static partial Regex DecimalShape();

    [GeneratedRegex(@"^([\dOIl]+\.[\dOIl]{2})(M?)SCU$")]
    private static partial Regex VolumeShape();

    [GeneratedRegex(@"^([\dOIl]{3,4})(M?)SCU$")]
    private static partial Regex PointlessVolumeShape();

    [GeneratedRegex(@"^(\d{3,4})%$")]
    private static partial Regex PointlessShareShape();
}
