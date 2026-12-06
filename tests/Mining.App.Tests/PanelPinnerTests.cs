using System.Windows;
using Mining.App.Overlay;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class PanelPinnerTests
{
    private const int W = 3840, H = 2160;
    private const string Mon = @"\\.\DISPLAY1|3840x2160";
    private const string Other = @"\\.\DISPLAY2|2560x1440";

    private sealed class Harness
    {
        public Settings Settings { get; } = new() { QualityThreshold = 800 };
        public int Saves { get; private set; }
        public bool Throw { get; set; }
        public PanelPinner Pinner { get; }

        public Harness(bool persist = true)
        {
            Pinner = new PanelPinner(persist
                ? s =>
                {
                    Saves++;
                    Assert.Same(Settings, s);
                    if (Throw)
                        throw new IOException("disk full");
                }
                : null);
        }

        /// <summary>One read through the pinner and the planner, as the overlay window does it.</summary>
        public IReadOnlyList<OverlayItem> Read(PanelView? panel, string monitor = Mon, int w = W, int h = H)
        {
            var state = Make.State(EngineStatus.Active, pings: [], panel: panel);
            var pin = Pinner.Update(state, Settings, monitor, w, h);
            return OverlayPlanner.Plan(state, Settings, w, h, pin: pin);
        }
    }

    /// <summary>A panel moved by (dx, dy) with <paramref name="rows"/> rows 20 px apart and an impossible badge.</summary>
    private static PanelView Panel(Kind kind, int dx = 0, int dy = 0, int rows = 3, int pitch = 20)
    {
        var composition = new List<CompositionRow>();
        var scu = new List<ScuRow>();
        for (var i = 0; i < rows; i++)
        {
            var b = new PixelRect(2400 + dx, 1100 + dy + i * pitch, 180 + i % 2, 10);
            var inert = i == rows - 1;
            composition.Add(inert ? new(50, "INERT MATERIALS", 0, b) : new(20, "BEXALITE (RAW)", 850, b));
            scu.Add(inert ? new("Inert", true, 50, 0, 5.0, b) : new("Bexalite", false, 20, 850, 2.0, b));
        }
        var reading = new PanelReading(new PixelRect(2380 + dx, 900 + dy, 400, 300), 20000, 10, 1, Badge.Impossible,
            new PixelRect(2400 + dx, 1000 + dy, 80, 14), kind == Kind.Unclear ? null : 10, kind == Kind.Unclear ? [] : composition, 0.9);
        var values = Enumerable.Repeat<string?>("163k", rows).ToList();
        return kind switch
        {
            Kind.Valid => new PanelView(reading, new PanelValidation(true, null), new PanelSummary(scu, scu[0]), values),
            Kind.Pending => new PanelView(reading, PanelView.PendingValidation, null, values.Select(_ => (string?)null).ToList(), null, Pending: true),
            _ => new PanelView(reading, new PanelValidation(false, "unclear"), null, []),
        };
    }

    private enum Kind { Valid, Pending, Unclear }

    private static IReadOnlyList<OverlayItem> PanelGroup(IReadOnlyList<OverlayItem> plan) =>
        plan.Where(i => i is NoteItem or QualityHighlightItem or TopLineItem or BadgePillItem or PanelNoteItem).ToList();

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(50, 0)]
    [InlineData(0, -50)]
    [InlineData(50, 50)]
    public void A_validated_pin_draws_every_panel_item_at_exactly_the_same_place_however_far_the_read_moves(int dx, int dy)
    {
        var h = new Harness();
        var first = PanelGroup(h.Read(Panel(Kind.Valid)));
        Assert.Contains(first, i => i is NoteItem);
        Assert.Contains(first, i => i is QualityHighlightItem);
        Assert.Contains(first, i => i is TopLineItem);
        Assert.Contains(first, i => i is BadgePillItem);
        Assert.Equal(1, h.Saves);

        var moved = PanelGroup(h.Read(Panel(Kind.Valid, dx, dy)));

        Assert.Equal(first, moved);
        Assert.Equal(1, h.Saves); // set once, never saved again

        // The grey pill of a later pending or unclear read sits on the pinned panel bounds, not the moved ones.
        var pill = Assert.IsType<PanelNoteItem>(Assert.Single(PanelGroup(h.Read(Panel(Kind.Unclear, dx, dy)))));
        Assert.Equal(new PixelRect(2380, 900, 400, 300), pill.Anchor);
        pill = Assert.IsType<PanelNoteItem>(Assert.Single(PanelGroup(h.Read(Panel(Kind.Pending, dx, dy)))));
        Assert.Equal(new PixelRect(2380, 900, 400, 300), pill.Anchor);
    }

    [Fact]
    public void The_first_validated_read_sets_the_pin_and_saves_it_for_the_monitor()
    {
        var h = new Harness();

        h.Read(Panel(Kind.Valid, 5, 7));

        var pin = h.Settings.PanelPins[Mon];
        Assert.Equal(new PixelRect(2385, 907, 400, 300), pin.Bounds);
        Assert.Equal(new PixelRect(2405, 1107, 181, 10), pin.FirstRow); // left-most row edge to right-most row edge
        Assert.Equal(20, pin.RowPitch);
        Assert.Equal(new PixelRect(2405, 1007, 80, 14), pin.Badge);
        Assert.Equal((W, H), (pin.FrameWidth, pin.FrameHeight));
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void A_pending_read_sets_the_pin_too()
    {
        var h = new Harness();

        h.Read(Panel(Kind.Pending));
        var notes = h.Read(Panel(Kind.Valid, 30, 30)).OfType<NoteItem>().ToList();

        Assert.Equal(new PixelRect(2380, 900, 400, 300), h.Settings.PanelPins[Mon].Bounds);
        Assert.Equal(1100, notes[0].Anchor.Y);
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Rows_past_the_pinned_ones_are_placed_by_the_pitch()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid, rows: 2, pitch: 22));

        var notes = h.Read(Panel(Kind.Valid, 3, 9, rows: 5, pitch: 25)).OfType<NoteItem>().ToList();

        Assert.Equal(5, notes.Count);
        Assert.Equal([1100, 1122, 1144, 1166, 1188], notes.Select(n => n.Anchor.Y));
        Assert.All(notes, n => Assert.Equal((2400, 181, 10), (n.Anchor.X, n.Anchor.Width, n.Anchor.Height)));
        var top = Assert.Single(h.Read(Panel(Kind.Valid, rows: 5)).OfType<TopLineItem>());
        Assert.Equal(new PixelRect(2400, 1100, 181, 4 * 22 + 10), top.Anchor);
    }

    [Fact]
    public void The_pitch_is_the_median_distance_between_row_tops()
    {
        var reading = Panel(Kind.Valid, rows: 4, pitch: 20);
        var rows = reading.Summary!.Rows.ToList();
        rows[2] = rows[2] with { Bounds = rows[2].Bounds with { Y = rows[2].Bounds.Y + 3 } }; // tops 1100, 1120, 1143, 1160
        var pin = PanelPinner.From(reading with { Summary = reading.Summary with { Rows = rows } });

        Assert.Equal(20, pin!.RowPitch);
    }

    [Fact]
    public void A_single_row_gets_a_pitch_from_its_height()
    {
        var pin = PanelPinner.From(Panel(Kind.Valid, rows: 1));

        Assert.True(pin!.RowPitch > pin.FirstRow!.Value.Height);
    }

    [Fact]
    public void A_one_row_pin_takes_the_measured_pitch_from_the_first_multi_row_read_once()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid, rows: 1));
        var guessed = h.Settings.PanelPins[Mon];
        Assert.True(guessed.PitchGuessed);
        Assert.Equal(1, h.Saves);

        // The first validated read with 2+ rows sets the real pitch, once; nothing else moves.
        var notes = h.Read(Panel(Kind.Valid, 7, 9, rows: 3, pitch: 24)).OfType<NoteItem>().ToList();
        Assert.Equal([1100, 1124, 1148], notes.Select(n => n.Anchor.Y));
        Assert.All(notes, n => Assert.Equal(2400, n.Anchor.X));
        var measured = h.Settings.PanelPins[Mon];
        Assert.Equal(guessed with { RowPitch = 24, PitchGuessed = false }, measured);
        Assert.Equal(2, h.Saves);

        // After that nothing changes it.
        notes = h.Read(Panel(Kind.Valid, -5, 3, rows: 3, pitch: 30)).OfType<NoteItem>().ToList();
        Assert.Equal([1100, 1124, 1148], notes.Select(n => n.Anchor.Y));
        Assert.Equal(measured, h.Settings.PanelPins[Mon]);
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void A_measured_pitch_is_never_replaced()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid, rows: 2, pitch: 22));
        Assert.False(h.Settings.PanelPins[Mon].PitchGuessed);

        h.Read(Panel(Kind.Valid, rows: 3, pitch: 26));

        Assert.Equal(22, h.Settings.PanelPins[Mon].RowPitch);
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Unclear_reads_set_a_temporary_pin_that_the_first_validated_read_replaces_once()
    {
        var h = new Harness();

        // Unclear only: the pill stays where the first unclear read put it; nothing is saved.
        var pill = Assert.IsType<PanelNoteItem>(Assert.Single(h.Read(Panel(Kind.Unclear, 40, 40))));
        Assert.Equal(new PixelRect(2420, 940, 400, 300), pill.Anchor);
        Assert.Equal(pill, Assert.Single(h.Read(Panel(Kind.Unclear, 45, 41))));
        Assert.Empty(h.Settings.PanelPins);
        Assert.Equal(0, h.Saves);

        // The first validated read replaces it, and is saved.
        var notes = h.Read(Panel(Kind.Valid)).OfType<NoteItem>().ToList();
        Assert.Equal(new PixelRect(2400, 1100, 181, 10), notes[0].Anchor);
        Assert.Equal(new PixelRect(2380, 900, 400, 300), h.Settings.PanelPins[Mon].Bounds);
        Assert.Equal(1, h.Saves);

        // Then it is fixed: neither unclear nor validated reads move it.
        pill = Assert.IsType<PanelNoteItem>(Assert.Single(h.Read(Panel(Kind.Unclear, 40, 40))));
        Assert.Equal(new PixelRect(2380, 900, 400, 300), pill.Anchor);
        Assert.Equal(notes, h.Read(Panel(Kind.Valid, -12, 33)).OfType<NoteItem>());
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void The_pin_maps_to_another_frame_size()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid));

        var pin = h.Pinner.Current(h.Settings, Mon, 1920, 1080)!;
        Assert.Equal(new PixelRect(1190, 450, 200, 150), pin.Bounds);
        Assert.Equal(new PixelRect(1200, 550, 90, 5), pin.FirstRow); // 181 x 0.5 = 90.5, rounded to even
        Assert.Equal(10, pin.RowPitch);
        Assert.Equal(new PixelRect(1200, 500, 40, 7), pin.Badge);
        Assert.Equal((1920, 1080), (pin.FrameWidth, pin.FrameHeight));

        // A read on the smaller frame is drawn from the mapped pin, and does not re-pin.
        var notes = h.Read(Panel(Kind.Valid, 500, 500), Mon, 1920, 1080).OfType<NoteItem>().ToList();
        Assert.Equal([550, 560, 570], notes.Select(n => n.Anchor.Y));
        Assert.Equal(1, h.Saves);
        Assert.Equal((W, H), (h.Settings.PanelPins[Mon].FrameWidth, h.Settings.PanelPins[Mon].FrameHeight));
    }

    [Fact]
    public void Each_monitor_keeps_its_own_pin()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid), Mon);
        h.Read(Panel(Kind.Valid, 100, -100), Other);

        Assert.Equal(2380, h.Settings.PanelPins[Mon].Bounds.X);
        Assert.Equal(2480, h.Settings.PanelPins[Other].Bounds.X);
        Assert.Equal(1100, h.Read(Panel(Kind.Valid, 7, 7), Mon).OfType<NoteItem>().First().Anchor.Y);
        Assert.Equal(1000, h.Read(Panel(Kind.Valid, 7, 7), Other).OfType<NoteItem>().First().Anchor.Y);
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void A_saved_pin_is_used_from_the_first_read_of_a_new_session()
    {
        var h = new Harness();
        h.Settings.PanelPins[Mon] = new PanelPin(new PixelRect(100, 200, 300, 400), new PixelRect(120, 500, 150, 10), 30,
            new PixelRect(120, 300, 60, 12), W, H);

        var notes = h.Read(Panel(Kind.Valid)).OfType<NoteItem>().ToList();

        Assert.Equal([500, 530, 560], notes.Select(n => n.Anchor.Y));
        Assert.Equal(new PixelRect(120, 300, 60, 12), Assert.Single(h.Read(Panel(Kind.Valid)).OfType<BadgePillItem>()).Anchor);
        Assert.Equal(0, h.Saves);
    }

    [Fact]
    public void A_pin_without_a_badge_takes_the_first_one_read_once()
    {
        var h = new Harness();
        var noBadge = Panel(Kind.Valid);
        noBadge = noBadge with { Reading = noBadge.Reading with { BadgeBounds = default } };
        h.Read(noBadge);
        Assert.Null(h.Settings.PanelPins[Mon].Badge);

        h.Read(Panel(Kind.Valid, 3, 4));
        h.Read(Panel(Kind.Valid, 60, 60));

        Assert.Equal(new PixelRect(2403, 1004, 80, 14), h.Settings.PanelPins[Mon].Badge);
        Assert.Equal(new PixelRect(2380, 900, 400, 300), h.Settings.PanelPins[Mon].Bounds); // the rest never moves
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void Forgetting_a_monitor_lets_the_next_validated_read_pin_it_again()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Unclear, 9, 9), Other); // a temporary pin elsewhere
        h.Read(Panel(Kind.Valid));
        h.Settings.PanelPins.Remove(Mon); // what edit mode's reset does in settings
        h.Pinner.Forget(Mon);

        h.Read(Panel(Kind.Valid, 50, 50));

        Assert.Equal(2430, h.Settings.PanelPins[Mon].Bounds.X);
        Assert.Equal(2389, Assert.IsType<PanelNoteItem>(Assert.Single(h.Read(Panel(Kind.Unclear), Other))).Anchor.X);
    }

    [Fact]
    public void Without_saving_pins_live_for_the_session_only()
    {
        var h = new Harness(persist: false);
        var first = PanelGroup(h.Read(Panel(Kind.Valid)));

        Assert.Equal(first, PanelGroup(h.Read(Panel(Kind.Valid, 20, 20))));
        Assert.Empty(h.Settings.PanelPins);

        h.Pinner.ForgetAll();
        Assert.Equal(1120, h.Read(Panel(Kind.Valid, 20, 20)).OfType<NoteItem>().First().Anchor.Y);
    }

    [Fact]
    public void A_save_that_throws_keeps_the_pin_in_memory_and_reports_once()
    {
        var h = new Harness { Throw = true };
        var failures = new List<string>();
        h.Pinner.SaveFailed += failures.Add;

        var first = PanelGroup(h.Read(Panel(Kind.Valid)));
        Assert.Equal(first, PanelGroup(h.Read(Panel(Kind.Valid, 50, 0))));

        Assert.Contains("disk full", Assert.Single(failures));
        Assert.True(h.Settings.PanelPins.ContainsKey(Mon));
    }

    [Fact]
    public void Nothing_panel_related_is_drawn_without_a_panel_and_an_inactive_state_changes_no_pin()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid));

        Assert.Empty(h.Read(null));
        var inactive = Make.State(EngineStatus.GameNotFocused, panel: Panel(Kind.Valid, 80, 80));
        h.Pinner.Update(inactive, h.Settings, Other, W, H);
        Assert.False(h.Settings.PanelPins.ContainsKey(Other));
    }

    [Fact]
    public void A_corrupt_pin_in_settings_is_ignored_and_replaced_by_the_next_read()
    {
        var h = new Harness();
        h.Settings.PanelPins[Mon] = new PanelPin(new PixelRect(1, 1, 0, 0), null, 0, null, 0, 0);

        var notes = h.Read(Panel(Kind.Valid)).OfType<NoteItem>().ToList();

        Assert.Equal(1100, notes[0].Anchor.Y);
        Assert.True(h.Settings.PanelPins[Mon].IsUsable);
    }

    [Fact]
    public void Far_tags_still_follow_their_measured_bounds()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid));
        var tag = new PixelRect(1000, 400, 40, 12);
        var state = Make.State(EngineStatus.Active, pings: [new PingView(new PingResult(PingState.Match, tag, 3200, [], "3200"),
            new TagView(TagKind.Resource, "Iron"))], panel: Panel(Kind.Valid));
        var pin = h.Pinner.Update(state, h.Settings, Mon, W, H);

        Assert.Equal(tag, Assert.Single(OverlayPlanner.Plan(state, h.Settings, W, H, pin: pin).OfType<FarTagItem>()).Anchor);
    }

    [Fact]
    public void Edit_mode_offsets_still_move_the_pinned_items()
    {
        var h = new Harness();
        h.Read(Panel(Kind.Valid));
        var note = h.Read(Panel(Kind.Valid, 50, 50)).OfType<NoteItem>().First();
        var size = new Size(100, 20);

        var plain = OverlayMath.Place(note.Anchor, h.Settings.LayoutFor(Mon, OverlayElements.CloseNotes), 1, size, Placement.RightOfRows);
        var edit = new EditMode(() => h.Settings, _ => { }, Mon);
        edit.Drag(OverlayElements.CloseNotes, 30, -12);
        var moved = OverlayMath.Place(note.Anchor, h.Settings.LayoutFor(Mon, OverlayElements.CloseNotes), 1, size, Placement.RightOfRows);

        Assert.Equal((plain.X + 30, plain.Y - 12), (moved.X, moved.Y));
        Assert.True(h.Settings.PanelPins.ContainsKey(Mon), "moving an element keeps the pin");
    }
}
