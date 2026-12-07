using Mining.App.Overlay;
using Mining.App.Services;
using Mining.Core.Config;
using Mining.Core.Pipeline;

namespace Mining.App.Tests;

public class EditModeTests
{
    private const string Key = @"\\.\DISPLAY1|3840x2160";
    private const string Other = @"\\.\DISPLAY2|2560x1440";

    private sealed class Harness
    {
        public Settings Settings { get; } = new();
        public int Saves { get; private set; }
        public bool Throw { get; set; }

        public EditMode Edit(string key = Key) => new(() => Settings, s =>
        {
            Saves++;
            Assert.Same(Settings, s);
            if (Throw)
                throw new IOException("disk full");
        }, key);

        public ElementLayout Layout(string element, string key = Key) => Settings.LayoutFor(key, element);
    }

    // ---- the brief's tests

    [Fact]
    public void Drag_is_clamped_to_1200_px_and_saves()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Drag(OverlayElements.FarTag, 5000, -5000);

        Assert.Equal(new ElementLayout(1.0, 1200, -1200), h.Layout(OverlayElements.FarTag));
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Drag_moves_an_item_far_to_the_right_on_a_wide_screen()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Drag(OverlayElements.CloseNotes, 800, 0); // beyond the old 200 px limit

        Assert.Equal(new ElementLayout(1.0, 800, 0), h.Layout(OverlayElements.CloseNotes));
    }

    [Fact]
    public void Scale_multiplies_and_is_clamped_at_three()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Scale(OverlayElements.TopLine, 1.5);
        Assert.Equal(1.5, h.Layout(OverlayElements.TopLine).Scale);
        edit.Scale(OverlayElements.TopLine, 4.0);

        Assert.Equal(3.0, h.Layout(OverlayElements.TopLine).Scale);
    }

    [Fact]
    public void Scale_is_clamped_at_three_quarters()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Scale(OverlayElements.BreakPill, 0.5);

        Assert.Equal(0.75, h.Layout(OverlayElements.BreakPill).Scale);
    }

    [Fact]
    public void Reset_restores_the_default_layout()
    {
        var h = new Harness();
        var edit = h.Edit();
        edit.Drag(OverlayElements.CloseNotes, 30, 40);
        edit.Scale(OverlayElements.CloseNotes, 1.5);

        edit.Reset(OverlayElements.CloseNotes);

        Assert.Equal(new ElementLayout(), h.Layout(OverlayElements.CloseNotes));
        Assert.DoesNotContain(Settings.LayoutKey(Key, OverlayElements.CloseNotes), h.Settings.Layouts.Keys);
        Assert.Equal(3, h.Saves);
    }

    private static readonly PanelPin Pin = new(new Mining.Core.Reading.PixelRect(2380, 900, 400, 300),
        new Mining.Core.Reading.PixelRect(2400, 1100, 182, 10), 20, null, 3840, 2160);

    [Theory]
    [InlineData(OverlayElements.CloseNotes)]
    [InlineData(OverlayElements.TopLine)]
    [InlineData(OverlayElements.BreakPill)]
    public void Resetting_a_panel_element_clears_the_panel_pin_of_that_monitor_only(string element)
    {
        var h = new Harness();
        h.Settings.PanelPins[Key] = Pin;
        h.Settings.PanelPins[Other] = Pin;
        var edit = h.Edit();
        edit.Drag(element, 10, 10);

        Assert.True(edit.Reset(element));

        Assert.False(h.Settings.PanelPins.ContainsKey(Key));
        Assert.True(h.Settings.PanelPins.ContainsKey(Other));
        Assert.Equal(new ElementLayout(), h.Layout(element));
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void Resetting_the_far_tag_clears_the_far_tag_pin_of_that_monitor_only()
    {
        var h = new Harness();
        var tag = new FarTagPin(new Mining.Core.Reading.PixelRect(1800, 1000, 36, 14), 3840, 2160);
        h.Settings.FarTagPins[Key] = tag;
        h.Settings.FarTagPins[Other] = tag;
        h.Settings.PanelPins[Key] = Pin;

        Assert.True(h.Edit().Reset(OverlayElements.FarTag));

        Assert.False(h.Settings.FarTagPins.ContainsKey(Key));
        Assert.True(h.Settings.FarTagPins.ContainsKey(Other));
        Assert.True(h.Settings.PanelPins.ContainsKey(Key));
    }

    [Fact]
    public void Resetting_a_panel_element_keeps_the_far_tag_pin()
    {
        var h = new Harness();
        h.Settings.FarTagPins[Key] = new FarTagPin(new Mining.Core.Reading.PixelRect(1800, 1000, 36, 14), 3840, 2160);

        h.Edit().Reset(OverlayElements.CloseNotes);

        Assert.True(h.Settings.FarTagPins.ContainsKey(Key));
    }

    [Fact]
    public void Resetting_the_far_tag_keeps_the_panel_pin()
    {
        var h = new Harness();
        h.Settings.PanelPins[Key] = Pin;

        Assert.False(h.Edit().Reset(OverlayElements.FarTag));

        Assert.True(h.Settings.PanelPins.ContainsKey(Key));
    }

    [Fact]
    public void Panel_elements_are_the_notes_top_line_and_badge_pill()
    {
        Assert.True(EditMode.IsPanelElement(OverlayElements.CloseNotes));
        Assert.True(EditMode.IsPanelElement(OverlayElements.TopLine));
        Assert.True(EditMode.IsPanelElement(OverlayElements.BreakPill));
        Assert.False(EditMode.IsPanelElement(OverlayElements.FarTag));
        Assert.False(EditMode.IsPanelElement(null!));
    }

    [Fact]
    public void Two_monitor_keys_keep_their_own_layouts()
    {
        var h = new Harness();
        var first = h.Edit(Key);
        var second = h.Edit(Other);

        first.Drag(OverlayElements.FarTag, 10, 20);
        second.Drag(OverlayElements.FarTag, -50, 5);
        second.Scale(OverlayElements.FarTag, 1.25);

        Assert.Equal(new ElementLayout(1.0, 10, 20), h.Layout(OverlayElements.FarTag, Key));
        Assert.Equal(new ElementLayout(1.25, -50, 5), h.Layout(OverlayElements.FarTag, Other));
    }

    [Fact]
    public void Toggle_twice_returns_to_inactive()
    {
        var edit = new Harness().Edit();
        Assert.False(edit.Active);

        edit.Toggle();
        Assert.True(edit.Active);
        edit.Toggle();
        Assert.False(edit.Active);
    }

    // ---- extras

    [Fact]
    public void Drag_clamps_both_axes_from_an_existing_offset_and_accumulates()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Drag(OverlayElements.FarTag, 150, -150);
        edit.Drag(OverlayElements.FarTag, 30, -30);
        Assert.Equal(new ElementLayout(1.0, 180, -180), h.Layout(OverlayElements.FarTag));

        edit.Drag(OverlayElements.FarTag, -5000, 5000);
        Assert.Equal(new ElementLayout(1.0, -1200, 1200), h.Layout(OverlayElements.FarTag));

        edit.Drag(OverlayElements.FarTag, int.MaxValue, int.MinValue);
        Assert.Equal(new ElementLayout(1.0, 1200, -1200), h.Layout(OverlayElements.FarTag));
    }

    [Fact]
    public void Scale_keeps_the_offset()
    {
        var h = new Harness();
        var edit = h.Edit();
        edit.Drag(OverlayElements.TopLine, 12, -7);

        edit.Scale(OverlayElements.TopLine, 1.2);

        Assert.Equal(new ElementLayout(1.2, 12, -7), h.Layout(OverlayElements.TopLine));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(0.0)]
    [InlineData(-1.5)]
    public void A_bad_scale_factor_changes_nothing_and_saves_nothing(double factor)
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Scale(OverlayElements.FarTag, factor);

        Assert.Equal(new ElementLayout(), h.Layout(OverlayElements.FarTag));
        Assert.Equal(0, h.Saves);
        Assert.All(h.Settings.Layouts.Values, l => Assert.True(double.IsFinite(l.Scale)));
    }

    [Fact]
    public void A_save_that_throws_keeps_the_change_in_memory_and_reports_it()
    {
        var h = new Harness { Throw = true };
        var edit = h.Edit();
        var failures = new List<string>();
        edit.SaveFailed += failures.Add;

        edit.Drag(OverlayElements.FarTag, 40, -30);
        edit.Scale(OverlayElements.FarTag, 1.5);

        Assert.Equal(new ElementLayout(1.5, 40, -30), h.Layout(OverlayElements.FarTag));
        Assert.Equal(2, failures.Count);
        Assert.All(failures, f => Assert.Contains("disk full", f));
    }

    [Fact]
    public void A_save_that_throws_through_the_settings_hub_still_publishes_the_layout()
    {
        var hub = new SettingsHub(new Settings(), _ => throw new UnauthorizedAccessException("read-only"));
        var edit = new EditMode(() => hub.Live, hub.Save, Key);
        string? failure = null;
        edit.SaveFailed += m => failure = m;

        edit.Drag(OverlayElements.BreakPill, -25, 60);

        Assert.Contains("read-only", failure);
        Assert.Equal(new ElementLayout(1.0, -25, 60), hub.Live.LayoutFor(Key, OverlayElements.BreakPill));
        Assert.Equal(new ElementLayout(1.0, -25, 60), hub.Snapshot().LayoutFor(Key, OverlayElements.BreakPill));
    }

    [Fact]
    public void Leaving_edit_mode_saves()
    {
        var h = new Harness();
        var edit = h.Edit();

        edit.Toggle();
        Assert.Equal(0, h.Saves);
        edit.Toggle();
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public void Leaving_with_a_failing_save_still_leaves()
    {
        var h = new Harness { Throw = true };
        var edit = h.Edit();
        var failures = 0;
        edit.SaveFailed += _ => failures++;

        edit.Toggle();
        edit.Toggle();

        Assert.False(edit.Active);
        Assert.Equal(1, failures);
    }

    [Fact]
    public void Changing_monitor_switches_the_layout_that_is_edited()
    {
        var h = new Harness();
        var edit = h.Edit(Key);

        edit.Drag(OverlayElements.FarTag, 10, 10);
        edit.Monitor = Other;
        edit.Drag(OverlayElements.FarTag, -5, 0);

        Assert.Equal(Other, edit.Monitor);
        Assert.Equal(new ElementLayout(1.0, 10, 10), h.Layout(OverlayElements.FarTag, Key));
        Assert.Equal(new ElementLayout(1.0, -5, 0), h.Layout(OverlayElements.FarTag, Other));
    }

    [Fact]
    public void Unknown_elements_are_rejected()
    {
        var edit = new Harness().Edit();

        Assert.Throws<ArgumentException>(() => edit.Drag("nope", 1, 1));
        Assert.Throws<ArgumentException>(() => edit.Scale("nope", 1.1));
        Assert.Throws<ArgumentException>(() => edit.Reset("nope"));
    }

    [Fact]
    public void Monitor_key_is_stable_and_tells_sizes_apart()
    {
        Assert.Equal(@"\\.\DISPLAY1|3840x2160", MonitorKey.For(@"\\.\DISPLAY1", 3840, 2160));
        Assert.Equal(MonitorKey.For(@"\\.\DISPLAY1", 3840, 2160), MonitorKey.For(@"\\.\DISPLAY1", 3840, 2160));
        Assert.NotEqual(MonitorKey.For(@"\\.\DISPLAY1", 3840, 2160), MonitorKey.For(@"\\.\DISPLAY1", 2560, 1440));
        Assert.NotEqual(MonitorKey.For(@"\\.\DISPLAY1", 3840, 2160), MonitorKey.For(@"\\.\DISPLAY2", 3840, 2160));
        Assert.Equal("unknown|1920x1080", MonitorKey.For("  ", 1920, 1080));
        Assert.Equal("unknown|1920x1080", MonitorKey.For(null!, 1920, 1080));
    }

    [Fact]
    public void Sample_state_draws_every_element()
    {
        var state = SampleOverlayState.Create(3840, 2160, 1.0);
        var plan = OverlayPlanner.Plan(state, new Settings(), 3840, 2160);

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.Contains(plan, i => i is FarTagItem);
        Assert.Contains(plan, i => i is NoteItem);
        Assert.Contains(plan, i => i is TopLineItem);
        Assert.Contains(plan, i => i is BreakPillItem);
    }

    [Theory]
    [InlineData(1920, 1080, 0.5)]
    [InlineData(800, 600, 1.0)]
    public void Sample_state_fits_inside_any_frame(int w, int h, double ui)
    {
        var plan = OverlayPlanner.Plan(SampleOverlayState.Create(w, h, ui), new Settings(), w, h);

        Assert.Contains(plan, i => i is FarTagItem);
        Assert.Contains(plan, i => i is TopLineItem);
        Assert.Contains(plan, i => i is BreakPillItem);
    }

    [Fact]
    public void Edit_demo_parses_with_replay_only()
    {
        Assert.True(AppOptions.Parse(["--replay", "x", "--edit-demo"]).EditDemo);
        Assert.True(AppOptions.Parse(["--replay", "x", "--edit-demo"]).OverlayDebug);
        Assert.False(AppOptions.Parse(["--replay", "x"]).EditDemo);
        Assert.NotNull(AppOptions.Parse(["--edit-demo"]).Error);
    }
}
