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
    /// <summary>The owner's tuned size and nudge for <paramref name="element"/>.</summary>
    public static ElementLayout For(string element) => element switch
    {
        OverlayElements.CloseNotes => new ElementLayout(1.464, -6, 0), // was 39, which put each note a row low (owner, 2026-12-08)
        OverlayElements.TopLine => new ElementLayout(1.331, -19, 54),
        OverlayElements.BreakPill => new ElementLayout(1.464, -5, 28),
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
        return tuned with { Scale = OverlayMath.SizeFor(textHeight, natural, ui, tuned.Scale) * share };
    }
}
