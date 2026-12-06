using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Core.Refining;

/// <summary>The game log's notice that a work order is done: where, and when it was logged.</summary>
public sealed record RefineryCompletion(string Station, DateTimeOffset At);

/// <summary>
/// Reads the game's "A Refinery Work Order has been Completed at &lt;station&gt;" notice out of a Game.log line. The game
/// writes each notice on several lines (added, updated, faded, removed); only the "Added notification" one counts, so one
/// completion is one notice. Example:
/// <c>&lt;2026-12-03T17:51:49.160Z&gt; [Notice] &lt;SHUDEvent_OnNotification&gt; Added notification "A Refinery Work Order has been Completed at Levski: " [2] to queue. …</c>
/// </summary>
public static partial class RefineryLogNotice
{
    [GeneratedRegex(@"^<(?<ts>[^>]+)>.*Added notification ""A Refinery Work Order has been Completed at (?<station>.+?):\s*""")]
    private static partial Regex Completed();

    /// <summary>Cheap pre-check before the regex.</summary>
    public static bool Mentions(string line) => line.Contains("Refinery Work Order has been Completed", StringComparison.Ordinal);

    public static RefineryCompletion? Parse(string? line)
    {
        if (line is null || !Mentions(line)) return null;
        if (Completed().Match(line) is not { Success: true } m) return null;
        if (!DateTimeOffset.TryParse(m.Groups["ts"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) return null;
        var station = m.Groups["station"].Value.Trim();
        return station.Length == 0 ? null : new RefineryCompletion(station, at);
    }
}
