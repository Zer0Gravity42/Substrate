using Mining.App.Overlay;
using Mining.App.Services;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class HudAnchorMemoryTests
{
    private static readonly PixelRect Tag = new(1800, 1000, 36, 14);
    private static readonly PixelRect Panel = new(2386, 911, 219, 417);
    private static readonly PixelRect Badge = new(2400, 1045, 60, 10);
    private static readonly PixelRect[] Rows = [new(2399, 1085, 180, 10), new(2399, 1132, 176, 10), new(2399, 1150, 182, 10)];

    private static PingView Ping(PixelRect bounds, TagKind kind = TagKind.Resource) =>
        new(new PingResult(PingState.Match, bounds, 3200, [], "3200"), new TagView(kind, "Bexalite"));

    private static PanelView PanelOf(IReadOnlyList<PixelRect> rows, PixelRect bounds, PixelRect badge, bool valid = true, bool pending = false)
    {
        var read = rows.Select((r, i) => new CompositionRow(30, $"ORE {i}", 500, r)).ToList();
        var reading = new PanelReading(bounds, 20000, 10, 1, Core.Reading.Badge.Easy, badge, 10, read, 0.9);
        var summary = valid && !pending
            ? new PanelSummary(read.Select(r => new ScuRow("Iron", false, r.Percent, r.Quality, 3.0, r.Bounds)).ToList(), null)
            : null;
        return new PanelView(reading, new PanelValidation(valid && !pending, valid ? null : "bad"), summary, read.Select(_ => (string?)null).ToList(),
            Pending: pending);
    }

    private static OverlayState Real(PingView? ping = null, PanelView? panel = null) =>
        Make.State(EngineStatus.Active, pings: ping is null ? [] : [ping], panel: panel);

    private static HudAnchorMemory Remembering(int w = 3840, int h = 2160)
    {
        var memory = new HudAnchorMemory();
        memory.Remember(Real(Ping(Tag), PanelOf(Rows, Panel, Badge)), w, h);
        return memory;
    }

    [Fact]
    public void Sample_sits_on_the_remembered_anchors()
    {
        var sample = SampleOverlayState.Create(3840, 2160, 1.0, Remembering());

        Assert.Equal(Tag, Assert.Single(sample.Pings).Result.Bounds);
        var panel = Assert.IsType<PanelView>(sample.Panel);
        Assert.Equal(Rows, panel.Reading.Rows.Select(r => r.Bounds).ToArray());
        Assert.Equal(Rows, panel.Summary!.Rows.Select(r => r.Bounds).ToArray());
        Assert.Equal(Badge, panel.Reading.BadgeBounds);
        Assert.Equal(Panel, panel.Reading.Bounds);
    }

    [Fact]
    public void Sample_at_another_frame_size_maps_the_anchors_by_fraction()
    {
        var sample = SampleOverlayState.Create(1920, 1080, 0.5, Remembering());

        static PixelRect Half(PixelRect r) => new((int)Math.Round(r.X / 2.0), (int)Math.Round(r.Y / 2.0),
            (int)Math.Round(r.Width / 2.0), (int)Math.Round(r.Height / 2.0));
        Assert.Equal(Half(Tag), sample.Pings[0].Result.Bounds);
        Assert.Equal(Rows.Select(Half).ToArray(), sample.Panel!.Reading.Rows.Select(r => r.Bounds).ToArray());
        Assert.Equal(Half(Badge), sample.Panel.Reading.BadgeBounds);
    }

    [Fact]
    public void Sizes_follow_the_frame_height_when_the_aspect_changes()
    {
        var memory = Remembering();
        Assert.True(memory.TryGetTag(2560, 1080, out var tag)); // 21:9 at 1080: half height, two thirds width
        Assert.Equal(new PixelRect(1200, 500, 18, 7), tag);
    }

    [Fact]
    public void Nothing_remembered_uses_the_fallback()
    {
        var fresh = SampleOverlayState.Create(3840, 2160, 1.0, new HudAnchorMemory());
        var fallback = SampleOverlayState.Create(3840, 2160, 1.0);

        Assert.Equal(fallback.Pings[0].Result.Bounds, fresh.Pings[0].Result.Bounds);
        Assert.Equal(fallback.Panel!.Reading.Rows.Select(r => r.Bounds), fresh.Panel!.Reading.Rows.Select(r => r.Bounds));
        Assert.Equal(fallback.Panel.Reading.BadgeBounds, fresh.Panel.Reading.BadgeBounds);
    }

    [Fact]
    public void Fallback_sits_where_the_game_draws_its_hud()
    {
        const int w = 3840, h = 2160;
        var sample = SampleOverlayState.Create(w, h, 1.0);

        var tag = sample.Pings[0].Result.Bounds;
        Assert.InRange((tag.X + tag.Width / 2.0) / w, 0.40, 0.50); // near the crosshair, not on it
        Assert.InRange((tag.Y + tag.Height / 2.0) / h, 0.40, 0.50);
        foreach (var row in sample.Panel!.Reading.Rows.Select(r => r.Bounds))
        {
            Assert.InRange((double)row.X / w, 0.62, 0.68); // the close-up SCAN RESULTS panel, right of the crosshair
            Assert.InRange((double)row.Y / h, 0.42, 0.60);
        }
        var bounds = sample.Panel.Reading.Bounds;
        Assert.InRange((bounds.X + bounds.Width / 2.0) / w, 0.62, 0.68);
        Assert.InRange((bounds.Y + bounds.Height / 2.0) / h, 0.45, 0.56);
    }

    [Fact]
    public void Keeps_the_last_real_read_of_each_element()
    {
        var memory = Remembering();
        var later = new PixelRect(2000, 900, 36, 14);
        memory.Remember(Real(Ping(later)), 3840, 2160); // a read with a tag and no panel

        Assert.True(memory.TryGetTag(3840, 2160, out var tag));
        Assert.Equal(later, tag);
        Assert.True(memory.TryGetPanel(3840, 2160, out var panel));
        Assert.Equal(Rows, panel.Rows); // the panel the read missed is kept as last read
    }

    [Fact]
    public void Remembers_only_real_reads()
    {
        // Held (presence-grace) elements exist only in the planner's output: the memory is fed the reader's state,
        // so a read that missed an element leaves the last real read in place and nothing held is ever stored.
        var memory = new HudAnchorMemory();
        memory.Remember(Make.State(EngineStatus.GameNotFocused, pings: [Ping(Tag)], panel: PanelOf(Rows, Panel, Badge)), 3840, 2160);
        memory.Remember(Real(Ping(Tag, TagKind.None), PanelOf(Rows, Panel, Badge, valid: false)), 3840, 2160);
        memory.Remember(Real(Ping(new PixelRect(0, 0, 0, 0))), 3840, 2160);
        memory.Remember(Real(Ping(Tag)), 0, 0);

        Assert.False(memory.TryGetTag(3840, 2160, out _)); // inactive, undrawn kind, empty rect, no frame: not real anchors
        Assert.False(memory.TryGetPanel(3840, 2160, out _)); // a panel that failed validation is not a read layout
    }

    [Fact]
    public void Pending_panel_is_a_real_read()
    {
        var memory = new HudAnchorMemory();
        memory.Remember(Real(panel: PanelOf(Rows, Panel, Badge, pending: true)), 3840, 2160);

        Assert.True(memory.TryGetPanel(3840, 2160, out var panel));
        Assert.Equal(Rows, panel.Rows);
    }

    [Fact]
    public void Fewer_rows_than_the_sample_are_continued_at_the_read_pitch()
    {
        var memory = new HudAnchorMemory();
        memory.Remember(Real(panel: PanelOf([Rows[0], new PixelRect(2399, 1105, 170, 10)], Panel, Badge)), 3840, 2160);
        var sample = SampleOverlayState.Create(3840, 2160, 1.0, memory);

        var rows = sample.Panel!.Reading.Rows.Select(r => r.Bounds).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(Rows[0], rows[0]);
        Assert.Equal(new PixelRect(2399, 1105, 170, 10), rows[1]);
        Assert.Equal(1125, rows[2].Y);
        Assert.Equal(2399, rows[2].X);
    }

    [Fact]
    public void Remembered_sample_still_draws_every_element()
    {
        var plan = OverlayPlanner.Plan(SampleOverlayState.Create(3840, 2160, 1.0, Remembering()), new Settings(), 3840, 2160);

        Assert.Contains(plan, i => i is FarTagItem);
        Assert.Contains(plan, i => i is NoteItem);
        Assert.Contains(plan, i => i is TopLineItem);
        Assert.Contains(plan, i => i is BadgePillItem);
    }

    [Fact]
    public void Missing_badge_is_placed_above_the_rows()
    {
        var memory = new HudAnchorMemory();
        memory.Remember(Real(panel: PanelOf(Rows, Panel, new PixelRect(0, 0, 0, 0))), 3840, 2160);
        var sample = SampleOverlayState.Create(3840, 2160, 1.0, memory);

        var badge = sample.Panel!.Reading.BadgeBounds;
        Assert.True(badge.Width > 0 && badge.Height > 0);
        Assert.True(badge.Y < Rows[0].Y);
        Assert.Equal(Rows[0].X, badge.X);
    }
}
