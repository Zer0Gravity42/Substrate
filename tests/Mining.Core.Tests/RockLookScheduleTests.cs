using Mining.Core.Pipeline;

namespace Mining.Core.Tests;

/// <summary>
/// When the rock panel gets a full look (the reference's lookForRock): every 0.7 s while a panel is up, at once while it
/// settles (four looks) or shows labels without figures (three), and the reader's own rest with nothing up.
/// </summary>
public class RockLookScheduleTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private static RockLookSchedule Up()
    {
        var s = new RockLookSchedule();
        s.Looked(T0, figuresRead: true, labelsSeen: true, settling: false);
        return s;
    }

    [Fact]
    public void With_no_rock_yet_every_tick_may_look_and_the_reader_may_rest()
    {
        var s = new RockLookSchedule();
        Assert.False(s.PanelUp);
        Assert.False(s.Skip(T0));
        Assert.True(s.MayRest);
    }

    [Fact]
    public void In_a_ship_that_cannot_mine_no_panel_is_looked_for_while_none_is_up()
    {
        var s = new RockLookSchedule();
        Assert.True(s.Skip(T0, panelsWanted: false));
        Assert.False(s.Skip(T0, panelsWanted: true));
    }

    [Fact]
    public void A_panel_already_up_is_still_looked_at_in_a_ship_that_cannot_mine()
    {
        var s = Up();
        Assert.True(s.Skip(T0.AddMilliseconds(699), panelsWanted: false));
        Assert.False(s.Skip(T0.AddMilliseconds(700), panelsWanted: false));
    }

    [Fact]
    public void While_a_panel_is_up_the_next_full_look_comes_seven_tenths_of_a_second_after_the_last()
    {
        var s = Up();
        Assert.True(s.PanelUp);
        Assert.False(s.MayRest);
        Assert.True(s.Skip(T0.AddMilliseconds(699)));
        Assert.False(s.Skip(T0.AddMilliseconds(700)));
    }

    [Fact]
    public void A_settling_panel_is_looked_at_again_at_once_four_times_then_at_the_panel_pace()
    {
        var s = Up();
        for (var i = 0; i < RockLookSchedule.SettlingLooks; i++)
        {
            s.Looked(T0, figuresRead: true, labelsSeen: true, settling: true);
            Assert.False(s.Skip(T0), $"re-look {i + 1}");
        }
        s.Looked(T0, figuresRead: true, labelsSeen: true, settling: true);
        Assert.True(s.Skip(T0.AddMilliseconds(699)));
        Assert.False(s.Skip(T0.AddMilliseconds(700)));
    }

    [Fact]
    public void Labels_without_figures_are_looked_at_again_at_once_three_times_and_never_rest()
    {
        var s = Up();
        for (var i = 0; i < RockLookSchedule.QuickLooks; i++)
        {
            s.Looked(T0, figuresRead: false, labelsSeen: true, settling: false);
            Assert.False(s.Skip(T0), $"re-look {i + 1}");
            Assert.False(s.MayRest);
        }
        s.Looked(T0, figuresRead: false, labelsSeen: true, settling: false);
        Assert.True(s.Skip(T0.AddMilliseconds(699)));
    }

    [Fact]
    public void Labels_without_figures_on_a_rock_not_up_yet_still_get_quick_looks_and_no_rest()
    {
        var s = new RockLookSchedule();
        s.Looked(T0, figuresRead: false, labelsSeen: true, settling: false);
        Assert.False(s.Skip(T0));
        Assert.False(s.MayRest);
    }

    [Fact]
    public void Three_empty_looks_keep_the_panel_up_and_the_fourth_lets_the_reader_rest()
    {
        var s = Up();
        for (var i = 0; i < RockLookSchedule.MissesUp - 1; i++)
        {
            s.Looked(T0, figuresRead: false, labelsSeen: false, settling: false);
            Assert.True(s.PanelUp, $"miss {i + 1}");
            Assert.False(s.MayRest);
        }
        s.Looked(T0, figuresRead: false, labelsSeen: false, settling: false);
        Assert.False(s.PanelUp);
        Assert.True(s.MayRest);
        Assert.False(s.Skip(T0));
    }

    [Fact]
    public void A_read_after_misses_brings_the_panel_back_up()
    {
        var s = Up();
        for (var i = 0; i < 10; i++)
            s.Looked(T0, figuresRead: false, labelsSeen: false, settling: false);
        Assert.False(s.PanelUp);
        s.Looked(T0, figuresRead: true, labelsSeen: true, settling: false);
        Assert.True(s.PanelUp);
    }

    [Fact]
    public void Eight_empty_looks_forget_the_rock_so_its_labels_alone_do_not_bring_it_back_up()
    {
        var s = Up();
        for (var i = 0; i < RockLookSchedule.MissesGone; i++)
            s.Looked(T0, figuresRead: false, labelsSeen: false, settling: false);
        for (var i = 0; i < 5; i++)
            s.Looked(T0, figuresRead: false, labelsSeen: true, settling: false);
        Assert.False(s.PanelUp);
    }
}
