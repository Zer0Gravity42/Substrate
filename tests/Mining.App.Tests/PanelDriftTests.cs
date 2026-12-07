using Mining.App.Overlay;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>
/// The owner's photos (2026-12-04): the game's HUD sways a few pixels with the ship, so a panel group pinned in one place
/// slides off its rows. With "follow panel drift" on, a read that found the panel by its label column (Anchored) moves the
/// pinned group by how far the panel has moved since the first such read; small moves, other readers and other sizes are
/// left alone.
/// </summary>
public class PanelDriftTests
{
    private const int W = 3840, H = 2160;
    private const string Mon = @"\\.\DISPLAY1|3840x2160";

    private static PanelView Panel(int dx = 0, int dy = 0, bool anchored = true, bool valid = true)
    {
        var composition = new List<CompositionRow>();
        var scu = new List<ScuRow>();
        for (var i = 0; i < 3; i++)
        {
            var b = new PixelRect(2400 + dx, 1100 + dy + i * 20, 180, 10);
            composition.Add(new(20, "BEXALITE (RAW)", 850, b));
            scu.Add(new("Bexalite", false, 20, 850, 2.0, b));
        }
        var reading = new PanelReading(new PixelRect(2380 + dx, 900 + dy, 400, 300), 20000, 10, 1, Badge.Impossible,
            new PixelRect(2400 + dx, 1000 + dy, 80, 14), 10, composition, 0.9) { Anchored = anchored };
        var values = Enumerable.Repeat<string?>("163k", 3).ToList();
        return valid
            ? new PanelView(reading, new PanelValidation(true, null), new PanelSummary(scu, scu[0]), values)
            : new PanelView(reading, new PanelValidation(false, "unclear"), null, []);
    }

    private sealed class Harness
    {
        public Settings Settings { get; } = new();
        public PanelPinner Pinner { get; } = new(null);

        public IReadOnlyList<OverlayItem> Read(PanelView? panel, int w = W, int h = H)
        {
            var state = Make.State(EngineStatus.Active, pings: [], panel: panel);
            var pin = Pinner.Update(state, Settings, Mon, w, h);
            return OverlayPlanner.Plan(state, Settings, w, h, pin: pin);
        }
    }

    private static PixelRect FirstNote(IReadOnlyList<OverlayItem> plan) => plan.OfType<NoteItem>().First().Anchor;

    [Fact]
    public void Following_is_on_by_default()
    {
        Assert.True(new Settings().FollowPanelDrift);
    }

    [Theory]
    [InlineData(7, -5)]
    [InlineData(-12, 9)]
    [InlineData(0, 4)]
    public void The_group_moves_with_the_panel(int dx, int dy)
    {
        var h = new Harness();
        var home = FirstNote(h.Read(Panel()));

        var moved = h.Read(Panel(dx, dy));

        var now = FirstNote(moved);
        Assert.Equal(home.X + dx, now.X);
        Assert.Equal(home.Y + dy, now.Y);
        // the top line, the pill and the grey/quality parts move by the same amount
        var top = moved.OfType<TopLineItem>().Single().Anchor;
        var topHome = h.Read(Panel()).OfType<TopLineItem>().Single().Anchor;
        Assert.Equal(topHome, top with { X = top.X - dx, Y = top.Y - dy });
        var badge = moved.OfType<BreakPillItem>().Single().Anchor;
        Assert.Equal(new PixelRect(2400 + dx, 1000 + dy, 80, 14), badge);
    }

    [Fact]
    public void A_new_session_measures_the_drift_from_the_pin_not_from_its_own_first_read()
    {
        // The pin was set with the panel at (2380, 900). The app starts again with the HUD swayed 12 px: the group must be
        // drawn 12 px off the pin, where the panel is, not on the pin (the first read of a launch is any pose of the sway).
        var settings = new Settings();
        var first = new PanelPinner(_ => { });
        var state = Make.State(EngineStatus.Active, pings: [], panel: Panel());
        first.Update(state, settings, Mon, W, H);
        var home = FirstNote(OverlayPlanner.Plan(state, settings, W, H, pin: first.Current(settings, Mon, W, H)));

        var relaunched = new PanelPinner(_ => { });
        var swayed = Make.State(EngineStatus.Active, pings: [], panel: Panel(12, -8));
        var pin = relaunched.Update(swayed, settings, Mon, W, H);
        var now = FirstNote(OverlayPlanner.Plan(swayed, settings, W, H, pin: pin));

        Assert.Equal(home.X + 12, now.X);
        Assert.Equal(home.Y - 8, now.Y);
    }

    [Fact]
    public void A_panel_that_comes_back_in_place_puts_the_group_back()
    {
        var h = new Harness();
        var home = FirstNote(h.Read(Panel()));
        h.Read(Panel(10, 10));
        Assert.Equal(home, FirstNote(h.Read(Panel())));
    }

