using Mining.App.Overlay;

namespace Mining.App.Tests;

public class DragTimingTests
{
    private static readonly DateTime At = new(2026, 12, 7, 4, 50, 0);

    [Fact]
    public void The_line_leaves_out_the_gap_from_the_press_and_gives_median_p90_and_max()
    {
        // The first gap (press to first move) is 300 ms and is not a stutter; the rest are the moves.
        double[] gaps = [300, 8, 9, 10, 11, 12, 13, 14, 15, 16, 90];
        var line = OverlayWindow.DragTimingLine(At, "breakPill", 1200, gaps, 0, "Active");

        Assert.Equal("2026-12-07 04:50:00 breakPill: 1200 ms, 11 moves, gap ms median 12.0 p90 16.0 max 90.0, reads drawn 0, reader Active", line);
    }

    [Fact]
    public void A_drag_with_no_moves_says_so()
    {
        Assert.Contains("0 moves, gap ms median - p90 - max -", OverlayWindow.DragTimingLine(At, "farTag", 50, [], 2, "GameNotFocused"));
    }
}

public class DragTimingFramesTests
{
    [Fact]
    public void Frame_gaps_are_reported_beside_the_mouse_gaps()
    {
        var line = OverlayWindow.DragTimingLine(new DateTime(2026, 12, 7, 5, 10, 0), "breakPill", 1000, [5, 1, 250, 1], 0, "Active", [16, 16, 17, 16]);

        Assert.Contains("4 moves, gap ms median 1.0 p90 250.0 max 250.0", line);
        Assert.Contains("4 frames, frame gap ms median 16.0 p90 17.0 max 17.0", line);
    }
}
