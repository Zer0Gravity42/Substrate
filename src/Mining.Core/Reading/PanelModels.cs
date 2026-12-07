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

    /// <summary>The seat whose label column found the panel (a layout letter), or the NUL character when the reader names none.</summary>
    public char Seat { get; init; }

    /// <summary>The label column's size in pixels per unit (0 when unknown).</summary>
    public double LabelScale { get; init; }

    /// <summary>The size was pinned by fixed words further down.</summary>
    public bool Pinned { get; init; }

    /// <summary>Mass, resistance and instability as the numeral shapes saw them in this one look, for settling over several looks; null from readers without likeness.</summary>
    public IReadOnlyList<PanelFigureLook>? Figures { get; init; }
}

/// <summary>IsValid with a null Reason, or invalid with a human-readable Reason.</summary>
public sealed record PanelValidation(bool IsValid, string? Reason);

/// <summary>One figure as the numeral shapes saw it in one look: the text, each numeral's likeness to 0..9, and whether every glyph was placed in the figure's format.</summary>
public sealed record PanelFigureLook(string Text, IReadOnlyList<float[]> Likeness, bool Placed);
