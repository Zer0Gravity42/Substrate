namespace Mining.App.Overlay;

/// <summary>
/// How big each overlay element is drawn and how far it is nudged. Nothing is saved or adjustable. Each element is as tall as
/// the game text it is placed from (owner, 2026-12-08: "auto size should be about the same size as the text its basing its
/// position off of"): the panel's notes, top line and break pill follow the rows' text, the far tag follows the game's tag.
/// Without a measurement they use the owner's own tuned layout (DISPLAY1, 3840x2160, pilot seat, 2026-12-07), which also gives
/// the nudges and the top line's smaller size next to the notes.
/// </summary>
public static class OverlayDefaults
{
    /// <summary>Space between the game's panel and the row notes, in heights of the game's row text.</summary>
    public const double NoteGap = 1.5;

    /// <summary>The owner's tuned size and nudge for <paramref name="element"/>.</summary>
    public static ElementLayout For(string element) => element switch
    {
        // Nudge was (-6, 39): 39 put each note a row low and -6 left almost no space after the panel (owner, 2026-12-08).
        OverlayElements.CloseNotes => new ElementLayout(1.464, 10, 0),
        OverlayElements.TopLine => new ElementLayout(1.331, -19, 54),
        OverlayElements.BreakPill => new ElementLayout(1.464, -5, 28),
        // Under the TOP line: moved up from the badge spot (28) so the two pills clear the LOCK / TARG / AUTO row (owner, 2026-12-13).
        OverlayElements.BreakPillUnderTop => new ElementLayout(1.464, -5, -4),
        OverlayElements.FarTag => new ElementLayout(1.0, -2, -3),
        _ => throw new ArgumentOutOfRangeException(nameof(element), element, null),
    };

    /// <summary>
    /// The element's size from the game text it is based on (<paramref name="textHeight"/> frame pixels, 0 when unknown) at this
    /// UI scale, with its tuned nudge. The top line keeps its tuned size next to the notes.
    /// </summary>
    public static ElementLayout Sized(string element, double textHeight, double ui)
    {
        var tuned = For(element);
        if (!double.IsFinite(textHeight) || textHeight <= 0)
            return tuned;
        var (natural, share) = element switch
        {
            OverlayElements.FarTag => (HudSizes.TagHeight, 1.0),
            OverlayElements.TopLine => (HudSizes.RowCapHeight, tuned.Scale / For(OverlayElements.CloseNotes).Scale),
            _ => (HudSizes.RowCapHeight, 1.0),
        };
        var sized = tuned with { Scale = OverlayMath.SizeFor(textHeight, natural, ui, tuned.Scale) * share };
        // The notes start NoteGap row-text heights right of the panel's last column, whatever the seat or resolution.
        return element == OverlayElements.CloseNotes
            ? sized with { OffsetX = (int)Math.Round(NoteGap * textHeight / OverlayMath.Positive(ui) - OverlayMath.Gap, MidpointRounding.AwayFromZero) }
            : sized;
    }
}
