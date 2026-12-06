using System.Windows;
using System.Windows.Media;

namespace Mining.App.Overlay;

/// <summary>
/// Every overlay size, in reference pixels: measured at 2160 from the game HUD (native 4K fixtures),
/// so the overlay matches the game text it sits beside. The overlay multiplies them by
/// frameHeight / 2160 and by the user's per-element scale (0.75-2x).
/// Text is sized by cap height, not font size, so Blender Pro, Bahnschrift and Segoe UI all come out
/// the same height (see <see cref="FontSizeForCap"/>).
/// </summary>
public static class HudSizes
{
    // ---- far-scan tag: the game's own tag (capture-20261203-044353, "21,500") is 21 px tall, digits 11 px.

    /// <summary>Height of the far tag box (and SHIP, SALVAGE, Reading…): the game's tag height.</summary>
    public const double TagHeight = 21;

    /// <summary>Cap height of the tag text: the game tag's digit height.</summary>
    public const double TagCapHeight = 11;

    public const double TagPaddingX = 11;
    public const double TagCornerRadius = 2.7;
    public const double TagIconWidth = 8.2;
    public const double TagIconHeight = 10.2;
    public const double TagIconGap = 8;

    /// <summary>The ore icon on a resource tag (square; the crystal fills its width, so it is drawn a little past the pentagon's box).</summary>

    public const double TagOreIcon = 14;

    /// <summary>The optional raw read text after the tag text.</summary>
    public const double TagRawCapHeight = 0.8 * TagCapHeight;

    public const double TagRawGap = 7;

    /// <summary>Gap between the game's text and an element beside or below it: one row cap height.</summary>
    public const double ColumnGap = 10;

    // ---- close-up panel: composition-row digits on snip-030422 are 10 px high (rows 18.5 px apart).

    /// <summary>Cap height of the game's composition-row text: SCU figures, the top line, the pill text.</summary>
    public const double RowCapHeight = 10;

    /// <summary>The small "SCU" unit after a figure.</summary>
    public const double UnitCapHeight = 0.8 * RowCapHeight;

    /// <summary>The faint sell value: smaller than the row text, never below 0.8x of it.</summary>
    public const double ValueCapHeight = 0.85 * RowCapHeight;

    public const double UnitGap = 4;
    public const double ValueGap = 12;

    /// <summary>The thin rule above the top line, in the ship HUD colour.</summary>
    public const double TopRule = 1.9;

    public static readonly Thickness TopPadding = new(3, 5, 13, 0);

    public const double PillHeight = 23;
    public const double PillCornerRadius = 11.5;
    public const double PillRing = 1.6;
    public const double PillPaddingX = 13;

    /// <summary>The quality highlight's gold ends and corner radius.</summary>
    public const double HighlightEdge = 2.2;

    public const double HighlightCornerRadius = 8;

    /// <summary>Used when a font does not report its cap height.</summary>
    public const double DefaultCapRatio = 0.7;

    /// <summary>The font size whose capital letters are <paramref name="capHeight"/> high in this family and weight.</summary>
    public static double FontSizeForCap(FontFamily family, FontWeight weight, double capHeight)
    {
        double ratio;
        try
        {
            ratio = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal).CapsHeight;
        }
        catch (Exception)
        {
            ratio = DefaultCapRatio;
        }
        if (!double.IsFinite(ratio) || ratio < 0.3 || ratio > 1.0)
            ratio = DefaultCapRatio;
        return capHeight / ratio;
    }
}
