namespace Mining.App.Views;

/// <summary>A ship's top-down line art in a 1000 x 560 box (nose on the left) and where each head seat's marker sits on it.</summary>
/// <param name="Body">The hull and its attached parts (filled, with the accent outline).</param>
/// <param name="Detail">Panel lines and inner shapes (thin lines).</param>
/// <param name="Accent">Thruster glows and other small lit parts (filled).</param>
/// <param name="Seats">One marker place per head seat of the ship, in the gear table's seat order.</param>
internal sealed record ShipOutline(string Body, string Detail, string Accent, IReadOnlyList<(double X, double Y)> Seats)
{
    /// <summary>The hull's shapes one by one, back to front, so a shape drawn later covers the lines of the ones under it.</summary>
    public IReadOnlyList<string> BodyShapes { get; } = System.Text.RegularExpressions.Regex.Split(Body, @"(?<=Z)\s+(?=M)");
}

/// <summary>
/// The outlines the ship editor draws. A ship the table knows but this class does not draw gets no outline (the editor still
/// lists its heads and parts). The Hyūn's outline is traced from one in-flight picture: the nose end and the mining arm's place
/// are best guesses.
/// </summary>
internal static partial class ShipArt
{
    private static readonly ShipOutline Prospector = new(prospector_Body, prospector_Detail, prospector_Accent, [(75, 281)]);

    // With the nose on the left the ship's left (port) side is the bottom of the picture: Head 1 is Left, Head 2 Right, Head 3 Middle.
    private static readonly ShipOutline Mole = new(mole_Body, mole_Detail, mole_Accent, [(372, 454), (372, 107), (215, 281)]);

    private static readonly ShipOutline Golem = new(golem_Body, golem_Detail, golem_Accent, [(24, 281)]);

    private static readonly ShipOutline Hyun = new(hyun_Body, hyun_Detail, hyun_Accent, [(140, 280)]);

    /// <summary>The outline for a gear-table ship name such as "Argo MOLE", or null when there is none.</summary>
    public static ShipOutline? For(string? shipName)
    {
        var name = (shipName ?? "").ToLowerInvariant();
        if (name.Contains("prospector", StringComparison.Ordinal)) return Prospector;
        if (name.Contains("mole", StringComparison.Ordinal)) return Mole;
        if (name.Contains("golem", StringComparison.Ordinal)) return Golem;
        if (name.Contains("gatac", StringComparison.Ordinal) || name.Contains("hy", StringComparison.Ordinal) && name.EndsWith('n')) return Hyun;
        return null;
    }
}
