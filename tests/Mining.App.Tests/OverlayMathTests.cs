using System.Windows;
using Mining.App.Overlay;
using Mining.Core.Config;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class OverlayMathTests
{
    private static readonly PixelRect Anchor = new(1000, 400, 40, 12);
    private static readonly Size Natural = new(60, 15);

    [Fact]
    public void CenteredAbove_centres_the_element_on_the_anchor_with_its_bottom_at_the_anchor_top()
    {
        var (x, y, scale) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.CenteredAbove);

        Assert.Equal(1.0, scale, 9);
        Assert.Equal(1020, x + Natural.Width * scale / 2, 9);
        Assert.Equal(400, y + Natural.Height * scale, 9);
    }

    [Fact]
    public void Layout_offset_shifts_the_result_by_exactly_the_offset()
    {
        var (x0, y0, _) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.CenteredAbove);
        var (x1, y1, _) = OverlayMath.Place(Anchor, new ElementLayout(1.0, 30, -20), 1.0, Natural, Placement.CenteredAbove);

        Assert.Equal(30, x1 - x0, 9);
        Assert.Equal(-20, y1 - y0, 9);
    }

    [Fact]
    public void Scale_above_the_maximum_is_clamped_to_three_before_use()
    {
        var (x, y, scale) = OverlayMath.Place(Anchor, new ElementLayout(4.0), 1.0, Natural, Placement.CenteredAbove);

        Assert.Equal(3.0, scale, 9);
        Assert.Equal(1020, x + Natural.Width * 3.0 / 2, 9);
        Assert.Equal(400, y + Natural.Height * 3.0, 9);
    }

    [Fact]
    public void Dpi_scale_divides_the_pixel_coordinates_into_device_independent_units()
    {
        var layout = new ElementLayout(1.0, 30, -20);
        var (px, py, ps) = OverlayMath.Place(Anchor, layout, 1.0, Natural, Placement.CenteredAbove);
        var (x, y, scale) = OverlayMath.Place(Anchor, layout, 1.5, Natural, Placement.CenteredAbove);

        Assert.Equal(px / 1.5, x, 9);
        Assert.Equal(py / 1.5, y, 9);
        Assert.Equal(ps / 1.5, scale, 9);
    }

    [Fact]
    public void RightOfRows_puts_x_ten_pixels_right_of_the_anchor_and_centres_it_vertically()
    {
        var (x, y, scale) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.RightOfRows);

        Assert.Equal(1050, x, 9);
        Assert.Equal(406, y + Natural.Height * scale / 2, 9);
    }

    [Fact]
    public void BelowAnchor_left_aligns_under_the_anchor()
    {
        var (x, y, _) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.BelowAnchor);

        Assert.Equal(1000, x, 9);
        Assert.True(y >= 412, $"top {y} must be at or below the anchor's bottom 412");
    }

    [Fact]
    public void Ui_scale_halves_the_gap_the_element_scale_and_the_offset_on_a_1080p_frame()
    {
        var (x, _, scale) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.RightOfRows, uiScale: 0.5);
        Assert.Equal(1045, x, 9);
        Assert.Equal(0.5, scale, 9);

        var (bx, by, _) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.CenteredAbove, uiScale: 0.5);
        var (ox, oy, _) = OverlayMath.Place(Anchor, new ElementLayout(1.0, 30, -20), 1.0, Natural, Placement.CenteredAbove, uiScale: 0.5);
        Assert.Equal(15, ox - bx, 9);
        Assert.Equal(-10, oy - by, 9);

        var (mx, _, _) = OverlayMath.Place(Anchor, new ElementLayout(1.0, 200), 1.0, Natural, Placement.CenteredAbove, uiScale: 0.5);
        Assert.Equal(100, mx - bx, 9);
    }

    [Fact]
    public void Offset_limit_is_in_reference_pixels_before_the_ui_scale()
    {
        var (bx, _, _) = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.CenteredAbove, uiScale: 0.5);
        var (mx, _, _) = OverlayMath.Place(Anchor, new ElementLayout(1.0, 5000), 1.0, Natural, Placement.CenteredAbove, uiScale: 0.5);

        Assert.Equal(600, mx - bx, 9); // 1200 reference pixels, halved
    }

    [Theory]
    [InlineData(100.0, 90.0, 100.0)]                        // already clear of the note above: stays beside its row
    [InlineData(100.0, 100.0, 100.0)]                       // touching: stays
    [InlineData(100.0, 160.0, 160.0)]                       // overlaps: pushed just under the note above
    [InlineData(100.0, double.NegativeInfinity, 100.0)]     // the first note
    [InlineData(100.0, double.NaN, 100.0)]                  // a bad bottom never moves a note
    public void A_row_note_clears_the_note_above_it(double top, double previousBottom, double expected)
    {
        Assert.Equal(expected, OverlayMath.ClearOfPrevious(top, previousBottom), 9);
    }

    [Theory]
    [InlineData(17, 1.0)] // pilot seat, 4K
    [InlineData(21, 1.0)] // MOLE bottom seat, 4K
    [InlineData(9, 0.5)] // 1080p
    public void Notes_leave_a_clear_gap_after_the_panel(int rowHeight, double ui)
    {
        // Owner, 2026-12-08: "always enough space between our overlay and the actual panel". The notes start one and a half
        // row-text heights right of the rows' last column (the old -6 nudge left almost none: "8600.53").
        var row = new PixelRect(2700, 1400, 300, rowHeight);
        var layout = OverlayDefaults.Sized(OverlayElements.CloseNotes, rowHeight, ui);
        var (x, _, _) = OverlayMath.Place(row, layout, 1.0, new System.Windows.Size(120, 20), Placement.RightOfRows, ui);
        Assert.Equal(row.X + row.Width + 1.5 * rowHeight, x, 1.0);
    }

    [Fact]
    public void Notes_sized_from_the_game_text_stay_on_their_rows()
    {
        // Replay of both MOLE seats, 2026-12-08: a note's box (text and padding) is taller than the game's row spacing, so
        // clearing the note above pushed each row's note a few px further down. Sized from the rows' own text they cannot overlap.
        Assert.Equal(1292, OverlayMath.NoteTop(1292, previousBottom: 1297, textHeight: 17), 9);
        Assert.Equal(1297, OverlayMath.NoteTop(1292, previousBottom: 1297, textHeight: 0), 9); // unmeasured: still cleared
    }

    [Fact]
    public void Scaled_up_row_notes_stack_without_overlapping()
    {
        // Three rows 58 px apart, each note 50 px tall at scale 1 and 150 px at x3, centred on its row.
        const double pitch = 58, height = 150;
        var bottom = double.NegativeInfinity;
        var tops = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            var natural = 100 + i * pitch - height / 2;
            var top = OverlayMath.ClearOfPrevious(natural, bottom);
            tops.Add(top);
            bottom = top + height + height * OverlayMath.NoteStackGap;
        }

        Assert.True(tops[1] >= tops[0] + height, $"second note top {tops[1]} overlaps the first (top {tops[0]}, height {height})");
        Assert.True(tops[2] >= tops[1] + height, $"third note top {tops[2]} overlaps the second");
    }

    [Fact]
    public void Ui_scale_is_frame_height_over_the_2160_reference()
    {
        Assert.Equal(1.0, OverlayMath.UiScaleFor(2160), 9);
        Assert.Equal(0.5, OverlayMath.UiScaleFor(1080), 9);
        Assert.Equal(1.0, OverlayMath.UiScaleFor(0), 9);
    }

    [Fact]
    public void Rectangles_are_clamped_to_the_frame()
    {
        Assert.Equal(new PixelRect(3830, 2150, 10, 10), OverlayMath.ClampToFrame(new PixelRect(3830, 2150, 11, 11), 3840, 2160));
        Assert.Equal(new PixelRect(0, 0, 5, 5), OverlayMath.ClampToFrame(new PixelRect(-1, -1, 6, 6), 3840, 2160));
        Assert.Null(OverlayMath.ClampToFrame(new PixelRect(4000, 10, 5, 5), 3840, 2160));
    }

    [Fact]
    public void Bad_dpi_and_ui_scale_fall_back_to_one()
    {
        var expected = OverlayMath.Place(Anchor, new ElementLayout(), 1.0, Natural, Placement.CenteredAbove);

        Assert.Equal(expected, OverlayMath.Place(Anchor, new ElementLayout(), 0, Natural, Placement.CenteredAbove, double.NaN));
    }

    [Fact]
    public void DefaultsMatchTheOwnersLayout()
    {
        Assert.Equal(new ElementLayout(1.464, 10, 0), OverlayDefaults.For(OverlayElements.CloseNotes));
        Assert.Equal(new ElementLayout(1.331, -19, 54), OverlayDefaults.For(OverlayElements.TopLine));
        Assert.Equal(new ElementLayout(1.464, -5, 28), OverlayDefaults.For(OverlayElements.BreakPill));
        Assert.Equal(new ElementLayout(1.464, -5, -4), OverlayDefaults.For(OverlayElements.BreakPillUnderTop));
        Assert.Equal(new ElementLayout(1.0, -2, -3), OverlayDefaults.For(OverlayElements.FarTag));
        Assert.Throws<ArgumentOutOfRangeException>(() => OverlayDefaults.For("badgePill"));
    }

    [Theory]
    [InlineData(28, 1.0)] // pilot seat, 4K
    [InlineData(36, 1.0)] // MOLE bottom seat, 4K
    [InlineData(14, 0.5)] // 1080p
    public void NotesSitCentredOnTheirRow(int rowHeight, double ui)
    {
        // Owner, 2026-12-08 replay of both seats: the old 39 px nudge put every note one row low.
        var row = new PixelRect(2700, 1400, 300, rowHeight);
        var layout = OverlayDefaults.Sized(OverlayElements.CloseNotes, rowHeight, ui);
        var natural = new System.Windows.Size(120, 20);
        var (_, y, scale) = OverlayMath.Place(row, layout, 1.0, natural, Placement.RightOfRows, ui);
        Assert.Equal(row.Y + row.Height / 2.0, y + natural.Height * scale / 2, 0.5);
    }

    [Theory]
    [InlineData(20, 10, 1.0, 2.0)] // 4K: game row text 20 px, overlay text 10 reference px
    [InlineData(10, 10, 0.5, 2.0)] // 1080p: the same HUD, half the pixels
    [InlineData(1000, 10, 1.0, 3.0)] // a bad measurement is held to the largest size
    [InlineData(1, 10, 1.0, 0.75)] // and to the smallest
    public void SizeMatchesTheGameText(double textHeight, double natural, double ui, double expected)
    {
        Assert.Equal(expected, OverlayMath.SizeFor(textHeight, natural, ui, fallback: 1.464), 9);
    }

    [Fact]
    public void UnknownTextHeightUsesTheFallback()
    {
        Assert.Equal(1.464, OverlayMath.SizeFor(0, 10, 1.0, fallback: 1.464), 9);
        Assert.Equal(1.464, OverlayMath.SizeFor(double.NaN, 10, 1.0, fallback: 1.464), 9);
    }

    [Fact]
    public void SizedElementsFollowTheTextTheyAreBasedOn()
    {
        Assert.Equal(1.9, OverlayDefaults.Sized(OverlayElements.CloseNotes, 19, 1.0).Scale, 9);
        Assert.Equal(1.9, OverlayDefaults.Sized(OverlayElements.BreakPill, 19, 1.0).Scale, 9);
        Assert.Equal(1.9 * 1.331 / 1.464, OverlayDefaults.Sized(OverlayElements.TopLine, 19, 1.0).Scale, 9);
        Assert.Equal(2.0, OverlayDefaults.Sized(OverlayElements.FarTag, 2 * HudSizes.TagHeight, 1.0).Scale, 9);
        Assert.Equal((19, 0), (OverlayDefaults.Sized(OverlayElements.CloseNotes, 19, 1.0).OffsetX, OverlayDefaults.Sized(OverlayElements.CloseNotes, 19, 1.0).OffsetY));
        Assert.Equal(OverlayDefaults.For(OverlayElements.TopLine), OverlayDefaults.Sized(OverlayElements.TopLine, 0, 1.0));
    }
}
