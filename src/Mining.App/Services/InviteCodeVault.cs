using System.Security.Cryptography;
using System.Text;

namespace Mining.App.Services;

/// <summary>
/// Keeps the upload invite code protected for this Windows user (DPAPI), so the settings file holds no readable code.
/// A code that cannot be read (another user's profile, a damaged file) comes back as null; the tester enters it again.
/// </summary>
public static class InviteCodeVault
{
    public static string? Protect(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(code.Trim()), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    public static string? Unprotect(string? protectedBase64)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
