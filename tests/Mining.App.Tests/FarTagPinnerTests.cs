using System.Windows;
using System.Windows.Media;
using Mining.App.Overlay;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class FarTagPinnerTests
{
    private const int W = 3840, H = 2160;
    private const string Mon = @"\\.\DISPLAY1|3840x2160";
    private const string Other = @"\\.\DISPLAY2|2560x1440";
    private static readonly PixelRect At = new(1800, 1000, 36, 14);

    private sealed class Harness
    {
        public Settings Settings { get; } = new();
        public int Saves { get; private set; }
        public bool Throw { get; set; }
        public FarTagPinner Pinner { get; }

        public Harness(bool persist = true)
        {
            Pinner = new FarTagPinner(persist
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
        public IReadOnlyList<FarTagItem> Read(IReadOnlyList<PingView> pings, string monitor = Mon, int w = W, int h = H)
        {
            var state = Make.State(EngineStatus.Active, pings: pings);
            var pin = Pinner.Update(state, Settings, monitor, w, h);
            return OverlayPlanner.Plan(state, Settings, w, h, tagPin: pin).OfType<FarTagItem>().ToList();
        }
    }

    private static PingView Ping(TagKind kind, string text, PixelRect bounds, int? number = 3200, PingState state = PingState.Match) =>
        new(new PingResult(state, bounds, number, [], number?.ToString(System.Globalization.CultureInfo.InvariantCulture)), new TagView(kind, text));

    private static PingView Unsure(PixelRect bounds) => Ping(TagKind.Unsure, "Reading…", bounds, null, PingState.Unclear);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, -1)]
    [InlineData(500, 0)]
    [InlineData(-500, 300)]
    public void The_first_read_tag_pins_and_later_reads_draw_at_exactly_the_same_place(int dx, int dy)
    {
        var h = new Harness();
        var first = Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At)]));
        Assert.Equal(At, first.Anchor);
        Assert.Equal(new FarTagPin(At, W, H), h.Settings.FarTagPins[Mon]);
        Assert.Equal(1, h.Saves);

        var moved = Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At with { X = At.X + dx, Y = At.Y + dy })]));

        Assert.Equal(first, moved);
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Text_and_colour_come_from_the_live_read_the_place_does_not()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        var orange = Color.FromRgb(200, 110, 40);

        var state = Make.State(EngineStatus.Active, pings: [Ping(TagKind.Target, "Gold", At with { X = 200, Y = 300 }, 1700)]);
        var gold = Assert.Single(OverlayPlanner.Plan(state, h.Settings, W, H, orange, tagPin: h.Pinner.Update(state, h.Settings, Mon, W, H))
            .OfType<FarTagItem>());

        Assert.Equal(At, gold.Anchor);
        Assert.Equal("Gold", gold.Style.Text);
        Assert.Equal(FarTagStyle.For(new TagView(TagKind.Target, "Gold"), orange, rarityColour: true), gold.Style);
    }

    [Fact]
    public void A_ship_group_is_never_drawn_in_the_pop_up_and_never_pins()
    {
        var h = new Harness();
        var ship = Ping(TagKind.Ship, "Ship", new PixelRect(476, 938, 291, 31), null, PingState.Ship);

        Assert.Empty(h.Read([ship]));
        Assert.Empty(h.Settings.FarTagPins);
        Assert.Equal(0, h.Saves);

        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        Assert.Empty(h.Read([ship]));
        // A ship group listed first does not take the slot from the number behind it.
        Assert.Equal("Iron", Assert.Single(h.Read([ship, Ping(TagKind.Resource, "Iron", At)])).Style.Text);
    }

    [Theory]
    [InlineData(TagKind.Salvage, PingState.Salvage, "SALVAGE")]
    public void A_salvage_tag_never_sets_the_pin_and_is_drawn_where_it_is_until_a_number_pins(TagKind kind, PingState state, string text)
    {
        var h = new Harness();
        var wide = new PixelRect(600, 700, 200, 90);

        var first = Assert.Single(h.Read([Ping(kind, "Salvage", wide, kind == TagKind.Salvage ? 4000 : null, state)]));
        Assert.Equal((text, wide), (first.Style.Text, first.Anchor)); // drawn at its measured place for that read only
        Assert.Empty(h.Settings.FarTagPins);
        Assert.Equal(0, h.Saves);
        Assert.Null(h.Pinner.Current(h.Settings, Mon, W, H));

        var moved = wide with { X = 900 };
        Assert.Equal(moved, Assert.Single(h.Read([Ping(kind, "Salvage", moved, kind == TagKind.Salvage ? 4000 : null, state)])).Anchor);
        Assert.Empty(h.Settings.FarTagPins);

        // The first read number pins; after that the ship or salvage tag is drawn at the pin too.
        Assert.Equal(At, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At)])).Anchor);
        Assert.Equal(new FarTagPin(At, W, H), h.Settings.FarTagPins[Mon]);
        Assert.Equal(At, Assert.Single(h.Read([Ping(kind, "Salvage", wide, kind == TagKind.Salvage ? 4000 : null, state)])).Anchor);
        Assert.Equal(1, h.Saves);
    }

    [Theory]
    [InlineData(TagKind.Resource)]
    [InlineData(TagKind.Target)]
    [InlineData(TagKind.Complex)]
    [InlineData(TagKind.ComplexTarget)]
    [InlineData(TagKind.NoMatch)]
    public void Every_number_read_kind_sets_the_pin(TagKind kind)
    {
        var h = new Harness();
        h.Read([Ping(kind, "x", At, 3200, kind == TagKind.NoMatch ? PingState.NoMatch : PingState.Match)]);

        Assert.Equal(At, h.Settings.FarTagPins[Mon].Anchor);
    }

    [Fact]
    public void A_number_kind_without_a_number_does_not_pin()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At, null)]);

        Assert.Empty(h.Settings.FarTagPins);
    }

    [Fact]
    public void Of_two_read_tags_only_the_first_nearest_the_centre_is_drawn()
    {
        var h = new Harness();
        var tag = Assert.Single(h.Read([Ping(TagKind.Target, "Gold", At), Ping(TagKind.Resource, "Iron", new PixelRect(400, 300, 36, 14))]));

        Assert.Equal(("Gold", At), (tag.Style.Text, tag.Anchor));
    }

    [Fact]
    public void Reading_is_drawn_where_it_is_until_a_number_pins_then_at_the_pin()
    {
        var h = new Harness();
        var near = new PixelRect(100, 100, 36, 14);
        var reading = Assert.Single(h.Read([Unsure(near)]));
        Assert.Equal(("Reading…", near), (reading.Style.Text, reading.Anchor));
        Assert.Equal(near with { X = 300 }, Assert.Single(h.Read([Unsure(near with { X = 300 })])).Anchor);
        Assert.Empty(h.Settings.FarTagPins);

        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        reading = Assert.Single(h.Read([Unsure(new PixelRect(3000, 1500, 36, 14))]));

        Assert.Equal(("Reading…", At), (reading.Style.Text, reading.Anchor));
        Assert.Equal(At, h.Settings.FarTagPins[Mon].Anchor);
    }

    [Fact]
    public void The_pin_maps_to_another_frame_size()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)]);

        Assert.Equal(new PixelRect(900, 500, 18, 7), h.Pinner.Current(h.Settings, Mon, 1920, 1080));
        Assert.Equal(new PixelRect(900, 500, 18, 7), Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", new PixelRect(5, 5, 18, 7))], Mon, 1920, 1080)).Anchor);
        Assert.Equal(new FarTagPin(At, W, H), h.Settings.FarTagPins[Mon]);
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Each_monitor_keeps_its_own_pin()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)], Mon);
        var elsewhere = new PixelRect(1000, 600, 36, 14);
        h.Read([Ping(TagKind.Resource, "Iron", elsewhere)], Other);

        Assert.Equal(At, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", elsewhere)], Mon)).Anchor);
        Assert.Equal(elsewhere, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At)], Other)).Anchor);
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void A_saved_pin_is_used_from_the_first_read_of_a_new_session()
    {
        var h = new Harness();
        h.Settings.FarTagPins[Mon] = new FarTagPin(new PixelRect(100, 200, 40, 16), W, H);

        Assert.Equal(new PixelRect(100, 200, 40, 16), Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At)])).Anchor);
        Assert.Equal(0, h.Saves);
    }

    [Fact]
    public void A_corrupt_pin_in_settings_is_ignored_and_replaced()
    {
        var h = new Harness();
        h.Settings.FarTagPins[Mon] = new FarTagPin(new PixelRect(1, 1, 0, 5), 0, H);

        Assert.Equal(At, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At)])).Anchor);
        Assert.True(h.Settings.FarTagPins[Mon].IsUsable);
    }

    [Fact]
    public void Forgetting_lets_the_next_read_tag_pin_again()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        var edit = new EditMode(() => h.Settings, _ => { }, Mon);

        Assert.True(edit.Reset(OverlayElements.FarTag));
        h.Pinner.Forget(Mon);
        var next = new PixelRect(700, 700, 36, 14);

        Assert.Equal(next, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", next)])).Anchor);
        Assert.Equal(next, h.Settings.FarTagPins[Mon].Anchor);
    }

    [Fact]
    public void Edit_mode_offsets_and_scale_still_apply_on_top_of_the_pin()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        var tag = Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At with { X = 3000 })]));
        var size = new Size(60, 21);
        var plain = OverlayMath.Place(tag.Anchor, h.Settings.LayoutFor(Mon, OverlayElements.FarTag), 1, size, Placement.CenteredAbove);

        var edit = new EditMode(() => h.Settings, _ => { }, Mon);
        edit.Drag(OverlayElements.FarTag, -40, 25);
        var moved = OverlayMath.Place(tag.Anchor, h.Settings.LayoutFor(Mon, OverlayElements.FarTag), 1, size, Placement.CenteredAbove);

        Assert.Equal((plain.X - 40, plain.Y + 25), (moved.X, moved.Y));
        Assert.True(h.Settings.FarTagPins.ContainsKey(Mon), "moving the tag keeps the pin");
    }

    [Fact]
    public void Without_saving_pins_live_for_the_session_only()
    {
        var h = new Harness(persist: false);
        h.Read([Ping(TagKind.Resource, "Iron", At)]);

        Assert.Equal(At, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At with { X = 50 })])).Anchor);
        Assert.Empty(h.Settings.FarTagPins);
        h.Pinner.ForgetAll();
        Assert.Equal(At with { X = 50 }, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At with { X = 50 })])).Anchor);
    }

    [Fact]
    public void A_save_that_throws_keeps_the_pin_in_memory_and_reports_once()
    {
        var h = new Harness { Throw = true };
        var failures = new List<string>();
        h.Pinner.SaveFailed += failures.Add;

        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        Assert.Equal(At, Assert.Single(h.Read([Ping(TagKind.Resource, "Iron", At with { X = 9 })])).Anchor);

        Assert.Contains("disk full", Assert.Single(failures));
    }

    [Fact]
    public void Settings_copies_keep_the_pins_and_a_save_drops_unusable_ones()
    {
        var s = new Settings();
        s.FarTagPins["good"] = new FarTagPin(At, W, H);
        s.FarTagPins["flat"] = new FarTagPin(At with { Height = 0 }, W, H);
        s.FarTagPins["null"] = null!;

        Assert.Equal(3, Mining.App.Services.SettingsCopy.Clone(s).FarTagPins.Count);
        var hub = new Mining.App.Services.SettingsHub(new Settings(), _ => { });
        foreach (var (key, pin) in s.FarTagPins)
            hub.Live.FarTagPins[key] = pin;
        hub.Save(hub.Live);

        Assert.Equal(["good"], hub.Snapshot().FarTagPins.Keys);
    }

    [Fact]
    public void An_inactive_state_sets_no_pin()
    {
        var h = new Harness();
        h.Pinner.Update(Make.State(EngineStatus.GameNotFocused, pings: [Ping(TagKind.Resource, "Iron", At)]), h.Settings, Mon, W, H);

        Assert.Empty(h.Settings.FarTagPins);
    }

    [Fact]
    public void Edit_mode_sample_draws_the_far_tag_at_the_pin()
    {
        var h = new Harness();
        h.Read([Ping(TagKind.Resource, "Iron", At)]);
        var memory = new HudAnchorMemory();
        memory.Remember(Make.State(EngineStatus.Active, pings: [Ping(TagKind.Resource, "Iron", new PixelRect(3000, 300, 36, 14))]), W, H);
        var sample = SampleOverlayState.Create(W, H, 1.0, memory);

        var tag = Assert.Single(OverlayPlanner.Plan(sample, h.Settings, W, H, tagPin: h.Pinner.Current(h.Settings, Mon, W, H)).OfType<FarTagItem>());

        Assert.Equal(At, tag.Anchor);
    }
}
