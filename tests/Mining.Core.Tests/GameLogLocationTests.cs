using Mining.Core.Logging;

namespace Mining.Core.Tests;

public class GameLogLocationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "loc-" + Guid.NewGuid().ToString("N"));

    public GameLogLocationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Log => Path.Combine(_dir, "Game.log");

    private static string Entered(string jurisdiction, string time = "2026-12-04T23:13:18.151Z") =>
        $"<{time}> [Notice] <SHUDEvent_OnNotification> Added notification \"Entered {jurisdiction} Jurisdiction: \" [0] to queue. New queue size: 1, MissionId: [0]";

    [Fact]
    public void Stanton_jurisdictions_name_the_system_and_ungoverned_and_uee_do_not()
    {
        Assert.Equal("Stanton", GameLogLocation.SystemOf("Crusader Industries"));
        Assert.Equal("Stanton", GameLogLocation.SystemOf("ArcCorp"));
        Assert.Equal("Stanton", GameLogLocation.SystemOf("microTech"));
        Assert.Equal("Pyro", GameLogLocation.SystemOf("Pyro Gov"));
        Assert.Null(GameLogLocation.SystemOf("Ungoverned"));
        Assert.Null(GameLogLocation.SystemOf("UEE"));
    }

    [Fact]
    public void The_first_look_finds_the_newest_system_notice_and_later_looks_only_new_lines()
    {
        File.WriteAllLines(Log, [Entered("ArcCorp", "2026-12-04T20:00:00.000Z"), "noise", Entered("UEE"), Entered("Crusader Industries", "2026-12-04T21:00:00.000Z"), Entered("Ungoverned")]);
        var tracker = new GameLogLocation();
        var found = tracker.Poll(_dir);
        Assert.Equal("Crusader Industries", found!.Jurisdiction);
        Assert.Equal("Stanton", found.System);
        Assert.NotNull(found.At);

        Assert.Null(tracker.Poll(_dir)); // nothing new

        File.AppendAllLines(Log, [Entered("Hurston Dynamics")]);
        Assert.Equal("Hurston Dynamics", tracker.Poll(_dir)!.Jurisdiction);
    }

    [Fact]
    public void A_line_still_being_written_waits_and_a_new_shorter_log_starts_again()
    {
        var line = Entered("ArcCorp");
        File.WriteAllText(Log, "first\n" + line[..50]);
        var tracker = new GameLogLocation();
        Assert.Null(tracker.Poll(_dir));
        File.WriteAllText(Log, "first\n" + line + "\n");
        Assert.Equal("ArcCorp", tracker.Poll(_dir)!.Jurisdiction);

        File.WriteAllText(Log, Entered("microTech") + "\n"); // the game started again: a shorter file
        Assert.Equal("microTech", tracker.Poll(_dir)!.Jurisdiction);
    }

    [Fact]
    public void A_missing_log_is_nothing_not_a_crash_and_the_log_may_be_open_in_the_game()
    {
        Assert.Null(new GameLogLocation().Poll(Path.Combine(_dir, "nope")));

        File.WriteAllLines(Log, [Entered("ArcCorp")]);
        using var game = new FileStream(Log, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Assert.Equal("ArcCorp", new GameLogLocation().Poll(_dir)!.Jurisdiction);
    }
}

public class GameLogRefineryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "locref-" + Guid.NewGuid().ToString("N"));

    public GameLogRefineryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void The_same_pass_collects_refinery_completions_once_each()
    {
        var log = Path.Combine(_dir, "Game.log");
        const string added = "<2026-12-03T17:51:49.160Z> [Notice] <SHUDEvent_OnNotification> Added notification \"A Refinery Work Order has been Completed at Levski: \" [2] to queue. New queue size: 3";
        const string echo = "<2026-12-03T17:51:49.161Z>    \"A Refinery Work Order has been Completed at Levski: \" [2]";
        File.WriteAllText(log, added + "\n" + echo + "\n");
        var location = new GameLogLocation();
        location.Poll(_dir);
        var done = Assert.Single(location.TakeRefineryCompletions());
        Assert.Equal("Levski", done.Station);
        Assert.Empty(location.TakeRefineryCompletions());

        location.Poll(_dir); // nothing new
        Assert.Empty(location.TakeRefineryCompletions());
    }
}
