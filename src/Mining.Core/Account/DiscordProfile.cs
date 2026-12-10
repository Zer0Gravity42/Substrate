using System.Globalization;

namespace Mining.Core.Account;

/// <summary>
/// The Discord profile behind a linked account, as the Worker read it from Discord: the id (a snowflake, as text), the
/// username, the name shown, and the avatar hash (null when the player has none).
/// </summary>
public sealed record DiscordProfile(string Id, string Username, string DisplayName, string? Avatar)
{
    /// <summary>
    /// Where the profile picture is on Discord's CDN: the player's own at the given size, or the default picture Discord
    /// gives an account with none ((id &gt;&gt; 22) % 6).
    /// </summary>
    public string AvatarUrl(int size)
    {
        if (!string.IsNullOrEmpty(Avatar))
            return $"https://cdn.discordapp.com/avatars/{Id}/{Avatar}.png?size={size.ToString(CultureInfo.InvariantCulture)}";
        var index = ulong.TryParse(Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? (id >> 22) % 6 : 0;
        return $"https://cdn.discordapp.com/embed/avatars/{index.ToString(CultureInfo.InvariantCulture)}.png";
    }
}
