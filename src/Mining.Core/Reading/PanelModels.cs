namespace Mining.Core.Reading;

/// <summary>
/// The difficulty badge on the close-up scan panel. Medium (read from the badge text) raises no alert, like Other;
/// only Impossible means "cannot mine". New values are appended so the existing ones keep their numbers.
/// </summary>
public enum Badge { Unknown, Easy, Impossible, Other, Medium }

/// <summary>One composition line of the panel. OreText is as printed, e.g. "BEXALITE (RAW)".</summary>
public sealed record CompositionRow(double Percent, string OreText, int Quality, PixelRect Bounds);

/// <summary>Everything read from the close-up scan panel of one rock.</summary>
public sealed record PanelReading(PixelRect Bounds, double? MassKg, double? ResistancePct, double? Instability,
    Badge Badge, PixelRect BadgeBounds, double? TotalScu, IReadOnlyList<CompositionRow> Rows, double MinConfidence)
{
    /// <summary>
    /// The panel was found by its label column, so <see cref="Bounds"/> moves with the game's panel to within a pixel or two
    /// (the overlay follows its drift with it). False for readers whose boxes wander with the backdrop.
    /// </summary>
    public bool Anchored { get; init; }
}

/// <summary>IsValid with a null Reason, or invalid with a human-readable Reason.</summary>
public sealed record PanelValidation(bool IsValid, string? Reason);
