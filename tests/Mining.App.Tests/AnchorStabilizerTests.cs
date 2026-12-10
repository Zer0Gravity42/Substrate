using Mining.App.Overlay;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>
/// The presence grace (a missed read does not blink the far tag or the panel group off). Where things go comes
/// from each read (see <see cref="FarTagPlacerTests"/> and <see cref="PanelGeometryTests"/>).
/// </summary>
public class AnchorStabilizerTests
{
    private const int W = 3840, H = 2160;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    private sealed class Clock
    {
        public DateTime Now { get; private set; } = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        public void Advance(TimeSpan by) => Now += by;
    }

    private static (AnchorStabilizer S, Clock C) Make()
    {
        var clock = new Clock();
        return (new AnchorStabilizer(() => clock.Now), clock);
    }

    private static PingView Ping(TagKind kind, string text, PixelRect bounds, PingState state = PingState.Match) =>
        new(new PingResult(state, bounds, state == PingState.Unclear ? null : 3200, [], "3200"), new TagView(kind, text));

    private static PanelView ValidPanel(int dy, int dh)
    {
        var rows = new List<CompositionRow>
        {
            new(20, "BEXALITE (RAW)", 850, new PixelRect(2400, 1100 + dy, 180 + dh, 20 + dh)),
            new(80, "IRON (ORE)", 300, new PixelRect(2400, 1130 + dy, 170 + dh, 20 - dh)),
        };
        var reading = new PanelReading(new PixelRect(2380, 900 + dy, 400 + dh, 300 - dh), 20000, 10, 1, Badge.Impossible,
            new PixelRect(2400, 1000 + dy, 80 + dh, 24), 10, rows, 0.9) { Seat = 'W', LabelScale = 1.9 };
        var summary = new PanelSummary(
            [
                new ScuRow("Bexalite", false, 20, 850, 2.0, rows[0].Bounds),
                new ScuRow("Iron", false, 80, 300, 8.0, rows[1].Bounds),
            ],
            new ScuRow("Iron", false, 80, 300, 8.0, rows[1].Bounds));
        return new PanelView(reading, new PanelValidation(true, null), summary, ["163k", "1k"]);
    }

    private static PanelView PendingPanel(int dy, int dh)
    {
        var valid = ValidPanel(dy, dh);
        return new PanelView(valid.Reading, PanelView.PendingValidation, null, [null, null], null, Pending: true);
    }

    private static OverlayState Active(IReadOnlyList<PingView> pings, PanelView? panel = null) =>
        Mining.App.Tests.Make.State(EngineStatus.Active, pings: pings, panel: panel);

    private static IReadOnlyList<OverlayItem> PlanAt(AnchorStabilizer s, Clock c, OverlayState state)
    {
        c.Advance(Tick);
        return OverlayPlanner.Plan(state, new Settings(), W, H, stabilizer: s);
    }

    private static readonly PixelRect TagA = new(1900, 1000, 60, 20);

    [Fact]
    public void Through_the_planner_every_element_stays_put_under_jitter()
    {
        var (s, c) = Make();
        var settings = new Settings { QualityThreshold = 800 };
        var geometry = new PanelGeometry();
        var tags = new FarTagPlacer();
        var rng = new Random(42);
        var ship = new PixelRect(600, 700, 200, 90);
        var resource = new PixelRect(1300, 800, 60, 20);
        int J() => rng.Next(0, 2); // 1 px of wobble, inside the 2 px dead band

        IReadOnlyList<OverlayItem> PlanTick(bool pending)
        {
            c.Advance(Tick);
            var pings = new[]
            {
                Ping(TagKind.Resource, "Iron", resource with { X = resource.X + J(), Height = resource.Height + J() }),
                Ping(TagKind.Ship, "Ship", ship with { X = ship.X + J(), Width = ship.Width + J() }, PingState.Ship),
                Ping(TagKind.Unsure, "Reading…", TagA with { X = TagA.X + J() }, PingState.Unclear),
            };
            var panel = pending ? PendingPanel(J(), J()) : ValidPanel(J(), J());
            var state = Active(pings, panel);
            return OverlayPlanner.Plan(state, settings, W, H, stabilizer: s, geometry: geometry.Update(state, W, H),
                tagAt: tags.Place(FarTagPlacer.Pick(state), W, H));
        }

        foreach (var pending in new[] { false, true })
        {
            var first = PlanTick(pending);
            Assert.Equal(["Iron"], first.OfType<FarTagItem>().Select(t => t.Style.Text)); // one pop-up: the nearest read tag
            Assert.NotEmpty(pending ? first.OfType<PanelNoteItem>().Cast<OverlayItem>() : first.OfType<NoteItem>());
            for (var i = 0; i < 200; i++)
                Assert.Equal(first, PlanTick(pending));
        }
    }

