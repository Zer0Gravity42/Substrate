using System.Windows;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>Where an overlay element goes relative to the game rectangle it annotates.</summary>
public enum Placement
{
    /// <summary>Horizontally centred on the anchor, bottom at the anchor's top (far tags, the SHIP label).</summary>
    CenteredAbove,

    /// <summary><see cref="OverlayMath.Gap"/> right of the anchor, vertically centred on it (close-up notes, the badge pill).</summary>
    RightOfRows,

    /// <summary>Left-aligned with the anchor, <see cref="OverlayMath.Gap"/> below its bottom (the top line).</summary>
    BelowAnchor,
}

/// <summary>
/// Pure placement maths. Every size and offset is in reference pixels (a 2160 px high game UI) and is
/// multiplied by <c>uiScale = frameHeight / 2160</c>, so the overlay matches the game's UI at any
/// resolution; the result is then divided by the monitor's DPI scale for WPF.
/// </summary>
public static class OverlayMath
{
    public const double ReferenceHeight = 2160;

    /// <summary>The gap between an anchor and an element placed beside or below it, in reference pixels.</summary>
    public const double Gap = HudSizes.ColumnGap;

    /// <summary>
    /// Anchor rectangle in game pixels -> device-independent position (top-left) for an element whose
    /// natural size (at scale 1, in reference pixels) is <paramref name="natural"/>, with the layout's
    /// offset and scale applied. Scale is what to apply to the element in device-independent units
    /// (clamped layout scale x uiScale / dpiScale). The layout is clamped first, so the offset limit of
    /// +/-1200 is in reference pixels. A non-positive or non-finite dpiScale or uiScale counts as 1.
    /// </summary>
    public static (double X, double Y, double Scale) Place(PixelRect anchor, ElementLayout layout, double dpiScale, Size natural,
        Placement placement, double uiScale = 1.0)
    {
        var l = (layout ?? new ElementLayout()).Clamped();
        var dpi = Positive(dpiScale);
        var ui = Positive(uiScale);

        var scale = l.Scale * ui;
        var w = natural.Width * scale;
        var h = natural.Height * scale;
        var gap = Gap * ui;

        var (x, y) = placement switch
        {
            Placement.CenteredAbove => (anchor.X + anchor.Width / 2.0 - w / 2, anchor.Y - h),
            Placement.RightOfRows => (anchor.X + anchor.Width + gap, anchor.Y + anchor.Height / 2.0 - h / 2),
            Placement.BelowAnchor => ((double)anchor.X, anchor.Y + anchor.Height + gap),
            _ => throw new ArgumentOutOfRangeException(nameof(placement), placement, null),
        };

        x += l.OffsetX * ui;
        y += l.OffsetY * ui;
        return (x / dpi, y / dpi, scale / dpi);
    }

    /// <summary>
    /// The scale that makes an element as tall as the game text it is based on: <paramref name="textHeight"/> (frame pixels)
    /// over the element's own height <paramref name="natural"/> (reference pixels) at this UI scale, held to
    /// <see cref="ElementLayout.MinScale"/>..<see cref="ElementLayout.MaxScale"/>. Without a measurement, <paramref name="fallback"/>.
    /// </summary>
    public static double SizeFor(double textHeight, double natural, double ui, double fallback)
    {
        if (!double.IsFinite(textHeight) || textHeight <= 0 || !(natural > 0))
            return fallback;
        return Math.Clamp(textHeight / (natural * Positive(ui)), ElementLayout.MinScale, ElementLayout.MaxScale);
    }

    /// <summary>The space left between two stacked row notes, as a share of the note's height.</summary>
    public const double NoteStackGap = 0.08;

    /// <summary>
    /// Where a row note's top goes so it clears the note above it: its own top when it already does, else just
    /// under <paramref name="previousBottom"/>. Row notes sit beside their rows; when the user scales them up a note
    /// is taller than the row spacing, and without this they pile on top of each other (user, 2026-12-04, notes at x3).
    /// </summary>
    public static double ClearOfPrevious(double top, double previousBottom) =>
        double.IsFinite(previousBottom) && top < previousBottom ? previousBottom : top;

    /// <summary>
    /// Where a row note's top goes. Sized from the game's row text (<paramref name="textHeight"/> over 0) it stays centred on its
    /// row: its text is no taller than the game's, so it cannot overlap the next note, and only its padding would. Without a
    /// measurement it clears the note above (<see cref="ClearOfPrevious"/>).
    /// </summary>
    public static double NoteTop(double top, double previousBottom, double textHeight) =>
        double.IsFinite(textHeight) && textHeight > 0 ? top : ClearOfPrevious(top, previousBottom);

    /// <summary>The UI scale of a game frame: its height over the 2160 px reference (1 for a non-positive height).</summary>
    public static double UiScaleFor(int frameHeight) => frameHeight > 0 ? frameHeight / ReferenceHeight : 1.0;

    /// <summary>
    /// The part of a reader rectangle inside the frame (readers can round a pixel past the edge), or
    /// null when nothing is left.
    /// </summary>
    public static PixelRect? ClampToFrame(PixelRect r, int frameWidth, int frameHeight)
    {
        var x0 = Math.Clamp((long)r.X, 0, frameWidth);
        var y0 = Math.Clamp((long)r.Y, 0, frameHeight);
        var x1 = Math.Clamp((long)r.X + r.Width, 0, frameWidth);
        var y1 = Math.Clamp((long)r.Y + r.Height, 0, frameHeight);
        return x1 > x0 && y1 > y0 ? new PixelRect((int)x0, (int)y0, (int)(x1 - x0), (int)(y1 - y0)) : null;
    }

    internal static double Positive(double v) => double.IsFinite(v) && v > 0 ? v : 1.0;
}
