using System.Security.Cryptography;
using System.Text;

namespace Mining.Core.Account;

/// <summary>
/// Proof Key for Code Exchange (RFC 7636, S256): a random verifier the app keeps, and its challenge, which goes in the
/// sign-in address. Also the random state that ties Discord's answer to the sign-in that asked for it.
/// </summary>
public static class Pkce
{
    /// <summary>A new verifier (64 URL-safe characters from 48 random bytes) and its challenge.</summary>
    public static (string Verifier, string Challenge) Create()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        return (verifier, Challenge(verifier));
    }

    /// <summary>The S256 challenge of a verifier: base64url of its SHA-256, with no padding.</summary>
    public static string Challenge(string verifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(verifier);
        return Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    }

    /// <summary>A random state for one sign-in: 32 random bytes, URL-safe.</summary>
    public static string RandomState() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