    [Fact]
    public void The_presence_grace_is_about_six_tenths_of_a_second()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(600), AnchorStabilizer.DefaultPresenceGrace);
        Assert.Equal(TimeSpan.FromMilliseconds(600), new AnchorStabilizer(() => DateTime.UtcNow).PresenceGrace);
    }

    [Theory]
    [InlineData(TagKind.NoMatch, PingState.NoMatch)]
    [InlineData(TagKind.Resource, PingState.Match)]
    [InlineData(TagKind.Target, PingState.Match)]
    [InlineData(TagKind.Salvage, PingState.Salvage)]
    public void A_tag_missing_for_one_or_two_reads_is_still_drawn_exactly_as_before(TagKind kind, PingState state)
    {
        var (s, c) = Make();
        var drawn = Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Ping(kind, "X", TagA, state)]))));
        Assert.Equal(drawn, Assert.Single(PlanAt(s, c, Active([]))));
        Assert.Equal(drawn, Assert.Single(PlanAt(s, c, Active([]))));
        Assert.Equal(drawn, Assert.Single(PlanAt(s, c, Active([Ping(kind, "X", TagA, state)]))));
    }

    [Fact]
    public void A_non_number_tag_missing_for_longer_than_the_grace_is_dropped()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Ping(TagKind.Salvage, "Salvage", TagA, PingState.Salvage)]));
        Assert.Single(PlanAt(s, c, Active([]))); // 0.2 s
        Assert.Single(PlanAt(s, c, Active([]))); // 0.4 s
        Assert.Single(PlanAt(s, c, Active([]))); // 0.6 s: the last held read
        Assert.Empty(PlanAt(s, c, Active([]))); // 0.8 s
        Assert.Empty(PlanAt(s, c, Active([])));
    }

    // ------------------------------------------------------------------ the read value held steady

    private static PingView Number(int number, string ore, PixelRect bounds) =>
        new(new PingResult(PingState.Match, bounds, number, [], number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new TagView(TagKind.Target, ore));

    private static PingView Unclear(PixelRect bounds) =>
        new(new PingResult(PingState.Unclear, bounds, null, [], "3?00"), new TagView(TagKind.Unsure, "Reading…"));

    [Fact]
    public void The_hold_times_are_a_minute_and_one_and_a_half_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), AnchorStabilizer.FarTagHold);
        Assert.Equal(TimeSpan.FromSeconds(1.5), AnchorStabilizer.FarTagMissHold);
    }

    [Fact]
    public void A_read_value_stays_drawn_while_its_number_alternates_with_reading_and_misses()
    {
        var (s, c) = Make();
        var tags = new FarTagPlacer(); // as the overlay window does: a pixel of jitter keeps the place
        IReadOnlyList<OverlayItem> Step(OverlayState state)
        {
            c.Advance(Tick);
            return OverlayPlanner.Plan(state, new Settings(), W, H, stabilizer: s, tagAt: tags.Place(FarTagPlacer.Pick(state), W, H));
        }
        var value = Assert.IsType<FarTagItem>(Assert.Single(Step(Active([Number(3200, "Gold", TagA)]))));
        Assert.Equal("Gold", value.Style.Text);

        var ticks = new[] { true, false, true, false, true }; // Unsure near the number, then a finder miss, ...
        foreach (var (unsure, i) in ticks.Select((u, i) => (u, i)))
        {
            var near = TagA with { X = TagA.X + i % 3 - 1, Y = TagA.Y + 1 };
            Assert.Equal(value, Assert.Single(Step(Active(unsure ? [Unclear(near)] : []))));
        }
        Assert.Equal(value, Assert.Single(Step(Active([Number(3200, "Gold", TagA)]))));
    }

    [Fact]
    public void Reading_somewhere_else_draws_reading_never_the_old_value_and_forgets_it()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA)]));

        var far = Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(new PixelRect(400, 300, 60, 20))]))));
        Assert.Equal("Reading…", far.Style.Text);

        // The old value is gone: even back at its old place, an unread tag shows Reading…, and a miss shows it held, not Gold.
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([])))).Style.Text);
    }

    [Fact]
    public void A_value_stays_locked_to_its_tag_as_the_tag_drifts_across_the_screen()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA)]));
        // Twenty seconds of glare: the tag is found every look but never read, and it drifts 2 px a look (200 px in all).
        for (var t = 1; t <= 100; t++)
        {
            var drifted = TagA with { X = TagA.X + 2 * t };
            Assert.Equal("Gold", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(drifted)])))).Style.Text);
        }
    }

    private static readonly PixelRect TagB = new(1400, 700, 60, 20);

    [Fact]
    public void A_head_turn_that_moves_every_tag_together_keeps_the_lock()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA), Unclear(TagB)]));
        // Both tags jump 300 px right in one look (more than a tag may move alone), the locked one unread.
        var moved = Active([Unclear(TagA with { X = TagA.X + 300 }), Unclear(TagB with { X = TagB.X + 300 })]);
        Assert.Equal("Gold", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, moved))).Style.Text);
    }

    [Fact]
    public void A_lone_tag_that_jumps_far_is_not_taken_for_the_locked_one()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA), Unclear(TagB)]));
        // Only one tag moved 300 px; the other stayed: no shared shift, so the unread tag is something else.
        var moved = Active([Unclear(TagA with { X = TagA.X + 300 }), Unclear(TagB)]);
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, moved))).Style.Text);
    }

    [Fact]
    public void A_different_read_number_replaces_the_value_at_once()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA)]));

        var iron = Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Number(4500, "Iron", TagA)]))));
        Assert.Equal("Iron", iron.Style.Text);
        Assert.Equal(iron, Assert.Single(PlanAt(s, c, Active([Unclear(TagA)]))));
        Assert.Equal(iron, Assert.Single(PlanAt(s, c, Active([]))));
    }

    [Fact]
    public void A_value_held_under_reading_falls_back_to_reading_after_a_minute_since_it_was_read()
    {
        var (s, c) = Make();
        var value = Assert.Single(PlanAt(s, c, Active([Number(3200, "Gold", TagA)])));
        for (var t = 1; t <= 300; t++) // 0.2 .. 60.0 s
            Assert.Equal("Gold", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);

        var after = Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))); // 60.2 s
        Assert.Equal("Reading…", after.Style.Text);
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);
    }

    [Fact]
    public void A_value_held_over_misses_goes_after_one_and_a_half_seconds_since_it_was_last_seen()
    {
        var (s, c) = Make();
        var value = Assert.Single(PlanAt(s, c, Active([Number(3200, "Gold", TagA)])));
        Assert.Equal(value, Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))); // seen again (unread) at 0.2 s
        for (var t = 1; t <= 7; t++) // 0.4 .. 1.6 s: up to 1.4 s after it was last seen (1.6 s after it was read)
            Assert.Equal(value, Assert.Single(PlanAt(s, c, Active([]))));
        Assert.Empty(PlanAt(s, c, Active([]))); // 1.8 s: 1.6 s since it was last seen
    }

    [Fact]
    public void A_value_held_over_misses_is_dropped_past_the_miss_hold()
    {
        var (s, c) = Make();
        var value = Assert.Single(PlanAt(s, c, Active([Number(3200, "Gold", TagA)])));
        for (var t = 1; t <= 7; t++) // 0.2 .. 1.4 s
            Assert.Equal(value, Assert.Single(PlanAt(s, c, Active([]))));
        Assert.Empty(PlanAt(s, c, Active([]))); // 1.6 s
        Assert.Empty(PlanAt(s, c, Active([])));
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);
    }

    [Fact]
    public void The_first_unread_tag_ever_shows_reading()
    {
        var (s, c) = Make();
        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_inactive_overlay_or_a_reset_forgets_the_value(bool inactive)
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Number(3200, "Gold", TagA)]));
        if (inactive)
            PlanAt(s, c, Mining.App.Tests.Make.State(EngineStatus.GameNotFocused));
        else
            s.Reset();

        Assert.Equal("Reading…", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Unclear(TagA)])))).Style.Text);
    }

    [Fact]
    public void Through_the_placer_the_place_stays_fixed_while_value_reading_and_misses_alternate()
    {
        var (s, c) = Make();
        var settings = new Settings();
        var tags = new FarTagPlacer();
        var rng = new Random(3);
        IReadOnlyList<OverlayItem> Step(OverlayState state)
        {
            c.Advance(Tick);
            return OverlayPlanner.Plan(state, settings, W, H, stabilizer: s, tagAt: tags.Place(FarTagPlacer.Pick(state), W, H));
        }

        var first = Assert.IsType<FarTagItem>(Assert.Single(Step(Active([Number(3200, "Gold", TagA)]))));
        for (var i = 0; i < 40; i++)
        {
            var near = TagA with { X = TagA.X + rng.Next(0, 2), Y = TagA.Y + rng.Next(0, 2) };
            var state = (i % 3) switch
            {
                0 => Active([Number(3200, "Gold", near)]),
                1 => Active([Unclear(near)]),
                _ => Active([]),
            };
            Assert.Equal(first, Assert.Single(Step(state)));
        }
    }

    [Theory]
    [InlineData(EngineStatus.GameNotFocused)]
    [InlineData(EngineStatus.ResolutionTooLow)]
    [InlineData(EngineStatus.CannotCapture)]
    [InlineData(EngineStatus.ReaderError)]
    public void A_held_element_ends_at_once_when_the_overlay_is_inactive(EngineStatus status)
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Ping(TagKind.Resource, "Iron", TagA)], ValidPanel(0, 0)));
        Assert.Empty(PlanAt(s, c, Mining.App.Tests.Make.State(status)));
        Assert.Empty(PlanAt(s, c, Active([]))); // nothing left to hold when it comes back
    }

    [Fact]
    public void A_held_element_ends_on_reset_as_on_an_edit_mode_toggle()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Ping(TagKind.Resource, "Iron", TagA)], ValidPanel(0, 0)));
        s.Reset(); // the overlay window resets on every edit-mode toggle
        Assert.Empty(PlanAt(s, c, Active([])));
    }

    [Fact]
    public void A_held_element_ends_on_a_new_frame_size()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Ping(TagKind.Resource, "Iron", TagA)], ValidPanel(0, 0)));
        c.Advance(Tick);
        Assert.Empty(OverlayPlanner.Plan(Active([]), new Settings(), 1920, 1080, stabilizer: s));
    }

    [Fact]
    public void A_new_tag_read_replaces_the_held_one_never_both()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([Ping(TagKind.NoMatch, "No match", TagA, PingState.NoMatch)]));
        var tag = Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([Ping(TagKind.Target, "Gold", TagA with { X = TagA.X + 300 })]))));
        Assert.Equal("Gold", tag.Style.Text);
        // And the old one does not come back the read after.
        Assert.Equal("Gold", Assert.IsType<FarTagItem>(Assert.Single(PlanAt(s, c, Active([])))).Style.Text);
    }

    [Fact]
    public void A_panel_missing_for_a_read_is_still_drawn_exactly_and_dropped_after_the_grace()
    {
        var (s, c) = Make();
        var first = PlanAt(s, c, Active([], ValidPanel(0, 0)));
        Assert.Contains(first, i => i is NoteItem);
        Assert.Equal(first, PlanAt(s, c, Active([])));
        Assert.Equal(first, PlanAt(s, c, Active([])));
        Assert.Equal(first, PlanAt(s, c, Active([])));
        Assert.Empty(PlanAt(s, c, Active([])));

        // The grey pill too.
        (s, c) = Make();
        var pill = Assert.Single(PlanAt(s, c, Active([], PendingPanel(0, 0))));
        Assert.Equal(pill, Assert.Single(PlanAt(s, c, Active([]))));
    }

    [Fact]
    public void A_new_panel_reading_replaces_the_held_one_and_is_not_blended_with_it()
    {
        var (s, c) = Make();
        PlanAt(s, c, Active([], ValidPanel(0, 0)));
        var plan = PlanAt(s, c, Active([], PendingPanel(0, 0)));
        Assert.IsType<PanelNoteItem>(Assert.Single(plan)); // no notes, top line or pill from the read before
    }

    [Fact]
    public void The_tag_and_the_panel_are_held_independently()
    {
        var (s, c) = Make();
        var first = PlanAt(s, c, Active([Ping(TagKind.Resource, "Iron", TagA)], ValidPanel(0, 0)));
        var tag = Assert.Single(first.OfType<FarTagItem>());
        var onlyPanel = PlanAt(s, c, Active([], ValidPanel(0, 0)));
        Assert.Equal(tag, Assert.Single(onlyPanel.OfType<FarTagItem>()));
        var onlyTag = PlanAt(s, c, Active([Ping(TagKind.Resource, "Iron", TagA)]));
        Assert.Equal(first.Where(i => i is not FarTagItem), onlyTag.Where(i => i is not FarTagItem));
    }
}
