using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>One place the player went: the UTC day (never a clock time) and the place's name as the game's log gave it.</summary>
public sealed record RouteStep(string Day, string Place);

/// <summary>
/// The places a player flies to, from Game.log's "Player Selected Quantum Target" lines. Only the destination text and the
/// UTC day are taken; the ship's entity id, any player name and the rest of the line are never read into the step. A place
/// that does not look like a plain place id (letters, digits, space, underscore, dot, hyphen, at most 64 characters) is
/// dropped, so a name in brackets, a path or an email address can never get through.
/// </summary>
public static partial class GameLogRoute
{
    [GeneratedRegex(@"^<(?<ts>[^>]+)>")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"<Player Selected Quantum Target[^>]*>.*?Player has selected point (?<p>.+?) as their destination")]
    private static partial Regex Destination();

    [GeneratedRegex(@"^[A-Za-z0-9 _.-]{1,64}$")]
    private static partial Regex PlaceText();

    // An entity id the game appends to a marker name; it stays the same across sessions, so it could link summaries.
    [GeneratedRegex(@"_\d{6,}$")]
    private static partial Regex TrailingId();

    [GeneratedRegex(@"\d{6,}")]
    private static partial Regex LongNumber();

    // Markers that point at a player, a parked ship or a one-off nav point rather than a place.
    [GeneratedRegex(@"^(PartyMemberMarker|UnattendedVehicleMarker|NavPoint_Dynamic)", RegexOptions.IgnoreCase)]
    private static partial Regex EntityMarker();

    /// <summary>The step a quantum-target line makes, or null when the line is not one or its place is not a plain place id.</summary>
    public static RouteStep? Parse(string line)
    {
        if (string.IsNullOrEmpty(line) || !line.Contains("Player Selected Quantum Target", StringComparison.Ordinal)) return null;
        if (Destination().Match(line) is not { Success: true } m) return null;
        if (Stamp().Match(line) is not { Success: true } s || DayOf(s.Groups["ts"].Value) is not { } day) return null;
        return Place(m.Groups["p"].Value) is { } place ? new RouteStep(day, place) : null;
    }

    /// <summary>
    /// The place text when it is a plain place id, else null. A trailing entity id is cut off; player, parked-ship and
    /// dynamic nav-point markers, and anything still holding a long number, are dropped.
    /// </summary>
    public static string? Place(string? text)
    {
        var trimmed = text?.Trim();
        if (trimmed is null || EntityMarker().IsMatch(trimmed)) return null;
        trimmed = TrailingId().Replace(trimmed, "");
        return trimmed.Length > 0 && PlaceText().IsMatch(trimmed) && !LongNumber().IsMatch(trimmed) ? trimmed : null;
    }

    /// <summary>The UTC day (yyyy-MM-dd) of a log timestamp such as 2026-12-08T09:35:31.393Z, or null when it is not one.</summary>
    public static string? DayOf(string? timestamp) =>
        DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
}
