using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mining.Core.Ores;

namespace Mining.Core.Refining;

/// <summary>
/// Turns the text read off a refinery terminal into values: times, amounts, percents, counts, and the names of methods
/// and materials snapped to the lists we know. Every parser is forgiving about what text recognition does to the
/// terminal's font (O for 0, I or l for 1, S for 5, B for 8, stray spaces) and gives -1 or "" rather than guess.
/// </summary>
public static partial class TerminalText
{
    /// <summary>The game's refining methods, as the terminal names them.</summary>
    public static IReadOnlyList<string> Methods { get; } =
    [
        "Cormack Method",
        "Dinyx Solventation",
        "Electrostarolysis",
        "Ferron Exchange",
        "Gaskin Process",
        "Kazen Winnowing",
        "Pyrometric Chromalysis",
        "Thermonatic Deposition",
        "XCR Reaction",
    ];

    /// <summary>What goes into a refinery besides ores: the inert part of a load, and salvage.</summary>
    public static IReadOnlyList<string> OtherMaterials { get; } = ["Inert Materials", "Construction Materials", "Recycled Material Composite"];

    private static readonly Lazy<IReadOnlyList<string>> DefaultMaterials = new(() =>
        OreCatalog.Default.Ores.Select(o => o.Name).Concat(OtherMaterials).ToList());

    /// <summary>Ore names from the catalogue and <see cref="OtherMaterials"/>.</summary>
    public static IReadOnlyList<string> Materials => DefaultMaterials.Value;

    [GeneratedRegex(@"(\d+)\s*([dhms])", RegexOptions.IgnoreCase)]
    private static partial Regex TimePart();

    [GeneratedRegex(@"(?<=\d)[1Il|]-[1Il|](?=\s|$)")]
    private static partial Regex HourStrokes();

