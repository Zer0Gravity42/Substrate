using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>Where the game said the player's inventory moved to: the place code, the star system it is in, and a readable name.</summary>
public sealed record PlaceFix(string Code, string System, string Place, DateTime? At, string? Day = null);

/// <summary>
/// The place codes in Game.log's "requested inventory for Location[CODE]" lines, which the game writes whenever the player
/// arrives at a station, rest stop, gateway or outpost, and the star system each one is in. The codes follow a few shapes
/// (checked against 92 different codes in 337 of the owner's logs):
/// <c>RR_JP_PyroStanton</c> (a gateway: the system it sits in, then the one it leads to), <c>RR_MIC_L5</c> and <c>RR_P3_LEO</c>
/// (a rest stop at a Lagrange point or low orbit; MIC, CRU, HUR, ARC and S1 to S4 are Stanton's, P1 to P6 Pyro's), and every
/// other place with the system's name in it (<c>Stanton2b_ASD_Delve_Facility_003</c>, <c>Nyx_Levski</c>,
/// <c>AsteroidClusterBase_Nyx_Social_Keeger_002</c>). A code that does not say a system the app knows is left alone, never guessed.
/// Only the code and the time are read from the line; the player's name is never taken.
/// </summary>
public static partial class GameLogPlace
{
    private static readonly string[] Systems = ["Stanton", "Pyro", "Nyx"];

    [GeneratedRegex(@"^<(?<ts>[^>]+)>.*requested inventory for Location\[(?<c>[A-Za-z0-9_]{1,80})\]")]
    private static partial Regex Request();

    [GeneratedRegex(@"^RR_JP_(?<a>[A-Z][a-z]+)(?<b>[A-Z][a-z]+)$")]
    private static partial Regex Gateway();

    [GeneratedRegex(@"^RR_(?<body>CRU|HUR|ARC|MIC|S[1-4]|P[1-6])_(?<slot>L[1-5]|LEO)$")]
    private static partial Regex RestStop();

    [GeneratedRegex(@"^(?<sys>Stanton|Pyro|Nyx)(?<body>\d*[a-z]?)$", RegexOptions.IgnoreCase)]
    private static partial Regex SystemToken();

    // A rest stop's body: its planet's name (Stanton's S1 to S4 are Hurston, Crusader, ArcCorp and microTech).
    private static readonly Dictionary<string, string> RestBodies = new(StringComparer.Ordinal)
    {
        ["HUR"] = "Hurston", ["S1"] = "Hurston", ["CRU"] = "Crusader", ["S2"] = "Crusader",
        ["ARC"] = "ArcCorp", ["S3"] = "ArcCorp", ["MIC"] = "microTech", ["S4"] = "microTech",
        ["P1"] = "Pyro I", ["P2"] = "Monox", ["P3"] = "Bloom", ["P4"] = "Pyro IV", ["P5"] = "Pyro V", ["P6"] = "Terminus",
    };

    // The space station in low orbit of each Stanton planet.
    private static readonly Dictionary<string, string> LowOrbitStations = new(StringComparer.Ordinal)
    {
        ["HUR"] = "Everus Harbor", ["S1"] = "Everus Harbor", ["CRU"] = "Seraphim Station", ["S2"] = "Seraphim Station",
        ["ARC"] = "Baijini Point", ["S3"] = "Baijini Point", ["MIC"] = "Port Tressler", ["S4"] = "Port Tressler",
    };

    // The numbers after a system's name in a code: 2b is Daymar, 3a is Lyria.
    private static readonly Dictionary<string, string> StantonBodies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1"] = "Hurston", ["1a"] = "Arial", ["1b"] = "Aberdeen", ["1c"] = "Magda", ["1d"] = "Ita",
        ["2"] = "Crusader", ["2a"] = "Cellin", ["2b"] = "Daymar", ["2c"] = "Yela",
        ["3"] = "ArcCorp", ["3a"] = "Lyria", ["3b"] = "Wala",
        ["4"] = "microTech", ["4a"] = "Calliope", ["4b"] = "Clio", ["4c"] = "Euterpe",
    };

    private static readonly Dictionary<string, string> PyroBodies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1"] = "Pyro I", ["2"] = "Monox", ["3"] = "Bloom", ["4"] = "Pyro IV", ["5"] = "Pyro V", ["6"] = "Terminus",
    };

    private static readonly Dictionary<string, string> Places = new(StringComparer.Ordinal)
    {
        ["Orison"] = "Orison", ["Area18"] = "Area 18", ["NewBabbage"] = "New Babbage", ["Lorville"] = "Lorville", ["Levski"] = "Levski",
    };

    /// <summary>The system a place code is in (Stanton, Pyro or Nyx), or null when it does not say.</summary>
    public static string? SystemOf(string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        if (Gateway().Match(code) is { Success: true } g) return Systems.Contains(g.Groups["a"].Value, StringComparer.Ordinal) ? g.Groups["a"].Value : null;
        if (RestStop().Match(code) is { Success: true } r) return r.Groups["body"].Value[0] == 'P' ? "Pyro" : "Stanton";
        if (code == "GrimHEX") return "Stanton";
        foreach (var token in code.Split('_'))
            if (SystemToken().Match(token) is { Success: true } t)
                return Systems.First(s => s.Equals(t.Groups["sys"].Value, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    /// <summary>The place a code stands for in words: a station, a Lagrange point, a gateway or a place's own name.</summary>
    public static string NameOf(string code)
    {
        if (Gateway().Match(code) is { Success: true } g) return $"{g.Groups["a"].Value} to {g.Groups["b"].Value} jump point";
        if (RestStop().Match(code) is { Success: true } r)
        {
            var body = r.Groups["body"].Value;
            if (r.Groups["slot"].Value != "LEO") return $"{RestBodies[body]} {r.Groups["slot"].Value}";
            return LowOrbitStations.TryGetValue(body, out var station) ? station : $"{RestBodies[body]} low orbit";
        }
        if (code == "GrimHEX") return "Grim HEX";

        var tokens = code.Split('_');
        var at = Array.FindIndex(tokens, t => SystemToken().IsMatch(t));
        if (at < 0) return string.Join(' ', tokens);
        var system = SystemToken().Match(tokens[at]);
        var rest = string.Join(' ', tokens.Skip(at + 1));
        var before = string.Join(' ', tokens.Take(at));
        var bodyName = (system.Groups["sys"].Value.ToLowerInvariant() switch { "stanton" => StantonBodies, "pyro" => PyroBodies, _ => null })
            is { } table && table.TryGetValue(system.Groups["body"].Value, out var named) ? named : null;
        if (Places.TryGetValue(rest.Replace(" ", ""), out var place)) return place;
        if (rest.Length == 0) rest = before;
        if (rest.Length == 0) return bodyName ?? system.Groups["sys"].Value;
        return bodyName is null ? rest : $"{bodyName}: {rest}";
    }

    /// <summary>The place a "requested inventory for Location[...]" line puts the player at, or null when the line is not one or the code names no known system.</summary>
    public static PlaceFix? Parse(string line)
    {
        if (string.IsNullOrEmpty(line) || !line.Contains("requested inventory for Location[", StringComparison.Ordinal)) return null;
        if (Request().Match(line) is not { Success: true } m) return null;
        var code = m.Groups["c"].Value;
        if (SystemOf(code) is not { } system) return null;
        DateTime? at = DateTime.TryParse(m.Groups["ts"].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : null;
        return new PlaceFix(code, system, NameOf(code), at, GameLogRoute.DayOf(m.Groups["ts"].Value));
    }
}
