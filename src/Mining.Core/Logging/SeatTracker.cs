namespace Mining.Core.Logging;

/// <summary>Which ship the log last named and whether the player is in it: <see cref="ShipPanels.Wanted"/> takes both.</summary>
public sealed record SeatState(string? Ship, bool InSeat);

/// <summary>
/// Follows the player's ship and seat through Game.log, one line at a time, oldest first. Boarding is the crew channel
/// joined, the way out is the channel left, the control token released, or the main menu; a route picked in a ship
/// names it and sits the player in it. The ship stays named when its seat is left: the player is still next to it.
/// </summary>
public sealed class SeatTracker
{
    private string? _ship;
    private bool _inSeat;

    public SeatState State => new(_ship, _inSeat);

    public void Apply(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Contains("Loading screen for Frontend_Main", StringComparison.Ordinal))
        {
            _inSeat = false;
            return;
        }
        if (GameLogShip.Parse(line) is { } own)
        {
            _ship = own.Class;
            _inSeat = !own.Leaving;
        }
        else if (GameLogShip.ParseBoarding(line) is { } crew)
        {
            _ship = crew.Ship;
            _inSeat = crew.Joined;
        }
    }

    public void Reset()
    {
        _ship = null;
        _inSeat = false;
    }
}
