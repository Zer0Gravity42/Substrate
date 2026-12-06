using System.Security.Cryptography;

namespace Mining.Core.Updates;

/// <summary>
/// checksums.txt in the <c>sha256sum</c> format: one <c>&lt;64 hex digits&gt;  &lt;file name&gt;</c> per line
/// (a <c>*</c> before the name, binary mode, is allowed). Blank lines and <c>#</c> comments are skipped.
/// </summary>
public static class Checksums
{
    public static IReadOnlyDictionary<string, string> Parse(string? text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var space = line.IndexOfAny([' ', '\t']);
            if (space != 64)
                continue;
            var hash = line[..64];
            var name = line[space..].TrimStart(' ', '\t').TrimStart('*').Trim();
            if (name.Length == 0 || !hash.All(char.IsAsciiHexDigit))
                continue;
            if (map.TryGetValue(name, out var earlier) && !string.Equals(earlier, hash, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException($"checksums.txt lists {name} twice with different hashes.");
            map[name] = hash.ToLowerInvariant();
        }
        return map;
    }

    public static string Sha256Hex(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string Sha256OfFile(string path)
    {
        using var file = File.OpenRead(path);
        return Sha256Hex(file);
    }

    /// <summary>Throws <see cref="UpdateException"/> unless the file's SHA-256 is the one checksums.txt gives for <paramref name="fileName"/>.</summary>
    public static void Verify(string filePath, string fileName, string checksumsText)
    {
        var map = Parse(checksumsText);
        if (!map.TryGetValue(fileName, out var expected))
            throw new UpdateException($"checksums.txt has no line for {fileName}; not installing.");
        var actual = Sha256OfFile(filePath);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException($"The download of {fileName} does not match its checksum; not installing.");
    }
}
