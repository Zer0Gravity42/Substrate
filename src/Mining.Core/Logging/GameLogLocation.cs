using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>
/// Where the game said the player is: a jurisdiction entered (or, when <paramref name="Place"/> is set, a place the player's
/// inventory moved to, see <see cref="GameLogPlace"/>) and the star system it belongs to.
/// </summary>
public sealed record LocationEvent(string Jurisdiction, string System, DateTime? At, string? Place = null);

/// <summary>
/// Where the player is, as far as the game's own log says. Game.log has no "current system" line, so two signals are used,
/// whichever is newer: the place codes of "requested inventory for Location[...]" (see <see cref="GameLogPlace"/>), and the
/// on-screen notice "Entered X Jurisdiction". Crusader Industries, ArcCorp, Hurston Dynamics, microTech and Klescher are
/// Stanton's, Rough &amp; Ready is Pyro's and People's Alliance is Nyx's; "UEE", "Ungoverned" and "Monitored Space" turn up in
/// every system, so they say nothing and are ignored.
/// It reads only Game.log (the live file), from where it last stopped, and only the notice lines; the first look takes
/// the last <see cref="FirstLook"/> bytes, so a session already under way is found. Thread-safe; never throws.
/// </summary>
public sealed partial class GameLogLocation
{
    public const long FirstLook = 2 * 1024 * 1024;
    private const long MaxRead = 4 * 1024 * 1024;

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Crusader Industries"] = "Stanton",
        ["ArcCorp"] = "Stanton",
        ["Hurston Dynamics"] = "Stanton",
        ["microTech"] = "Stanton",
        ["Klescher Rehabilitation"] = "Stanton",
        ["Rough & Ready"] = "Pyro",
        ["People's Alliance"] = "Nyx",
    };

    private readonly Lock _gate = new();
    private readonly List<Refining.RefineryCompletion> _completions = [];
    private readonly List<RouteStep> _route = [];
    private long _offset = -1;

    [GeneratedRegex(@"^<(?<ts>[^>]+)> .*Added notification ""Entered (?<j>.+?) Jurisdiction: "" \[")]
    private static partial Regex Entered();

    /// <summary>The system a jurisdiction belongs to, or null when it does not say (UEE, Ungoverned, unknown).</summary>
    public static string? SystemOf(string jurisdiction)
    {
        if (Known.TryGetValue(jurisdiction.Trim(), out var s)) return s;
        foreach (var name in new[] { "Stanton", "Pyro", "Nyx" })
            if (jurisdiction.Contains(name, StringComparison.OrdinalIgnoreCase)) return name;
        return null;
    }

    /// <summary>
    /// The refinery work orders the log said were completed (see <see cref="Refining.RefineryLogNotice"/>) in the polls
    /// since the last call, oldest first. The first poll's look back can include ones from before the app started.
    /// </summary>
    public IReadOnlyList<Refining.RefineryCompletion> TakeRefineryCompletions()
    {
        lock (_gate)
        {
            var list = _completions.ToList();
            _completions.Clear();
            return list;
        }
    }

    /// <summary>
    /// The places the log said the player flew to or entered (a jurisdiction that names a system) in the polls since the last
    /// call, oldest first. Each step is a UTC day and a plain place name (see <see cref="GameLogRoute"/>).
    /// </summary>
    public IReadOnlyList<RouteStep> TakeRoute()
    {
        lock (_gate)
        {
            var list = _route.ToList();
            _route.Clear();
            return list;
        }
    }

    /// <summary>
    /// Reads what the game has logged since the last call and returns the newest notice that names a system, or null
    /// when there is none (or the file cannot be read).
    /// </summary>
    public LocationEvent? Poll(string liveFolder)
    {
        try
        {
            var path = Path.Combine(liveFolder, "Game.log");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            lock (_gate)
            {
                var length = stream.Length;
                var skipFirstLine = false;
                if (_offset < 0 || length < _offset)
                {
                    _offset = Math.Max(0, length - FirstLook);
                    skipFirstLine = _offset > 0;
                }
                if (length - _offset > MaxRead)
                {
                    _offset = length - MaxRead;
                    skipFirstLine = true;
                }
                if (length <= _offset) return null;

                var buffer = new byte[length - _offset];
                stream.Position = _offset;
                var read = stream.Read(buffer, 0, buffer.Length);
                var end = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                if (end < 0) return null; // no whole line yet
                _offset += end + 1;

                LocationEvent? newest = null;
                var first = true;
                foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
                {
                    if (first && skipFirstLine) { first = false; continue; }
                    first = false;
                    if (Refining.RefineryLogNotice.Parse(line) is { } done) { _completions.Add(done); continue; }
                    if (GameLogRoute.Parse(line) is { } step) { _route.Add(step); continue; }
                    if (GameLogPlace.Parse(line) is { } fix)
                    {
                        newest = new LocationEvent(fix.Place, fix.System, fix.At, fix.Place);
                        if (fix.Day is { } day && GameLogRoute.Place(fix.Code) is { } code) _route.Add(new RouteStep(day, code));
                        continue;
                    }
                    if (!line.Contains("Entered ", StringComparison.Ordinal)) continue;
                    if (Entered().Match(line) is not { Success: true } m) continue;
                    var jurisdiction = m.Groups["j"].Value;
                    if (SystemOf(jurisdiction) is not { } system) continue;
                    if (GameLogRoute.Place(jurisdiction) is { } place && GameLogRoute.DayOf(m.Groups["ts"].Value) is { } routeDay)
                        _route.Add(new RouteStep(routeDay, place));
                    DateTime? at = DateTime.TryParse(m.Groups["ts"].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : null;
                    newest = new LocationEvent(jurisdiction, system, at);
                }
                return newest;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
