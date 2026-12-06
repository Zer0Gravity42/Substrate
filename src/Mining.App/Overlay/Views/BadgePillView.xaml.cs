using System.Windows;
using System.Windows.Controls;

namespace Mining.App.Overlay.Views;

/// <summary>"CANNOT MINE" beside the game's badge when it reads Impossible (nothing is drawn for Easy).</summary>
public partial class BadgePillView : UserControl
{
    public BadgePillView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Bold();
        FontWeight = FontWeights.Bold;
        Pill.Background = OverlayPalette.Brush(OverlayPalette.Bad);
        Pill.BorderBrush = OverlayPalette.Brush(OverlayPalette.PillRing);
        Pill.Height = HudSizes.PillHeight;
        Pill.CornerRadius = new CornerRadius(HudSizes.PillCornerRadius);
        Pill.BorderThickness = new Thickness(HudSizes.PillRing);
        Pill.Padding = new Thickness(HudSizes.PillPaddingX, 0, HudSizes.PillPaddingX, 0);
        Label.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.RowCapHeight);
    }
}
