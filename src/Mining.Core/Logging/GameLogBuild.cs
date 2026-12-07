using System.Text;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>
/// The game's build number from the head of Game.log ("Build(10456789)"). Only the first <see cref="HeadBytes"/> are read and
/// only the digits inside "Build(...)" are kept; nothing else of the log is taken. Never throws.
/// </summary>
public static partial class GameLogBuild
{
    public const int HeadBytes = 64 * 1024;

    [GeneratedRegex(@"\bBuild\((?<n>\d{4,12})\)")]
    private static partial Regex BuildNumber();

    /// <summary>The build number in <paramref name="text"/>, or null when there is none.</summary>
    public static string? Parse(string text) =>
        text is not null && BuildNumber().Match(text) is { Success: true } m ? m.Groups["n"].Value : null;

    /// <summary>The build number from the live folder's Game.log, or null (no log, no build line, or it cannot be read).</summary>
    public static string? Read(string liveFolder)
    {
        try
        {
            var path = Path.Combine(liveFolder, "Game.log");
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)Math.Min(HeadBytes, stream.Length)];
            var read = stream.Read(buffer, 0, buffer.Length);
            return Parse(Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
