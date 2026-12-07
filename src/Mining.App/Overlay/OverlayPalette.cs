using System.Windows.Media;
using Mining.Core.Overlay;

namespace Mining.App.Overlay;

/// <summary>
/// The overlay's colours, from the approved mock-up. Flat fills only: no glow, no gradient.
/// A resource's far tag takes the ship HUD colour sampled from the game (Task 19, see
/// Mining.Reader.Hud.HudColourTracker); without one, the measured Argo orange.
/// </summary>
public static class OverlayPalette
{
    /// <summary>The Gatac Hyun HUD, rgba(92,92,220,.5): the Task 16 tag placeholder, now one known ship colour.</summary>
    public static readonly Color ShipHud = Rgba(92, 92, 220, .5);

    /// <summary>The solid indigo accent (the edit-mode DONE box). The top line's rule takes the sampled HUD colour.</summary>
    public static readonly Color ShipHudSolid = Color.FromRgb(0x8B, 0x81, 0xED);

    /// <summary>Target red, rgba(215,38,61,.64): Target and ComplexTarget tags.</summary>
    public static readonly Color Target = Rgba(215, 38, 61, .64);

    public static readonly Color TargetIcon = Color.FromRgb(0xFF, 0xB3, 0xBC);

    /// <summary>Far-scan grey, rgba(128,134,146,.5): reading, no match, salvage, ship.</summary>
    public static readonly Color Grey = Rgba(128, 134, 146, .5);

    public static readonly Color GreyIcon = Color.FromRgb(0xC3, 0xC8, 0xD0);

    /// <summary>The game's light blue-white panel text.</summary>
    public static readonly Color PanelText = Color.FromRgb(0xDC, 0xEE, 0xFF);

    /// <summary>Lilac, like the game's number column: SCU figures.</summary>
    public static readonly Color Lilac = Color.FromRgb(0xA9, 0xA3, 0xF7);

    public static readonly Color Gold = Color.FromRgb(0xF2, 0xB2, 0x3A);

    /// <summary>The quality highlight's wash, rgba(242,178,58,.17).</summary>
    public static readonly Color GoldWash = Rgba(242, 178, 58, .17);

    /// <summary>Muted red of the CANNOT MINE pill, rgba(176,52,72,.84).</summary>
    public static readonly Color Bad = Rgba(176, 52, 72, .84);

    /// <summary>Muted green of a CAN BREAK pill.</summary>
    public static readonly Color Good = Rgba(44, 132, 86, .84);

    /// <summary>Muted orange of a NEEDS MULTIPLE LASER pill (more than one head is needed).</summary>
    public static readonly Color Multi = Rgba(190, 104, 40, .86);

    /// <summary>Muted amber of an UNSURE pill (the two break models disagree).</summary>
    public static readonly Color Unsure = Rgba(176, 124, 36, .84);

    /// <summary>The pill's thin inner ring, rgba(169,163,247,.55).</summary>
    public static readonly Color PillRing = Rgba(169, 163, 247, .55);

    /// <summary>
    /// The rarity colours of the app's default theme (Graphite Gold): the ore icon on the far tag takes one.
    /// </summary>
    public static Color Rarity(Mining.Core.Ores.Rarity rarity) => rarity switch
    {
        Mining.Core.Ores.Rarity.Legendary => Color.FromRgb(0xFF, 0x8A, 0x1F),
        Mining.Core.Ores.Rarity.Epic => Color.FromRgb(0xB4, 0x7C, 0xFF),
        Mining.Core.Ores.Rarity.Rare => Color.FromRgb(0x4D, 0xA0, 0xFF),
        Mining.Core.Ores.Rarity.Uncommon => Color.FromRgb(0x7B, 0xC7, 0x4D),
        _ => Color.FromRgb(0xE8, 0xE8, 0xE8),
    };

    /// <summary>The far-tag box for an opaque HUD colour (the HUD's own colour, as the sampler recovers it): that colour at 50 %.</summary>
    public static Color HudBox(Color hud) => Rgba(hud.R, hud.G, hud.B, .5);

    /// <summary>The far-tag icon for a HUD colour: solid, 40 % of the way to white.</summary>
    public static Color HudIcon(Color hud) => Color.FromRgb(Lighten(hud.R), Lighten(hud.G), Lighten(hud.B));

    /// <summary>The HUD colour before any sample: <see cref="Mining.Reader.Hud.KnownShipColours.Default"/> (Argo orange).</summary>
    public static Color DefaultHud => ToColor(Mining.Reader.Hud.KnownShipColours.Default);

    public static Color ToColor(Mining.Reader.Hud.Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    private static byte Lighten(byte v) => (byte)Math.Round(v + (255 - v) * 0.4);

    public static Color Rgba(byte r, byte g, byte b, double a) =>
        Color.FromArgb((byte)Math.Round(a * 255, MidpointRounding.AwayFromZero), r, g, b);

    public static SolidColorBrush Brush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}

/// <summary>How a far-scan tag looks: box and icon colour, and its text (always drawn white).</summary>
public sealed record FarTagStyle(Color Box, Color Icon, string Text, bool OreIcon = false)
{
    /// <summary>
    /// Null for <see cref="TagKind.None"/> (nothing is drawn). <see cref="TagKind.Unsure"/> is the grey
    /// "Reading…": a tag was found but its number is not read yet, so there is always something there.
    /// <paramref name="hud"/> is the opaque ship HUD
    /// colour (sampled, else last, else by ship label, else default); only Resource and Complex tags use it.
    /// Null = the default (Argo orange).
    /// </summary>
    public static FarTagStyle? For(TagView tag, Color? hud = null, bool rarityColour = false)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var ship = hud ?? OverlayPalette.DefaultHud;
        return tag.Kind switch
        {
            TagKind.Resource or TagKind.Complex => new(OverlayPalette.HudBox(ship), IconColour(tag, OverlayPalette.HudIcon(ship), rarityColour), tag.Text, true),
            TagKind.Target or TagKind.ComplexTarget => new(OverlayPalette.Target, IconColour(tag, OverlayPalette.TargetIcon, rarityColour), tag.Text, true),
            TagKind.Unsure => new(OverlayPalette.Grey, OverlayPalette.GreyIcon, "Reading…"),
            TagKind.NoMatch => new(OverlayPalette.Grey, OverlayPalette.GreyIcon, "No match"),
            TagKind.Salvage => new(OverlayPalette.Grey, OverlayPalette.GreyIcon, tag.Text.Length > 0 ? tag.Text.ToUpperInvariant() : "SALVAGE"),
            TagKind.Ship => new(OverlayPalette.Grey, OverlayPalette.GreyIcon, "SHIP"),
            _ => null,
        };
    }

    /// <summary>
    /// The ore icon's colour: the ore's rarity colour when asked for and the tag names a known ore (a "Complex" tag names
    /// none), else <paramref name="plain"/>.
    /// </summary>
    private static Color IconColour(TagView tag, Color plain, bool rarityColour) =>
        rarityColour && Mining.Core.Ores.OreCatalog.Default.Find(tag.Text) is { } ore ? OverlayPalette.Rarity(ore.Rarity) : plain;
}
