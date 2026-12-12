using Mining.Core.Analysis;
using Mining.Core.Health;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

/// <summary>How often the screen is read: 1.5 s with nothing on it, 0.7 s while a panel or tag is up, at once while a panel settles.</summary>
public class ReadPaceTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly HealthSnapshot Health = new(0, 0, 0, 0, 0, HealthLevel.Green);

    private static OverlayState Empty() => new(EngineStatus.Active, null, [], null, Health, []);

    private static PanelView Settled() =>
        new(new PanelReading(new PixelRect(100, 100, 400, 500), 21832, 0, 0, Badge.Other, new PixelRect(400, 120, 80, 20), 57.65,
            [new CompositionRow(50, "GOLD (ORE)", 553, new PixelRect(110, 300, 380, 24))], 0.95),
            new PanelValidation(true, null), new PanelSummary([], null), [null]);

    private static OverlayState WithPanel(bool pending = false) =>
        Empty() with { Panel = pending ? Settled() with { Validation = PanelView.PendingValidation, Summary = null, Pending = true } : Settled() };

    private static OverlayState WithDoubt() => Empty() with { Doubt = new ReadDoubt("labels seen, figures unread", Settled().Reading) };

    [Fact]
    public void The_first_look_is_due_at_once()
    {
        Assert.True(new ReadPace().Due(T0));
    }

    [Fact]
    public void With_nothing_on_screen_the_next_look_waits_a_second_and_a_half_from_the_last_start()
    {
        var pace = new ReadPace();
        pace.Started(T0);
        pace.Observe(Empty());
        Assert.False(pace.Due(T0.AddMilliseconds(1499)));
        Assert.True(pace.Due(T0.AddMilliseconds(1500)));
    }

    [Fact]
    public void While_a_panel_is_shown_the_next_look_waits_seven_tenths_of_a_second()
    {
        var pace = new ReadPace();
        pace.Started(T0);
        pace.Observe(WithPanel());
        Assert.False(pace.Due(T0.AddMilliseconds(699)));
        Assert.True(pace.Due(T0.AddMilliseconds(700)));
    }

    [Fact]
    public void While_a_tag_is_up_the_next_look_waits_seven_tenths_of_a_second()
    {
        var pace = new ReadPace();
        pace.Started(T0);
        pace.Observe(Empty() with { Pings = [new PingView(new PingResult(PingState.Unclear, new PixelRect(10, 10, 40, 12), null, [], "1?,000"), new TagView(TagKind.Unsure, "1?,000"))] });
        Assert.False(pace.Due(T0.AddMilliseconds(699)));
        Assert.True(pace.Due(T0.AddMilliseconds(700)));
    }

    [Fact]
    public void A_settling_panel_is_looked_at_again_at_once_up_to_four_times_then_at_the_panel_pace()
    {
        var pace = new ReadPace();
        var t = T0;
        for (var i = 0; i < ReadPace.SettlingRelooks; i++)
        {
            pace.Started(t);
            pace.Observe(WithPanel(pending: true));
            Assert.True(pace.Due(t), $"re-look {i + 1}");
        }
        pace.Started(t);
        pace.Observe(WithPanel(pending: true));
        Assert.False(pace.Due(t.AddMilliseconds(699)));
        Assert.True(pace.Due(t.AddMilliseconds(700)));
    }

    [Fact]
    public void Labels_seen_with_figures_unread_are_looked_at_again_at_once_up_to_three_times()
    {
        var pace = new ReadPace();
        for (var i = 0; i < ReadPace.LabelsOnlyRelooks; i++)
        {
            pace.Started(T0);
            pace.Observe(WithDoubt());
            Assert.True(pace.Due(T0), $"re-look {i + 1}");
        }
        pace.Started(T0);
        pace.Observe(WithDoubt());
        Assert.False(pace.Due(T0.AddMilliseconds(699)));
        Assert.True(pace.Due(T0.AddMilliseconds(700)));
    }

    [Fact]
    public void A_settled_look_resets_the_re_look_count()
    {
        var pace = new ReadPace();
        for (var i = 0; i < ReadPace.SettlingRelooks; i++)
        {
            pace.Started(T0);
            pace.Observe(WithPanel(pending: true));
        }
        pace.Started(T0);
        pace.Observe(WithPanel());
        pace.Started(T0);
        pace.Observe(WithPanel(pending: true));
        Assert.True(pace.Due(T0));
    }

    [Fact]
    public void A_look_that_is_not_active_waits_the_quiet_pace()
    {
        var pace = new ReadPace();
        pace.Started(T0);
        pace.Observe(Empty() with { Status = EngineStatus.GameNotFocused });
        Assert.False(pace.Due(T0.AddMilliseconds(1499)));
        Assert.True(pace.Due(T0.AddMilliseconds(1500)));
    }
}
