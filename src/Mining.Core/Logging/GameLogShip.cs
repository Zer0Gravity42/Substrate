using System.Text;
using System.Text.RegularExpressions;

namespace Mining.Core.Logging;

/// <summary>A ship the log names as the player's own: its class ("GAMA_Hyun"), the entity id of that one ship, and whether the player left it.</summary>
public sealed record OwnShip(string Class, string Id, bool Leaving);

/// <summary>A ship's crew channel joined or left: the ship as its channel names it ("Argo MOLE"), and which.</summary>
public sealed record Boarding(string Ship, bool Joined);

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

    /// <summary>
    /// A ship's crew channel joined (boarding) or left, from the notification line that adds it:
    /// <c>Added notification "You have joined channel 'Argo MOLE : Handle'.</c> Only a channel named "ship : owner" is a ship's.
    /// The fade-out and queue-dump lines repeat old notifications and are not events.
    /// </summary>
    public static Boarding? ParseBoarding(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        const string joined = "Added notification \"You have joined channel '";
        const string left = "Added notification \"You have left the channel '";
        var isJoin = line.IndexOf(joined, StringComparison.Ordinal);
        var isLeft = line.IndexOf(left, StringComparison.Ordinal);
        if (isJoin < 0 && isLeft < 0) return null;
        var start = isJoin >= 0 ? isJoin + joined.Length : isLeft + left.Length;
        // the channel ends where the sentence does, so a quote in a ship's name is part of it
        var end = line.IndexOf("'.", start, StringComparison.Ordinal);
        if (end < 0) end = line.IndexOf('\'', start);
        if (end < 0) end = line.Length;
        var channel = line.AsSpan(start, end - start);
        var colon = channel.IndexOf(" : ", StringComparison.Ordinal);
        if (colon <= 0) return null;
        return new Boarding(channel[..colon].ToString(), isJoin >= 0);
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
/// Reads Game.log from where it last stopped and gives the newest ship the player acted in (see <see cref="GameLogShip"/>),
/// and keeps the ship and seat the whole log gives (see <see cref="SeatTracker"/>).
/// The first look goes back <see cref="FirstLook"/> bytes, so a player who starts the app long after boarding still gets the
/// right seat. A shorter or newer file is a new game and the seat is forgotten. Never throws: a missing or locked log is no ship.
/// </summary>
public sealed class GameLogShipWatcher
{
    public const long FirstLook = 64 * 1024 * 1024;
    private const int Chunk = 4 * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly SeatTracker _seat = new();
    private long _offset = -1;
    private DateTime _created;

    /// <summary>The ship and seat the log has given so far.</summary>
    public SeatState Seat
    {
        get { lock (_gate) return _seat.State; }
    }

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
                var created = File.GetCreationTimeUtc(path);
                var skipFirstLine = false;
                if (_offset < 0 || length < _offset || created != _created)
                {
                    _seat.Reset();
                    _offset = Math.Max(0, length - FirstLook);
                    skipFirstLine = _offset > 0;
                    _created = created;
                }

                OwnShip? newest = null;
                var buffer = new byte[Chunk];
                while (_offset < length)
                {
                    stream.Position = _offset;
                    var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - _offset));
                    if (read <= 0) break;
                    var end = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                    if (end < 0) break; // no whole line yet
                    _offset += end + 1;

                    var first = true;
                    foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
                    {
                        if (first && skipFirstLine) { first = false; continue; }
                        first = false;
                        _seat.Apply(line);
                        if (GameLogShip.Parse(line) is { } ship) newest = ship;
                    }
                    skipFirstLine = false;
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
