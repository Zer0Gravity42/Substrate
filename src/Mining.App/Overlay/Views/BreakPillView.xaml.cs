using System.Windows;
using System.Windows.Controls;

namespace Mining.App.Overlay.Views;

/// <summary>"CAN BREAK" / "NEEDS MULTIPLE LASER" / "CANNOT BREAK" / "UNSURE" / "CANNOT MINE" beside the game's badge, from the saved rig against the rock.</summary>
public partial class BreakPillView : UserControl
{
    public BreakPillView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Bold();
        FontWeight = FontWeights.Bold;
        Pill.BorderBrush = OverlayPalette.Brush(OverlayPalette.PillRing);
        Pill.Height = HudSizes.PillHeight;
        Pill.CornerRadius = new CornerRadius(HudSizes.PillCornerRadius);
        Pill.BorderThickness = new Thickness(HudSizes.PillRing);
        Pill.Padding = new Thickness(HudSizes.PillPaddingX, 0, HudSizes.PillPaddingX, 0);
        Label.FontSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.RowCapHeight);
        HoldPill.Height = HudSizes.PillHeight;
        HoldPill.Margin = new Thickness(0, 4, 0, 0);
        HoldPill.CornerRadius = new CornerRadius(HudSizes.PillCornerRadius);
        HoldPill.BorderBrush = OverlayPalette.Brush(OverlayPalette.PillRing);
        HoldPill.BorderThickness = new Thickness(HudSizes.PillRing);
        HoldPill.Padding = new Thickness(HudSizes.PillPaddingX, 0, HudSizes.PillPaddingX, 0);
        HoldLabel.FontSize = Label.FontSize;
    }

    /// <summary>Sets the words and the colour: level is "Good", "Bad" or "Unsure".</summary>
    public void Show(string text, string level, string? hold = null)
    {
        Label.Text = text;
        HoldLabel.Text = hold ?? "";
        HoldPill.Visibility = string.IsNullOrEmpty(hold) ? Visibility.Collapsed : Visibility.Visible;
        Pill.Background = OverlayPalette.Brush(level switch
        {
            "Good" => OverlayPalette.Good,
            "Bad" => OverlayPalette.Bad,
            "Multi" => OverlayPalette.Multi,
            _ => OverlayPalette.Unsure,
        });
    }
}
