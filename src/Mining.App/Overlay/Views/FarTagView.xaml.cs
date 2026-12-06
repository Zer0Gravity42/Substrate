using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mining.App.Overlay.Views;

/// <summary>
/// The far-scan tag drawn above the game's number tag: box colour by kind (a resource takes the ship HUD
/// colour sampled from the game's own tag, see <see cref="FarTagStyle.For"/>), text always white, in the
/// Medium weight. Optionally the raw read text, smaller.
/// </summary>
public partial class FarTagView : UserControl
{
    public FarTagView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Medium();
        FontWeight = FontWeights.Medium;
        Box.Height = HudSizes.TagHeight;
        Box.Padding = new Thickness(HudSizes.TagPaddingX, 0, HudSizes.TagPaddingX, 0);
        Box.CornerRadius = new CornerRadius(HudSizes.TagCornerRadius);
        Icon.Width = HudSizes.TagIconWidth;
        Icon.Height = HudSizes.TagIconHeight;
        Icon.Margin = new Thickness(0, 0, HudSizes.TagIconGap, 0);
        OreChip.Margin = new Thickness(0, 0, HudSizes.TagIconGap - 4, 0); // the crystal is wider than the pentagon: a smaller gap keeps the tag near its usual width
        Ore.Width = Ore.Height = HudSizes.TagOreIcon;
        Label.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.TagCapHeight);
        Raw.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.TagRawCapHeight);
        Raw.Margin = new Thickness(HudSizes.TagRawGap, 0, 0, 0);
    }

    public void Show(FarTagStyle style, string? raw)
    {
        ArgumentNullException.ThrowIfNull(style);
        Box.Background = OverlayPalette.Brush(style.Box);
        Icon.Fill = OverlayPalette.Brush(style.Icon);
        Icon.Visibility = style.OreIcon ? Visibility.Collapsed : Visibility.Visible;
        OreChip.Visibility = style.OreIcon ? Visibility.Visible : Visibility.Collapsed;
        Ore.Foreground = OverlayPalette.Brush(style.Icon);
        Label.Text = style.Text;
        Raw.Text = raw ?? "";
        Raw.Visibility = string.IsNullOrEmpty(raw) ? Visibility.Collapsed : Visibility.Visible;
    }
}
