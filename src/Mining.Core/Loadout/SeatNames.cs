namespace Mining.Core.Loadout;

/// <summary>The short names of head seats on the Loadout and Scan pages.</summary>
public static class SeatNames
{
    /// <summary>A ship with two or three numbered head seats names them by where they are: Left and Right, or Left, Right and Middle.</summary>
    public static string Label(string name, int seatCount, int index) =>
        seatCount is 2 or 3 && name.StartsWith("Head ", StringComparison.OrdinalIgnoreCase) && name[5..].All(char.IsDigit)
            ? (seatCount == 2 ? new[] { "Left", "Right" } : new[] { "Left", "Right", "Middle" })[index]
            : name;
}
