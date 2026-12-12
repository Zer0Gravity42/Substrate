namespace Mining.Core.Logging;

/// <summary>
/// Whether a rock panel is worth looking for (the reference's panelsWanted): everywhere but in the seat of a ship the log
/// names that cannot mine. A full panel look with nothing on screen costs a search of the whole viewport, for nothing in
/// a scout or a hauler. With no ship named, or the player out of the seat (the log may not name the next ship yet), the
/// panel is looked for. Pings are not affected: they are read on every tick whatever the ship.
/// </summary>
public static class ShipPanels
{
    private static readonly string[] Miners = ["prospector", "mole", "golem", "hyun", "roc", "arrastra", "orion"];

    /// <param name="shipClass">The class the log names as the player's own ("ARGO_MOLE"), or null.</param>
    /// <param name="inSeat">The player has not let go of that ship's controls.</param>
    public static bool Wanted(string? shipClass, bool inSeat)
    {
        if (string.IsNullOrEmpty(shipClass) || !inSeat) return true;
        return Miners.Any(m => shipClass.Contains(m, StringComparison.OrdinalIgnoreCase));
    }
}
