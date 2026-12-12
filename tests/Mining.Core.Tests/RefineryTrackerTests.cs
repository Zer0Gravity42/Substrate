using Mining.Core.Refining;

namespace Mining.Core.Tests;

public class RefineryTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);
    private const string Levski = "Levski";

    private readonly RefineryBook _book = new();
    private int _ids;

    private RefineryTracker Tracker() => new(_book, () => $"id{++_ids}");

    private static RefineryPanelReading Processing(int number, int seconds, params (string Material, int Quality, int Yield)[] rows) =>
        new(RefineryPanelKind.Processing, number, "", -1, seconds, -1,
            rows.Select(r => new RefineryRowReading(r.Material, r.Quality, -1, r.Yield, r.Yield, 0)).ToList());

    private static RefineryPanelReading Completed(int number, params (string Material, int Quality, int Yield)[] rows) =>
        new(RefineryPanelKind.Completed, number, "", -1, -1, -1,
            rows.Select(r => new RefineryRowReading(r.Material, r.Quality, -1, r.Yield, 0, r.Yield)).ToList());

    private static RefineryPanelReading Setup(string method, double cost, int seconds, params (string Material, int Quality, int Quantity, int Yield)[] rows) =>
        new(RefineryPanelKind.Setup, 0, method, cost, seconds, -1,
            rows.Select(r => new RefineryRowReading(r.Material, r.Quality, r.Quantity, r.Yield)).ToList());

    private static RefineryScreenReading Screen(params RefineryPanelReading[] panels) => new(panels, "LEVSKI", false);

    /// <summary>The same panel read twice, a second apart, with its time counting down.</summary>
    private static void TakeTwice(RefineryTracker t, DateTimeOffset at, Func<int, RefineryPanelReading> panelAtSecondsElapsed)
    {
        t.Take(Levski, Screen(panelAtSecondsElapsed(0)), at);
        t.Take(Levski, Screen(panelAtSecondsElapsed(1)), at.AddSeconds(1));
    }

    [Fact]
    public void A_panel_counts_only_when_two_readings_in_a_row_agree()
    {
        var t = Tracker();
        Assert.False(t.Take(Levski, Screen(Processing(1, 600, ("Iron", 874, 235))), T0));
        Assert.Empty(_book.All);

        Assert.True(t.Take(Levski, Screen(Processing(1, 599, ("Iron", 874, 235))), T0.AddSeconds(1)));
        var order = Assert.Single(_book.All);
        Assert.True(order.Auto);
        Assert.Equal(T0.AddSeconds(600), order.DoneAt);
        Assert.Equal(1, order.Number);
        Assert.Equal("Iron", order.Contents);
        Assert.Equal(2.35, order.Scu, 3);
        Assert.Equal("Levski", order.Station);
        Assert.False(order.Quoted);
    }

    [Fact]
    public void Readings_that_disagree_or_are_far_apart_add_nothing()
    {
        var t = Tracker();
        t.Take(Levski, Screen(Processing(1, 600, ("Iron", 874, 235))), T0);
        t.Take(Levski, Screen(Processing(1, 599, ("Iron", 874, 23))), T0.AddSeconds(1)); // half drawn: another yield
        Assert.Empty(_book.All);

        t.Take(Levski, Screen(Processing(1, 500, ("Iron", 874, 235))), T0.AddSeconds(100));
        t.Take(Levski, Screen(Processing(1, 460, ("Iron", 874, 235))), T0.AddSeconds(140)); // same order, 40 s apart
        Assert.Empty(_book.All);

        t.Take(Levski, Screen(Processing(1, 425, ("Iron", 874, 235))), T0.AddSeconds(175));
        t.Take(Levski, Screen(Processing(1, 360, ("Iron", 874, 235))), T0.AddSeconds(176)); // the clock jumped: not the same
        Assert.Empty(_book.All);
    }

    [Fact]
    public void A_countdown_that_runs_ahead_of_the_clock_still_agrees_with_itself()
    {
        // Levski 2026-12-12, refinery at 1779 % capacity: the terminal's time remaining jumped 20 s in 5 s, so two
        // readings of the one iron order put it due 15 s apart and it was not taken until the jumps let up.
        var t = Tracker();
        t.Take(Levski, Screen(Processing(1, 958, ("Iron", 521, 316))), T0);
        Assert.True(t.Take(Levski, Screen(Processing(1, 938, ("Iron", 521, 316))), T0.AddSeconds(5)));
        Assert.Single(_book.All);
    }

    [Fact]
    public void A_reading_at_another_station_does_not_agree_with_the_one_before()
    {
        var t = Tracker();
        t.Take(Levski, Screen(Processing(1, 600, ("Iron", 874, 235))), T0);
        t.Take("CRU-L1", Screen(Processing(1, 599, ("Iron", 874, 235))), T0.AddSeconds(1));
        Assert.Empty(_book.All);
    }

    [Fact]
    public void A_quote_goes_to_the_order_whose_time_it_fits()
    {
        var t = Tracker();
        // The quote stands for a moment, CONFIRM takes it away; the order shows 4 s later with 4 s gone.
        t.Take(Levski, Screen(Setup("Pyrometric Chromalysis", 194, 442, ("Iron", 874, 484, 235))), T0);
        TakeTwice(t, T0.AddSeconds(5), e => Processing(0, 438 - e, ("Iron", 874, 235)));

        var order = Assert.Single(_book.All);
        Assert.True(order.Quoted);
        Assert.Equal("Pyrometric Chromalysis", order.Method);
        Assert.Equal(194, order.Cost);
        Assert.Equal(TimeSpan.FromSeconds(442), order.Duration);
        Assert.Equal(T0.AddSeconds(1), order.Started); // placed = due − quoted time
        Assert.Equal(484, order.Parts[0].Quantity);
        Assert.Equal($"Levski|{T0.AddSeconds(1).ToUnixTimeSeconds()}|Iron|874", order.Key);
        Assert.True(Assert.Single(t.Quotes).Used);
    }

    [Fact]
    public void A_quote_whose_time_does_not_fit_is_not_given()
    {
        var t = Tracker();
        t.Take(Levski, Screen(Setup("Ferron Exchange", 300, 300, ("Iron", 874, 484, 235))), T0);
        TakeTwice(t, T0.AddSeconds(5), e => Processing(0, 900 - e, ("Iron", 874, 235))); // runs longer than quoted
        var order = Assert.Single(_book.All);
        Assert.False(order.Quoted);
        Assert.Equal("", order.Method);
        Assert.Contains(t.TakeNotes(), n => n.Contains("without a quote", StringComparison.Ordinal));
    }

    [Fact]
    public void Quotes_are_kept_a_quarter_of_an_hour_and_eight_at_most()
    {
        var t = Tracker();
        for (var i = 0; i < 10; i++)
            t.Take(Levski, Screen(Setup("Ferron Exchange", 100 + i, 600, ("Iron", 874, 484, 235))), T0.AddSeconds(i));
        Assert.Equal(RefineryTracker.QuotesKept, t.Quotes.Count);
        Assert.Equal(102, t.Quotes[0].Cost);

        t.Take(Levski, Screen(Setup("Gaskin Process", 50, 600, ("Gold", 600, 10, 8))), T0.AddMinutes(16));
        Assert.Equal("Gaskin Process", Assert.Single(t.Quotes).Method);
    }

    [Fact]
    public void A_quote_seen_long_before_must_share_a_material()
    {
        var t = Tracker();
        t.Take(Levski, Screen(Setup("Ferron Exchange", 300, 600, ("Gold", 600, 10, 8))), T0);
        // The player left at once and came back 5 minutes later: 300 s of 600 left fits the time, but not the material.
        TakeTwice(t, T0.AddSeconds(301), e => Processing(0, 300 - e, ("Iron", 874, 235)));
        Assert.False(Assert.Single(_book.All).Quoted);
    }

    [Fact]
    public void An_order_is_known_again_when_its_number_moves_up()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(2, 600 - e, ("Iron", 874, 235)));
        // The order before it was collected: work order 2 is now 1.
        TakeTwice(t, T0.AddSeconds(60), e => Processing(1, 540 - e, ("Iron", 874, 235)));
        var order = Assert.Single(_book.All);
        Assert.Equal(1, order.Number);
        Assert.Equal(T0.AddSeconds(600), order.DoneAt);
    }

    [Fact]
    public void The_same_job_placed_twice_is_two_orders()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 600 - e, ("Iron", 874, 235)));
        TakeTwice(t, T0.AddSeconds(300), e => Processing(1, 600 - e, ("Iron", 874, 235)));
        Assert.Equal(2, _book.All.Count);
    }

    [Fact]
    public void Times_over_an_hour_rounded_to_the_minute_keep_one_order()
    {
        var t = Tracker();
        TakeTwice(t, T0, _ => Processing(0, 4 * 3600 + 13 * 60, ("Quantainium", 700, 1200)));
        // 40 s later the terminal still shows "4h 13m": due 40 s later than first read; still the same order.
        TakeTwice(t, T0.AddSeconds(40), _ => Processing(0, 4 * 3600 + 13 * 60, ("Quantainium", 700, 1200)));
        Assert.Single(_book.All);
    }

    [Fact]
    public void A_scrolled_list_adds_the_parts_not_seen_before()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 600 - e, ("Iron", 874, 235), ("Gold", 600, 20)));
        TakeTwice(t, T0.AddSeconds(10), e => Processing(0, 590 - e, ("Gold", 600, 20), ("Tin", 300, 50)));
        var order = Assert.Single(_book.All);
        Assert.Equal(["Iron", "Gold", "Tin"], order.Parts.Select(p => p.Material));
        Assert.Equal("Iron, Gold, Tin", order.Contents);
    }

    [Fact]
    public void A_completed_panel_marks_the_order_done()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 600 - e, ("Iron", 874, 235)));
        var at = T0.AddSeconds(500);
        t.Take(Levski, Screen(Completed(0, ("Iron", 874, 235))), at);
        t.Take(Levski, Screen(Completed(0, ("Iron", 874, 235))), at.AddSeconds(1));
        var order = Assert.Single(_book.All);
        Assert.Equal(at.AddSeconds(1), order.Completed);
        Assert.True(order.IsDone(at.AddSeconds(1)));
    }

    [Fact]
    public void The_delivered_notice_takes_off_the_one_done_order_no_longer_shown()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 60 - e, ("Iron", 874, 235)));
        TakeTwice(t, T0.AddSeconds(5), e => Processing(1, 3600 - e, ("Gold", 600, 20)));
        var after = T0.AddSeconds(120); // the iron is done by now
        t.Take(Levski, Screen(Processing(0, 3480, ("Gold", 600, 20))) with { Delivered = true }, after);
        Assert.Single(_book.All);
        Assert.Equal("Gold", _book.All[0].Contents);
    }

    [Fact]
    public void The_delivered_notice_and_what_came_of_it_are_noted()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 60 - e, ("Iron", 874, 235)));
        var done = T0.AddSeconds(120);
        t.Take(Levski, Screen(Completed(0, ("Iron", 874, 235))), done);
        t.Take(Levski, Screen(Completed(0, ("Iron", 874, 235))), done.AddSeconds(1));
        t.TakeNotes();

        // Collected: the notice comes up over an empty list; the look before it still showed the order.
        var notice = new RefineryScreenReading([], "LEVSKI", true);
        t.Take(Levski, notice, done.AddSeconds(3));
        t.Take(Levski, notice, done.AddSeconds(4));
        var notes = t.TakeNotes();
        Assert.Contains(notes, n => n.Contains("delivered notice", StringComparison.Ordinal) && n.Contains("Levski"));
        Assert.Contains(notes, n => n.Contains("collected", StringComparison.Ordinal));
        Assert.Empty(_book.All);
    }

    [Fact]
    public void A_delivered_notice_that_takes_nothing_off_says_why_once()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 60 - e, ("Iron", 874, 235)));
        TakeTwice(t, T0.AddSeconds(5), e => Processing(1, 60 - e, ("Gold", 600, 20)));
        var after = T0.AddSeconds(120); // both done, neither on screen
        t.TakeNotes();
        var notice = new RefineryScreenReading([], "LEVSKI", true);
        t.Take(Levski, notice, after);
        t.Take(Levski, notice, after.AddSeconds(1));
        t.Take(Levski, notice, after.AddSeconds(2));
        var notes = t.TakeNotes();
        Assert.Equal(2, _book.All.Count);
        var why = Assert.Single(notes, n => n.Contains("none taken off", StringComparison.Ordinal));
        Assert.Contains("2 done orders", why, StringComparison.Ordinal);
    }

    [Fact]
    public void The_delivered_notice_takes_off_nothing_when_it_cannot_tell_which()
    {
        var t = Tracker();
        TakeTwice(t, T0, e => Processing(0, 60 - e, ("Iron", 874, 235)));
        TakeTwice(t, T0.AddSeconds(5), e => Processing(1, 60 - e, ("Gold", 600, 20)));
        t.Take(Levski, new RefineryScreenReading([], "", true), T0.AddSeconds(200));
        Assert.Equal(2, _book.All.Count);
    }

    [Fact]
    public void The_log_marks_the_order_due_nearest_its_time_typed_ones_too()
    {
        var t = Tracker();
        var typed = _book.Add("Refinement Center - Levski", "Gold", 4, T0, TimeSpan.FromMinutes(30));
        var later = _book.Add("Refinement Center - Levski", "Iron", 4, T0, TimeSpan.FromHours(3));

        Assert.True(t.LogCompleted("Levski", T0.AddMinutes(31)));
        Assert.NotNull(_book.Find(typed.Id)!.Completed);
        Assert.Null(_book.Find(later.Id)!.Completed);

        Assert.False(t.LogCompleted("Levski", T0.AddMinutes(32))); // nothing else is due near then
        Assert.False(t.LogCompleted("Stanton Gateway", T0.AddHours(3)));
    }

    [Fact]
    public void Keys_never_hang_on_the_order_number_alone()
    {
        var a = new RefineryOrder("a", "Levski", "Iron", 2, T0, TimeSpan.FromMinutes(10))
        {
            Auto = true, Quoted = true, Number = 2, Parts = [new RefineryPart("Iron", 874, 235)],
        };
        Assert.Equal(RefineryTracker.KeyOf(a), RefineryTracker.KeyOf(a with { Number = 1 }));
        Assert.NotEqual(RefineryTracker.KeyOf(a), RefineryTracker.KeyOf(a with { Started = T0.AddMinutes(5) }));
    }

    [Fact]
    public void Auto_orders_keep_what_the_terminal_showed_in_the_orders_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "refinery-auto-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "refinery-orders.json");
        try
        {
            var book = new RefineryBook(path);
            var t = new RefineryTracker(book);
            t.Take(Levski, Screen(Setup("Pyrometric Chromalysis", 194, 442, ("Iron", 874, 484, 235))), T0);
            TakeTwice(t, T0.AddSeconds(5), e => Processing(0, 438 - e, ("Iron", 874, 235)));
            book.Add("ARC-L1", "Gold", 4, T0, TimeSpan.FromHours(1));

            var again = new RefineryBook(path);
            again.Load();
            Assert.Null(again.LoadProblem);
            var auto = Assert.Single(again.All, o => o.Auto);
            Assert.Equal("Pyrometric Chromalysis", auto.Method);
            Assert.Equal(194, auto.Cost);
            Assert.True(auto.Quoted);
            Assert.Equal(new RefineryPart("Iron", 874, 235, 484), Assert.Single(auto.Parts));
            Assert.False(Assert.Single(again.All, o => !o.Auto).Quoted);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void An_orders_file_from_before_auto_tracking_loads_as_typed_orders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "refinery-old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "refinery-orders.json");
        try
        {
            File.WriteAllText(path, """
                [ { "id": "abc", "station": "ARC-L1", "contents": "Quantainium", "scu": 32,
                    "started": "2026-12-04T20:00:00+00:00", "duration": "02:00:00" } ]
                """);
            var book = new RefineryBook(path);
            book.Load();
            var order = Assert.Single(book.All);
            Assert.False(order.Auto);
            Assert.Empty(order.Parts);
            Assert.Equal(-1, order.Number);
            Assert.Null(order.Completed);
            Assert.Equal(T0.AddHours(2), order.DoneAt);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void The_log_notice_is_read_from_its_added_line_only()
    {
        const string added = "<2026-12-03T17:51:49.160Z> [Notice] <SHUDEvent_OnNotification> Added notification \"A Refinery Work Order has been Completed at Levski: \" [2] to queue. New queue size: 3, MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]";
        const string update = "<2026-12-03T17:52:04.905Z> [Notice] <UpdateNotificationItem> Notification \"A Refinery Work Order has been Completed at Levski: \" [2], Action: Next [Team_CoreGameplayFeatures][Missions][Comms]";
        const string bare = "<2026-12-03T17:51:49.161Z>    \"A Refinery Work Order has been Completed at Levski: \" [2]";
        const string station = "<2026-07-17T17:59:57.028Z> [Notice] <SHUDEvent_OnNotification> Added notification \"A Refinery Work Order has been Completed at CRU-L1 Ambitious Dream Station: \" [4] to queue.";

        var done = RefineryLogNotice.Parse(added);
        Assert.NotNull(done);
        Assert.Equal("Levski", done.Station);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 17, 51, 49, 160, TimeSpan.Zero), done.At);
        Assert.Null(RefineryLogNotice.Parse(update));
        Assert.Null(RefineryLogNotice.Parse(bare));
        Assert.Equal("CRU-L1 Ambitious Dream Station", RefineryLogNotice.Parse(station)!.Station);
    }

    [Fact]
    public void The_look_gate_waits_after_mining_and_looks_faster_while_a_terminal_is_up()
    {
        var gate = new RefineryLookGate();
        Assert.True(gate.Due(T0));
        gate.Looked(T0, foundBars: false);
        Assert.False(gate.Due(T0.AddMilliseconds(600)));
        Assert.True(gate.Due(T0.AddSeconds(1)));

        gate.Looked(T0.AddSeconds(1), foundBars: true);
        Assert.True(gate.Due(T0.AddMilliseconds(1500)));
        Assert.True(gate.WantNotice(T0.AddSeconds(30), anyDone: true));
        Assert.False(gate.WantNotice(T0.AddSeconds(30), anyDone: false));
        Assert.False(gate.WantNotice(T0.AddSeconds(90), anyDone: true));

        gate.MiningHudSeen(T0.AddSeconds(2));
        Assert.False(gate.Due(T0.AddSeconds(31)));
        Assert.True(gate.Due(T0.AddSeconds(32)));
    }
}
