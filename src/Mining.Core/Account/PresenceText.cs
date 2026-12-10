using System.Globalization;

namespace Mining.Core.Account;

/// <summary>What the app knows that the profile card may say: whether the game is running, the star system, the career rank, and when the game started.</summary>
public sealed record PresenceState(bool GameRunning, string? System, int Rank, string RankTitle, DateTime? Since);

/// <summary>The card as Discord shows it: two lines and an elapsed-time clock that counts from <see cref="StartUnix"/>.</summary>
public sealed record PresenceActivity(string Details, string State, long? StartUnix)
{
    /// <summary>What makes two cards the same, so an unchanged card is not sent again.</summary>
    public string Key => $"{Details}\u0001{State}\u0001{StartUnix}";
}

/// <summary>Words for the card. Only the star system and the rank go on it: no place codes, ship, money, player name or coordinates.</summary>
public static class PresenceText
{
    public const int MaxLine = 128;

    /// <summary>The card for the game running, or null when there is nothing to show (game closed, or no state).</summary>
    public static PresenceActivity? For(PresenceState? state)
    {
        if (state is not { GameRunning: true }) return null;
        var details = string.IsNullOrWhiteSpace(state.System) ? "Mining" : $"Mining in {state.System.Trim()}";
        var title = string.IsNullOrWhiteSpace(state.RankTitle) ? "" : ": " + state.RankTitle.Trim();
        var line = $"Rank {Math.Max(1, state.Rank).ToString(CultureInfo.InvariantCulture)}{title}";
        long? start = state.Since is { } since ? new DateTimeOffset(DateTime.SpecifyKind(since, DateTimeKind.Utc)).ToUnixTimeSeconds() : null;
        return new PresenceActivity(Cut(details), Cut(line), start);
    }

    private static string Cut(string text) => text.Length <= MaxLine ? text : text[..MaxLine];
}
