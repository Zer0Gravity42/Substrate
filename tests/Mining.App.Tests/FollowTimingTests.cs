using Mining.App.Overlay;

namespace Mining.App.Tests;

public class FollowTimingTests
{
    [Fact]
    public void The_follow_line_gives_matches_moves_steps_and_restart_jumps()
    {
        var line = PanelFollower.FollowLine(new DateTime(2026, 12, 7, 5, 20, 0), 5.0, [20, 22, 24], 1, [33, 50], [2, 3], [12]);

        Assert.Equal("2026-12-07 05:20:00 follow 5.0 s: 3 matches (1 found nothing), match ms median 22.0 p90 24.0 max 24.0; "
            + "2 moves on screen, gap ms median 33.0 p90 50.0 max 50.0, step px median 2.0 p90 3.0 max 3.0; "
            + "1 restarts by reads, jump px median 12.0 p90 12.0 max 12.0", line);
    }
}
