namespace Mining.Core.Account;

/// <summary>
/// The Discord application this build signs in with. An empty <see cref="ClientId"/> means sign-in is not set up in this
/// build; nothing else changes. The redirect is a fixed loopback port, because Discord matches the registered one exactly.
/// </summary>
public static class DiscordSettings
{
    public const string ClientId = "1580470243162333206";

    public const int RedirectPort = 53134;

    public static string RedirectUri => $"http://127.0.0.1:{RedirectPort}/callback";
}
