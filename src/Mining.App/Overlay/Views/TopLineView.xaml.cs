using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Mining.App.Overlay.Views;

/// <summary>The top-resource line under the game's panel, in the game's own panel language (caps, Bold), under a thin rule in the ship HUD colour.</summary>
public partial class TopLineView : UserControl
{
    public TopLineView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Bold();
        FontWeight = FontWeights.Bold;
        Rule.BorderThickness = new Thickness(0, HudSizes.TopRule, 0, 0);
        Rule.Padding = HudSizes.TopPadding;
        Line.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.RowCapHeight);
    }

    /// <param name="hud">The rule colour: the sampled ship HUD colour, as the far tags use (opaque).</param>
    public void Show(string ore, string scu, string quality, Color hud)
    {
        Rule.BorderBrush = OverlayPalette.Brush(hud);
        Line.Inlines.Clear();
        Line.Inlines.Add(new Run("TOP: ") { Foreground = OverlayPalette.Brush(OverlayPalette.PanelText) });
        Line.Inlines.Add(new Run(ore) { Foreground = Brushes.White });
        Line.Inlines.Add(Gap());
        Line.Inlines.Add(new Run(scu) { Foreground = OverlayPalette.Brush(OverlayPalette.Lilac) });
        Line.Inlines.Add(Gap());
        Line.Inlines.Add(new Run(quality) { Foreground = OverlayPalette.Brush(OverlayPalette.Lilac) });
    }

    private static InlineUIContainer Gap() => new(new Border { Width = HudSizes.UnitGap * 2 }) { BaselineAlignment = BaselineAlignment.Baseline };
}
