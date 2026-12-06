using System.Windows;
using System.Windows.Controls;

namespace Mining.App.Overlay.Views;

/// <summary>
/// "Can't read clearly" (or "Reading…") beside a scan panel the overlay does not annotate: the grey of the
/// far-scan notes, the pill size of the CANNOT MINE pill, in the panel's Bold row text.
/// </summary>
public partial class PanelNoteView : UserControl
{
    public PanelNoteView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Bold();
        FontWeight = FontWeights.Bold;
        Pill.Background = OverlayPalette.Brush(OverlayPalette.Grey);
        Pill.Height = HudSizes.PillHeight;
        Pill.CornerRadius = new CornerRadius(HudSizes.PillCornerRadius);
        Pill.Padding = new Thickness(HudSizes.PillPaddingX, 0, HudSizes.PillPaddingX, 0);
        Label.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.RowCapHeight);
    }

    public void Show(string text) => Label.Text = text ?? "";
}
