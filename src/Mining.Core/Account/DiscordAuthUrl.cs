namespace Mining.Core.Account;

/// <summary>
/// The Discord page that asks the player to link: an authorisation code for the scope identify only (id, username, display
/// name, avatar), with the PKCE challenge and the state. Discord asks every time (prompt=consent), so the player always
/// sees what is shared.
/// </summary>
public static class DiscordAuthUrl
{
    public const string AuthorizeEndpoint = "https://discord.com/oauth2/authorize";

    public static Uri Build(string clientId, string redirectUri, string challenge, string state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(redirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(challenge);
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        (string Key, string Value)[] query =
        [
            ("response_type", "code"),
            ("client_id", clientId),
            ("scope", "identify"),
            ("redirect_uri", redirectUri),
            ("state", state),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
            ("prompt", "consent"),
        ];
        return new Uri(AuthorizeEndpoint + "?" + string.Join("&", query.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value))));
    }
}
