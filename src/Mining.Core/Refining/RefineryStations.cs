using System.Text.RegularExpressions;

namespace Mining.Core.Refining;

/// <summary>
/// Refinery station names, so that the terminal's header ("HUR-L1 GREEN GLADE STATION"), the game log ("Levski", "CRU-L1
/// Ambitious Dream Station") and the station picker's UEX names ("Refinement Center - Levski", "Refinement Processing -
/// MIC-L2") all name one station the same way.
/// </summary>
public static partial class RefineryStations
{
    /// <summary>Refinery stations as the game's log names them. Not complete: other names are kept as read.</summary>
    public static IReadOnlyList<string> Known { get; } =
    [
        "Levski",
        "ARC-L1 Wide Forest Station",
        "ARC-L2 Lively Pathway Station",
        "ARC-L4 Faint Glen Station",
        "CRU-L1 Ambitious Dream Station",
        "HUR-L1 Green Glade Station",
        "HUR-L2 Faithful Dream Station",
        "MIC-L1 Shallow Frontier Station",
        "MIC-L2 Long Forest Station",
        "MIC-L5 Modern Icarus Station",
        "Pyro Gateway",
        "Stanton Gateway",
        "Nyx Gateway",
        "Checkmate",
        "Orbituary",
        "Ruin Station",
    ];

    [GeneratedRegex(@"^\s*Refine(?:ment|ry)(?:\s+(?:Center|Centre|Processing))?\s*-\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TerminalPrefix();

    [GeneratedRegex(@"\b([A-Z]{3})\s*-?\s*L\s*([1-5])\b", RegexOptions.IgnoreCase)]
    private static partial Regex LagrangeCode();

    /// <summary>"HUR-L1" from any spelling of an L-point station ("hur l1", "HUR-L1 GREEN GLADE"); null for none.</summary>
    public static string? CodeOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var m = LagrangeCode().Match(name);
        return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}-L{m.Groups[2].Value}" : null;
    }

    /// <summary>
    /// The station a name stands for, as <see cref="Known"/> spells it: UEX's terminal prefix taken off, an L-point code
    /// expanded, near misses of a read snapped. A name that is none of them comes back trimmed, as given; "" for blank.
    /// </summary>
    public static string Canonical(string? name, IEnumerable<string>? extra = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var s = TerminalPrefix().Replace(name.Trim(), "").Trim();
        var names = extra is null ? Known : Known.Concat(extra.Select(e => TerminalPrefix().Replace(e.Trim(), "").Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (CodeOf(s) is { } code)
        {
            return names.Where(k => CodeOf(k) == code).OrderByDescending(k => k.Length).FirstOrDefault() ?? code;
        }
        var snapped = TerminalText.Snap(s, names, maxShare: 0.2);
        return snapped.Length > 0 ? snapped : s;
    }

    /// <summary>Whether two names are one station.</summary>
    public static bool Same(string? a, string? b)
    {
        var ca = Canonical(a);
        var cb = Canonical(b);
        if (ca.Length == 0 || cb.Length == 0) return false;
        if (string.Equals(ca, cb, StringComparison.OrdinalIgnoreCase)) return true;
        return CodeOf(ca) is { } code && code == CodeOf(cb);
    }

    /// <summary>
    /// The station a terminal's header names, or "" when the read is near none of the known ones (a header read is never
    /// taken as it stands: half a word is not a station).
    /// </summary>
    public static string FromHeader(string? text, IEnumerable<string>? extra = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var canonical = Canonical(text, extra);
        var names = extra is null ? Known : Known.Concat(extra);
        return names.Any(n => Same(n, canonical)) ? canonical : "";
    }
}