    /// <summary>
    /// "7m 22s" → 442, "1h 2m" → 3720, "45s" → 45, "2d 4h" → 187200. Digits misread as letters are put right first
    /// ("1h O2m"). -1 for anything that is not a time: no unit, a unit twice, units out of order, or nothing at all.
    /// </summary>
    public static int ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;
        // The terminal's h comes out as two strokes joined by a dash ("31-1 28m" for "3h 28m"): a dash is no part of a figure.
        var s = FixDigitsBeforeUnits(HourStrokes().Replace(text.Trim(), "h"));
        var matches = TimePart().Matches(s);
        if (matches.Count == 0) return -1;
        // Everything but the parts and spaces must be gone: "7m 22s" yes, "7m 22" no.
        if (TimePart().Replace(s, "").Trim().Length != 0) return -1;
        const string order = "dhms";
        var last = -1;
        long seconds = 0;
        foreach (Match m in matches)
        {
            var unit = order.IndexOf(char.ToLowerInvariant(m.Groups[2].Value[0]));
            if (unit <= last) return -1; // twice, or out of order
            last = unit;
            if (!long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 100_000) return -1;
            seconds += n * unit switch { 0 => 86400, 1 => 3600, 2 => 60, _ => 1 };
        }
        return seconds is > 0 and <= 30L * 86400 ? (int)seconds : -1;
    }

    /// <summary>
    /// "194.00" → 194, "1,234.50 aUEC" → 1234.5, "12 345" → 12345. -1 when there is no number.
    /// A comma followed by exactly two digits at the end is taken as a decimal point (some fonts read "." as ",").
    /// </summary>
    public static double ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;
        var s = Regex.Replace(text, "(?i)a?uec", "").Trim();
        s = FixDigits(s).Replace(" ", "");
        if (Regex.IsMatch(s, @"^\d+,\d{2}$")) s = s.Replace(',', '.');
        s = s.Replace(",", "");
        return Regex.IsMatch(s, @"^\d+(\.\d+)?$") && double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? v
            : -1;
    }

    /// <summary>"103%" → 103, "42804 %" → 42804; -1 for anything else (a percent sign is required).</summary>
    public static int ParsePercent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;
        var s = text.Trim();
        if (!s.EndsWith('%')) return -1;
        return ParseCount(s[..^1]);
    }

    /// <summary>"874" → 874 with O/I/l/S/B put right ("8O4" → 804); -1 for "--", blanks and anything else.</summary>
    public static int ParseCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;
        var s = FixDigits(text.Trim()).Replace(" ", "").Replace(",", "");
        return s.Length is > 0 and <= 9 && s.All(char.IsAsciiDigit) ? int.Parse(s, CultureInfo.InvariantCulture) : -1;
    }

    /// <summary>The method a read names, as <see cref="Methods"/> spells it; "" when none is near.</summary>
    public static string SnapMethod(string? text) => Snap(text, Methods, maxShare: 0.25);

    /// <summary>
    /// The material a read names: "IRON (ORE)", "QUANTAINIUM (RAW)" and the refined "IRON" all give "Iron"; "" when none is
    /// near. <paramref name="inert"/> is true for the inert part of a load.
    /// </summary>
    public static string SnapMaterial(string? text, out bool inert, IReadOnlyList<string>? materials = null)
    {
        inert = false;
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = Regex.Replace(text, @"\((?:ORE|RAW)\)|\b(?:ORE|RAW)\b", "", RegexOptions.IgnoreCase);
        var found = Snap(s, materials ?? Materials, maxShare: 0.25);
        inert = found.Equals("Inert Materials", StringComparison.OrdinalIgnoreCase);
        return found;
    }

    /// <summary>
    /// The name in <paramref name="names"/> nearest the read, compared on letters and digits only, upper case: an exact
    /// match first, else the one fewest edits away when that is at most <paramref name="maxShare"/> of its length and
    /// strictly nearer than the next. "" for none.
    /// </summary>
    public static string Snap(string? text, IEnumerable<string> names, double maxShare)
    {
        var read = Key(text);
        if (read.Length < 2) return "";
        string best = "";
        var bestDistance = int.MaxValue;
        var secondDistance = int.MaxValue;
        foreach (var name in names)
        {
            var key = Key(name);
            if (key == read) return name;
            var d = Distance(read, key);
            var allowed = key.Length < 3 ? 0 : Math.Max(1, (int)(key.Length * maxShare));
            if (d > allowed) continue;
            if (d < bestDistance)
            {
                secondDistance = bestDistance;
                bestDistance = d;
                best = name;
            }
            else if (d < secondDistance)
                secondDistance = d;
        }
        return bestDistance < secondDistance ? best : "";
    }

    /// <summary>Letters and digits only, upper case: "Iron (Ore)" → "IRONORE".</summary>
    public static string Key(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));
        return sb.ToString();
    }

    /// <summary>The fewest single-character insertions, deletions and substitutions that turn one into the other.</summary>
    public static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    /// <summary>Letters text recognition gives for the terminal's digits, put back.</summary>
    internal static string FixDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            sb.Append(c switch
            {
                'O' or 'o' or 'D' or 'Q' => '0',
                'I' or 'l' or '|' or 'i' or '!' => '1',
                'S' or 's' => '5',
                'B' => '8',
                'Z' or 'z' => '2',
                'G' => '6',
                _ => c,
            });
        return sb.ToString();
    }

    /// <summary>In a time, only what stands before a unit letter is a number: "1h O2m" → "1h 02m" (h, m, s and d kept).</summary>
    private static string FixDigitsBeforeUnits(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var isUnit = c is 'd' or 'h' or 'm' or 's' or 'D' or 'H' or 'M' or 'S' && (i == 0 || !char.IsAsciiLetter(s[i - 1]) || IsDigitLike(s[i - 1]))
                         && (i + 1 == s.Length || !char.IsAsciiLetter(s[i + 1]));
            sb.Append(isUnit ? char.ToLowerInvariant(c) : FixDigits(c.ToString())[0]);
        }
        return sb.ToString();
    }

    private static bool IsDigitLike(char c) => FixDigits(c.ToString())[0] is >= '0' and <= '9';
}
