using Mining.App.Overlay;

namespace Mining.App.Tests;

public class EditFailsafeTests
{
    private DateTime _now = new(2026, 12, 3, 12, 0, 0);

    private EditFailsafe Make()
    {
        var f = new EditFailsafe(() => _now);
        f.Start();
        return f;
    }

    [Fact]
    public void Defaults_are_three_seconds_and_ten_minutes()
    {
        var f = Make();
        Assert.Equal(TimeSpan.FromSeconds(3), f.GameGoneLimit);
        Assert.Equal(TimeSpan.FromMinutes(10), f.IdleLimit);
        Assert.Null(f.ExitReason());
    }

    [Fact]
    public void Game_gone_for_three_seconds_exits()
    {
        var f = Make();
        f.Game(false);
        _now += TimeSpan.FromSeconds(2.9);
        f.Game(false); // still gone: the clock does not restart
        Assert.Null(f.ExitReason());
        _now += TimeSpan.FromSeconds(0.1);
        Assert.Contains("game", f.ExitReason());
    }

    [Fact]
    public void Game_coming_back_resets_the_gone_clock()
    {
        var f = Make();
        f.Game(false);
        _now += TimeSpan.FromSeconds(2);
        f.Game(true);
        _now += TimeSpan.FromSeconds(2);
        f.Game(false);
        _now += TimeSpan.FromSeconds(2);
        Assert.Null(f.ExitReason());
    }

    [Fact]
    public void Ten_idle_minutes_exit_and_a_touch_resets_them()
    {
        var f = Make();
        _now += TimeSpan.FromMinutes(9);
        f.Touch();
        _now += TimeSpan.FromMinutes(9.9);
        Assert.Null(f.ExitReason());
        _now += TimeSpan.FromMinutes(0.1);
        Assert.Contains("10 minutes", f.ExitReason());
    }

    [Fact]
    public void Start_resets_both_clocks()
    {
        var f = Make();
        f.Game(false);
        _now += TimeSpan.FromMinutes(20);
        Assert.NotNull(f.ExitReason());

        f.Start();
        Assert.Null(f.ExitReason());
    }

    [Fact]
    public void Without_game_reports_only_idle_applies()
    {
        var f = Make(); // debug/replay never calls Game(false)
        _now += TimeSpan.FromMinutes(5);
        Assert.Null(f.ExitReason());
    }
}
