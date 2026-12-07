using System.Text;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>A ship the log names as the player's own: its class ("GAMA_Hyun"), the entity id of that one ship, and whether the player left it.</summary>
public sealed record OwnShip(string Class, string Id, bool Leaving);

/// <summary>
/// The player's own ship from Game.log (the reference method). Only lines that begin with the player acting name it:
/// "Player Selected Quantum Target" and "Player Requested Fuel to Quantum Target" (the ship is the class before its
/// entity id in the navigation part), and "releasing control token for '&lt;ship&gt;'" when the local client lets go of the
/// controls. The navigation notices the server replicates about every ship in range (Local Route Guard) are ignored:
/// they name ships the player never sat in. The entity id tells two ships of one class apart; the class is what
/// decides which panel layouts to look for.
/// </summary>
public static partial class GameLogShip
{
    public static OwnShip? Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Contains("<Player Selected Quantum Target", StringComparison.Ordinal)
            || line.Contains("<Player Requested Fuel to Quantum Target", StringComparison.Ordinal))
        {
            if (Acted().Match(line) is { Success: true } a) return new OwnShip(a.Groups["cls"].Value, a.Groups["id"].Value, false);
        }
        else if (line.Contains("releasing control token for '", StringComparison.Ordinal)
                 && line.Contains("Local client node", StringComparison.Ordinal))
        {
            if (Released().Match(line) is { Success: true } r) return new OwnShip(r.Groups["cls"].Value, r.Groups["id"].Value, true);
        }
        return null;
    }

    /// <summary>The Gatac Hyun (a class that says Hyun).</summary>
    public static bool IsHyun(string? shipClass) => shipClass?.Contains("Hyun", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Whether the HUD is the Hyun's: the ship the log last named as the player's own when it named one, else the Loadout page's ship.</summary>
    public static bool HyunHud(string? loggedClass, bool loadoutIsGatac) => loggedClass is null ? loadoutIsGatac : IsHyun(loggedClass);

    [GeneratedRegex(@"\| (?<cls>[A-Za-z][A-Za-z0-9_]*?)_(?<id>\d{6,})\[\d+\]\|CSCItemNavigation::")]
    private static partial Regex Acted();

    [GeneratedRegex(@"releasing control token for '(?<cls>[A-Za-z][A-Za-z0-9_]*?)_(?<id>\d{6,})'")]
    private static partial Regex Released();
}

/// <summary>
/// Reads Game.log from where it last stopped and gives the newest ship the player acted in (see <see cref="GameLogShip"/>).
/// The first look goes back <see cref="FirstLook"/> bytes. Never throws: a missing or locked log is no ship.
/// </summary>
public sealed class GameLogShipWatcher
{
    public const long FirstLook = 2 * 1024 * 1024;
    private const long MaxRead = 4 * 1024 * 1024;

    private readonly Lock _gate = new();
    private long _offset = -1;

    /// <summary>The newest ship the player acted in since the last poll, or null when there is none (or the file cannot be read).</summary>
    public OwnShip? Poll(string liveFolder)
    {
        try
        {
            var path = Path.Combine(liveFolder, "Game.log");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            lock (_gate)
            {
                var length = stream.Length;
                var skipFirstLine = false;
                if (_offset < 0 || length < _offset)
                {
                    _offset = Math.Max(0, length - FirstLook);
                    skipFirstLine = _offset > 0;
                }
                if (length - _offset > MaxRead)
                {
                    _offset = length - MaxRead;
                    skipFirstLine = true;
                }
                if (length <= _offset) return null;

                var buffer = new byte[length - _offset];
                stream.Position = _offset;
                var read = stream.Read(buffer, 0, buffer.Length);
                var end = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                if (end < 0) return null; // no whole line yet
                _offset += end + 1;

                OwnShip? newest = null;
                var first = true;
                foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
                {
                    if (first && skipFirstLine) { first = false; continue; }
                    first = false;
                    if (GameLogShip.Parse(line) is { } ship) newest = ship;
                }
                return newest;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
