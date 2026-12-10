using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Mining.Core.Account;

/// <summary>Seals the account token before it is written to disk. Unprotect throws a CryptographicException for data it cannot open.</summary>
public interface IProtector
{
    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}

/// <summary>Windows DPAPI for the current user: only this Windows account on this PC can open what it sealed.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiProtector : IProtector
{
    // Ties the sealed bytes to this use, so another app's DPAPI data cannot be passed off as a token.
    private static readonly byte[] Entropy = "Substrate account token v1"u8.ToArray();

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