    [Fact]
    public void Switched_off_the_group_stays_where_it_was_pinned()
    {
        var h = new Harness();
        h.Settings.FollowPanelDrift = false;
        var home = FirstNote(h.Read(Panel()));
        Assert.Equal(home, FirstNote(h.Read(Panel(30, 30))));
    }

    [Fact]
    public void A_reading_not_found_by_its_label_column_never_moves_the_group()
    {
        var h = new Harness();
        var home = FirstNote(h.Read(Panel(anchored: false)));
        Assert.Equal(home, FirstNote(h.Read(Panel(30, 30, anchored: false))));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    public void A_move_of_a_pixel_is_noise_and_is_left_alone(int dx, int dy)
    {
        var h = new Harness();
        var home = FirstNote(h.Read(Panel()));
        Assert.Equal(home, FirstNote(h.Read(Panel(dx, dy))));
    }

    [Fact]
    public void An_unclear_read_still_moves_the_grey_pill_with_the_panel()
    {
        var h = new Harness();
        h.Read(Panel());
        var pill = h.Read(Panel(8, -6, valid: false)).OfType<PanelNoteItem>().Single();
        Assert.Equal(new PixelRect(2388, 894, 400, 300), pill.Anchor);
    }

    [Fact]
    public void A_missed_read_keeps_the_last_offset_for_what_is_still_held()
    {
        var h = new Harness();
        h.Read(Panel());
        h.Read(Panel(6, 6));
        var state = Make.State(EngineStatus.Active, pings: [], panel: null);
        var pin = h.Pinner.Update(state, h.Settings, Mon, W, H);
        Assert.Equal(new PixelRect(2386, 906, 400, 300), pin!.Bounds);
    }

    [Fact]
    public void Another_frame_size_starts_again_from_nothing()
    {
        var h = new Harness();
        h.Read(Panel());
        h.Read(Panel(20, 20));
        // the game window was resized: the next anchored read is the new reference
        var plan = h.Read(Panel(100, 100), 2560, 1440);
        var pin = h.Pinner.Current(h.Settings, Mon, 2560, 1440, drift: true)!;
        Assert.Equal(pin.Bounds, h.Pinner.Current(h.Settings, Mon, 2560, 1440)!.Bounds);
        Assert.NotEmpty(plan);
    }

    [Fact]
    public void Edit_mode_asks_for_the_pin_without_the_drift()
    {
        var h = new Harness();
        var state = Make.State(EngineStatus.Active, pings: [], panel: Panel());
        h.Pinner.Update(state, h.Settings, Mon, W, H);
        h.Read(Panel(9, 9));
        Assert.Equal(new PixelRect(2380, 900, 400, 300), h.Pinner.Current(h.Settings, Mon, W, H)!.Bounds);
        Assert.Equal(new PixelRect(2389, 909, 400, 300), h.Pinner.Current(h.Settings, Mon, W, H, drift: true)!.Bounds);
    }

    [Fact]
    public void Edit_mode_lays_the_pin_on_the_still_frames_panel_rows_and_badge_included()
    {
        var pin = new PanelPin(new PixelRect(2380, 900, 400, 300), new PixelRect(2400, 1100, 180, 10), 20, new PixelRect(2400, 1000, 80, 14), W, H);
        var moved = PanelPinner.MovedTo(pin, new PixelRect(2386, 893, 400, 300));
        Assert.Equal(new PixelRect(2386, 893, 400, 300), moved.Bounds);
        Assert.Equal(new PixelRect(2406, 1093, 180, 10), moved.FirstRow);
        Assert.Equal(new PixelRect(2406, 993, 80, 14), moved.Badge);
        Assert.Same(pin, PanelPinner.MovedTo(pin, default));
    }

    [Fact]
    public void Edit_mode_without_a_still_panel_keeps_the_followers_shift_rounded()
    {
        var pin = new PanelPin(new PixelRect(2380, 900, 400, 300), null, 0, null, W, H);
        Assert.Equal(new PixelRect(2383, 898, 400, 300), PanelPinner.Moved(pin, 2.6, -1.6).Bounds);
        Assert.Same(pin, PanelPinner.Moved(pin, 0.4, -0.4));
    }

    /// <summary>A valid read whose rows stand at <paramref name="rowYs"/> (panel where Panel() puts it unless moved).</summary>
    private static PanelView Rows(int[] rowYs, int dx = 0, int dy = 0, bool anchored = true)
    {
        var composition = new List<CompositionRow>();
        var scu = new List<ScuRow>();
        foreach (var y in rowYs)
        {
            var b = new PixelRect(2400 + dx, y + dy, 180, 10);
            composition.Add(new(20, "BEXALITE (RAW)", 850, b));
            scu.Add(new("Bexalite", false, 20, 850, 2.0, b));
        }
        var reading = new PanelReading(new PixelRect(2380 + dx, 900 + dy, 400, 300), 20000, 10, 1, Badge.Impossible,
            new PixelRect(2400 + dx, 1000 + dy, 80, 14), 10, composition, 0.9) { Anchored = anchored };
        return new PanelView(reading, new PanelValidation(true, null), new PanelSummary(scu, scu[0]), Enumerable.Repeat<string?>("163k", rowYs.Length).ToList());
    }

    private static double[] NoteMiddles(IReadOnlyList<OverlayItem> plan) =>
        plan.OfType<NoteItem>().Select(n => n.Anchor.Y + n.Anchor.Height / 2.0).ToArray();

    [Fact]
    public void A_row_off_the_pins_even_spacing_gets_its_note_where_the_read_found_it()
    {
        // The pin's grid: rows 20 apart from 1100. This read finds the third row 6 px lower than the grid puts it.
        var h = new Harness();
        h.Read(Panel());
        var plan = h.Read(Rows([1100, 1120, 1146]));
        Assert.Equal([1105, 1125, 1151], NoteMiddles(plan));
    }

    [Fact]
    public void Rows_within_a_pixel_of_the_grid_keep_the_grid_so_notes_do_not_twitch_from_read_to_read()
    {
        var h = new Harness();
        h.Read(Panel());
        Assert.Equal([1105, 1125, 1145], NoteMiddles(h.Read(Rows([1101, 1119, 1141]))));
    }

    [Fact]
    public void A_detected_row_follows_the_panel_where_the_group_is_drawn()
    {
        // The panel has drifted 9 px down; its third row is still 6 px off the grid. The note is on that row, drift included.
        var h = new Harness();
        h.Read(Panel());
        var plan = h.Read(Rows([1100, 1120, 1146], dy: 9));
        Assert.Equal([1114, 1134, 1160], NoteMiddles(plan));
    }

    [Fact]
    public void A_read_far_off_its_slot_or_not_found_by_the_label_column_keeps_the_grid()
    {
        var h = new Harness();
        h.Read(Panel());
        Assert.Equal([1105, 1125, 1145], NoteMiddles(h.Read(Rows([1100, 1120, 1175])))); // 35 px off: another row, not this one
        var other = new Harness();
        other.Read(Panel());
        Assert.Equal([1105, 1125, 1145], NoteMiddles(other.Read(Rows([1100, 1120, 1146], anchored: false))));
    }
}

/// <summary>The three parts of the panel group the owner may switch off in Settings (display group).</summary>
public class PanelGroupSwitchTests
{
    private static OverlayState Active()
    {
        var rows = new List<CompositionRow>
        {
            new(20, "BEXALITE (RAW)", 850, new PixelRect(2400, 1100, 180, 10)),
            new(50, "INERT MATERIALS", 0, new PixelRect(2400, 1120, 182, 10)),
        };
        var reading = new PanelReading(new PixelRect(2380, 900, 400, 300), 20000, 10, 1, Badge.Impossible, new PixelRect(2400, 1000, 80, 14), 10, rows, 0.9);
        var summary = new PanelSummary(
            [new ScuRow("Bexalite", false, 20, 850, 2.0, rows[0].Bounds), new ScuRow("Inert", true, 50, 0, 5.0, rows[1].Bounds)],
            new ScuRow("Bexalite", false, 20, 850, 2.0, rows[0].Bounds));
        var panel = new PanelView(reading, new PanelValidation(true, null), summary, ["163k", null]);
        return Make.State(EngineStatus.Active, pings: [], panel: panel);
    }

