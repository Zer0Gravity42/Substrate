namespace Mining.Core.Loadout;

/// <summary>The short names of head seats on the Loadout and Scan pages.</summary>
public static class SeatNames
{
    private static readonly string[] Two = ["Left", "Right"];
    private static readonly string[] Three = ["Left", "Right", "Middle"];

    /// <summary>A ship with two or three numbered head seats names them by where they are: Left and Right, or Left, Right and Middle.</summary>
    public static string Label(string name, int seatCount, int index) =>
        seatCount is 2 or 3 && name.StartsWith("Head ", StringComparison.OrdinalIgnoreCase) && name[5..].All(char.IsDigit)
            ? (seatCount == 2 ? Two : Three)[index]
            : name;

    /// <summary>The index of the middle seat of a three-seat ship (the third, as the seats are listed), or null when there is none.</summary>
    public static int? Middle(int seatCount) => seatCount == 3 ? Array.IndexOf(Three, "Middle") : null;
}
