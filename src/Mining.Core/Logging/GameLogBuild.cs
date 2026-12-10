using System.Text;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>The game's version (4.10.201.48085), its build number and its channel folder (LIVE, PTU...) from the head of Game.log.</summary>
public sealed record GameLogInfo(string Version, string? Build, string? Channel)
{
    /// <summary>"4.10.201.48085 LIVE": the version and, when known, the channel.</summary>
    public string Text => Channel is null ? Version : $"{Version} {Channel}";
}

/// <summary>
/// The game's build number from the head of Game.log ("Build(10456789)"). Only the first <see cref="HeadBytes"/> are read and
/// only the digits inside "Build(...)" are kept; nothing else of the log is taken. Never throws.
/// </summary>
public static partial class GameLogBuild
{
    public const int HeadBytes = 64 * 1024;

    [GeneratedRegex(@"\bBuild\((?<n>\d{4,12})\)")]
    private static partial Regex BuildNumber();

    [GeneratedRegex(@"ProductVersion: (?<v>\d{1,3}(?:\.\d{1,6}){1,3})")]
    private static partial Regex ProductVersion();

    // Only the folder above Bin64 is kept (LIVE, PTU, EPTU...): never the rest of the path, which can hold a user name.
    [GeneratedRegex(@"Executable: .*[\\/](?<ch>[A-Za-z][A-Za-z0-9-]{1,15})[\\/]Bin64[\\/]")]
    private static partial Regex Channel();

    /// <summary>The version, build and channel in a log's head, or null when it names no version.</summary>
    public static GameLogInfo? ParseInfo(string text)
    {
        if (string.IsNullOrEmpty(text) || ProductVersion().Match(text) is not { Success: true } v) return null;
        var channel = Channel().Match(text) is { Success: true } c ? c.Groups["ch"].Value.ToUpperInvariant() : null;
        return new GameLogInfo(v.Groups["v"].Value, Parse(text), channel);
    }

    /// <summary>The version, build and channel from the live folder's Game.log, or null.</summary>
    public static GameLogInfo? ReadInfo(string liveFolder) => Head(liveFolder) is { } head ? ParseInfo(head) : null;

    /// <summary>The build number in <paramref name="text"/>, or null when there is none.</summary>
    public static string? Parse(string text) =>
        text is not null && BuildNumber().Match(text) is { Success: true } m ? m.Groups["n"].Value : null;

    /// <summary>The build number from the live folder's Game.log, or null (no log, no build line, or it cannot be read).</summary>
    public static string? Read(string liveFolder) => Head(liveFolder) is { } head ? Parse(head) : null;

    private static string? Head(string liveFolder)
    {
        try
        {
            var path = Path.Combine(liveFolder, "Game.log");
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)Math.Min(HeadBytes, stream.Length)];
            var read = stream.Read(buffer, 0, buffer.Length);
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