    private static IReadOnlyList<OverlayItem> Plan(Settings s) => OverlayPlanner.Plan(Active(), s, 3840, 2160);

    [Fact]
    public void Everything_is_drawn_by_default()
    {
        var plan = Plan(new Settings());
        Assert.NotEmpty(plan.OfType<TopLineItem>());
        Assert.NotEmpty(plan.OfType<QualityHighlightItem>());
        Assert.NotEmpty(plan.OfType<BreakPillItem>());
    }

    [Fact]
    public void The_top_line_can_be_switched_off()
    {
        var plan = Plan(new Settings { ShowTopLine = false });
        Assert.Empty(plan.OfType<TopLineItem>());
        Assert.NotEmpty(plan.OfType<NoteItem>());
    }

    [Fact]
    public void The_quality_ring_can_be_switched_off()
    {
        var plan = Plan(new Settings { ShowQualityRing = false });
        Assert.Empty(plan.OfType<QualityHighlightItem>());
        Assert.True(plan.OfType<NoteItem>().Any(n => n.Hit)); // the row is still marked as a hit
    }

    [Fact]
    public void The_cannot_mine_pill_can_be_switched_off()
    {
        var plan = Plan(new Settings { ShowBreakPill = false });
        Assert.Empty(plan.OfType<BreakPillItem>());
    }
}
