using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Mining.App.Overlay;
using Mining.App.Overlay.Views;
using Mining.Core.Overlay;

namespace Mining.App.Tests;

/// <summary>The views come out at the sizes measured from the game HUD at 2160.</summary>
public class HudSizesTests
{
    private static void OnSta(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private static Size Natural(FrameworkElement view)
    {
        view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return view.DesiredSize;
    }

    private static double Cap(Run run, TextBlock owner) =>
        run.FontSize * new Typeface(owner.FontFamily, FontStyles.Normal, owner.FontWeight, FontStretches.Normal).CapsHeight;

    [Fact]
    public void Sizes_match_the_game_hud_measured_at_2160()
    {
        Assert.Equal(21, HudSizes.TagHeight);
        Assert.Equal(10, HudSizes.RowCapHeight);
        Assert.InRange(HudSizes.ValueCapHeight / HudSizes.RowCapHeight, 0.8, 0.99);
    }

    [Theory]
    [InlineData(TagKind.Resource, "Iron")]
    [InlineData(TagKind.Ship, "Ship")]
    [InlineData(TagKind.Salvage, "Salvage")]
    [InlineData(TagKind.Unsure, "Reading…")]
    public void Far_tag_is_as_tall_as_the_games_tag_with_text_as_tall_as_its_digits(TagKind kind, string text) => OnSta(() =>
    {
        var view = new FarTagView();
        view.Show(FarTagStyle.For(new TagView(kind, text))!, null);

        Assert.Equal(HudSizes.TagHeight, Natural(view).Height, 3);
        var label = (TextBlock)view.FindName("Label");
        var cap = label.FontSize * new Typeface(label.FontFamily, FontStyles.Normal, label.FontWeight, FontStretches.Normal).CapsHeight;
        Assert.Equal(HudSizes.TagCapHeight, cap, 1);
    });

    [Fact]
    public void Notes_figures_match_the_row_text_and_the_value_is_at_least_four_fifths() => OnSta(() =>
    {
        var view = new CloseNotesView();
        view.Show("2.12", "≈ 233K AUEC", inert: false, hit: false);
        var line = (TextBlock)view.FindName("Line");
        var runs = line.Inlines.OfType<Run>().ToList();

        Assert.Equal(HudSizes.RowCapHeight, Cap(runs[0], line), 1);
        var value = Cap(runs[^1], line);
        Assert.InRange(value, 0.8 * HudSizes.RowCapHeight, HudSizes.RowCapHeight);
    });

    [Fact]
    public void Top_line_text_matches_the_row_text() => OnSta(() =>
    {
        var view = new TopLineView();
        view.Show("IRON", "3.00 SCU", "QUALITY 300", OverlayPalette.DefaultHud);
        var line = (TextBlock)view.FindName("Line");

        Assert.All(line.Inlines.OfType<Run>(), r => Assert.Equal(HudSizes.RowCapHeight, Cap(r, line), 1));
    });

    [Fact]
    public void Top_line_rule_is_drawn_in_the_given_hud_colour() => OnSta(() =>
    {
        var view = new TopLineView();
        var argo = OverlayPalette.DefaultHud;
        var hyun = Color.FromRgb(0x5C, 0x5C, 0xDC);

        view.Show("IRON", "3.00 SCU", "QUALITY 300", argo);
        var rule = (Border)view.FindName("Rule");
        Assert.Equal(argo, Assert.IsType<SolidColorBrush>(rule.BorderBrush).Color);

        view.Show("IRON", "3.00 SCU", "QUALITY 300", hyun);
        Assert.Equal(hyun, Assert.IsType<SolidColorBrush>(rule.BorderBrush).Color);
    });

    [Fact]
    public void Cannot_mine_pill_text_matches_the_row_text() => OnSta(() =>
    {
        var view = new BreakPillView();
        var label = (TextBlock)view.FindName("Label");

        Assert.Equal(HudSizes.PillHeight, Natural(view).Height, 3);
        var cap = label.FontSize * new Typeface(label.FontFamily, FontStyles.Normal, label.FontWeight, FontStretches.Normal).CapsHeight;
        Assert.Equal(HudSizes.RowCapHeight, cap, 1);
    });

    [Fact]
    public void Cant_read_pill_is_a_flat_grey_pill_sized_like_the_cannot_mine_pill() => OnSta(() =>
    {
        var view = new PanelNoteView();
        view.Show(OverlayPlanner.CantReadText);
        var label = (TextBlock)view.FindName("Label");
        var pill = (Border)view.FindName("Pill");

        Assert.Equal("Can't read clearly", label.Text);
        Assert.Equal(HudSizes.PillHeight, Natural(view).Height, 3);
        var cap = label.FontSize * new Typeface(label.FontFamily, FontStyles.Normal, label.FontWeight, FontStretches.Normal).CapsHeight;
        Assert.Equal(HudSizes.RowCapHeight, cap, 1);
        // The far-scan grey, as a flat solid fill: no gradient, no glow effect.
        Assert.Equal(OverlayPalette.Grey, Assert.IsType<SolidColorBrush>(pill.Background).Color);
        Assert.Null(pill.Effect);
        Assert.Null(view.Effect);
    });
}
