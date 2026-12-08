using Mining.Core.Reading;

namespace Mining.Core.Config;

/// <summary>
/// Where the overlay draws the close-up scan panel group for one read (<c>PanelGeometry</c>), in frame pixels of a
/// <see cref="FrameWidth"/> x <see cref="FrameHeight"/> frame: the panel's bounds (the grey pill), the first
/// composition row (from the left-most row edge to the right-most, i.e. to the game's number column; row i
/// is it moved down by i x <see cref="RowPitch"/>), and the difficulty badge (null = not read). Never saved.
/// <see cref="PitchGuessed"/>: taken from a one-row panel, so the pitch is an estimate from the row height.
/// <see cref="BadgeGuessed"/>: no badge was read, so <see cref="Badge"/> is where the game draws it in a panel this size.
/// </summary>
public sealed record PanelPin(PixelRect Bounds, PixelRect? FirstRow, int RowPitch, PixelRect? Badge, int FrameWidth, int FrameHeight,
    bool PitchGuessed = false, bool BadgeGuessed = false)
{
    /// <summary>Real rectangles, a row and a positive pitch, a frame size.</summary>
    public bool IsUsable =>
        Real(Bounds) && FirstRow is { } row && Real(row) && RowPitch > 0
        && (Badge is not { } badge || Real(badge)) && FrameWidth > 0 && FrameHeight > 0;

    /// <summary>Row <paramref name="index"/>: the first row moved down by index x pitch (null without a first row).</summary>
    public PixelRect? Row(int index) =>
        FirstRow is { } row ? row with { Y = (int)Math.Clamp(row.Y + (long)index * RowPitch, int.MinValue, int.MaxValue) } : null;

    private static bool Real(PixelRect r) => r.Width > 0 && r.Height > 0;
}
