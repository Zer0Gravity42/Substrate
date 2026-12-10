using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Mining.App.Overlay.Views;

/// <summary>
/// The note beside one composition row: "5.69 SCU ≈ 163K AUEC", the figure as tall as the game's row
/// text (<see cref="HudSizes"/>). A row at or over its quality threshold turns gold and says HIGH QUALITY after
/// its value; the Inert row is dimmed to half and has no value. The value is faint (40 %) and plain.
/// </summary>
public partial class CloseNotesView : UserControl
{
    public const string HighQualityText = "HIGH QUALITY";

    private readonly double _figureSize;
    private readonly double _unitSize;
    private readonly double _valueSize;

    public CloseNotesView()
    {
        InitializeComponent();
        FontFamily = FontLoader.Bold();
        FontWeight = FontWeights.Bold;
        _figureSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.RowCapHeight);
        _unitSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.UnitCapHeight);
        _valueSize = HudSizes.FontSizeForCap(FontFamily, FontWeight, HudSizes.ValueCapHeight);
        Line.FontSize = _figureSize;
    }

    public void Show(string scu, string? value, bool inert, bool hit)
    {
        var colour = hit ? OverlayPalette.Gold : OverlayPalette.Lilac;
        Line.Inlines.Clear();
        Line.Inlines.Add(new Run(scu) { FontSize = _figureSize, Foreground = OverlayPalette.Brush(colour) });
        Line.Inlines.Add(Gap(HudSizes.UnitGap));
        Line.Inlines.Add(new Run("SCU") { FontSize = _unitSize, Foreground = OverlayPalette.Brush(WithAlpha(colour, hit ? .85 : .6)) });
        if (!inert && !string.IsNullOrEmpty(value))
        {
            Line.Inlines.Add(Gap(HudSizes.ValueGap));
            Line.Inlines.Add(new Run(value) { FontSize = _valueSize, Foreground = OverlayPalette.Brush(WithAlpha(OverlayPalette.PanelText, .4)) });
        }
        if (hit && !inert)
        {
            Line.Inlines.Add(Gap(HudSizes.ValueGap));
            Line.Inlines.Add(new Run(HighQualityText) { FontSize = _valueSize, Foreground = OverlayPalette.Brush(colour) });
        }
        Opacity = inert ? 0.5 : 1.0;
    }

    private static InlineUIContainer Gap(double width) => new(new Border { Width = width }) { BaselineAlignment = BaselineAlignment.Baseline };

    private static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B);
}
