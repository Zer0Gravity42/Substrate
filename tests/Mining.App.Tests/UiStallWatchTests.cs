using Mining.App.Services;

namespace Mining.App.Tests;

public class UiStallWatchTests
{
    private static readonly DateTime At = new(2026, 12, 7, 4, 55, 0);

    [Fact]
    public void A_stall_line_gives_its_length_and_what_was_marked_inside_it()
    {
        var line = UiStallWatch.StallLine(At, 2750.4, [(12.0, "read"), (400.2, "prices refresh")]);

        Assert.Equal("2026-12-07 04:55:00 UI stopped for 2750 ms: read +12 ms, prices refresh +400 ms", line);
    }

    [Fact]
    public void A_stall_with_nothing_marked_says_so()
    {
        Assert.EndsWith("UI stopped for 300 ms: nothing marked", UiStallWatch.StallLine(At, 300, []));
    }
}
