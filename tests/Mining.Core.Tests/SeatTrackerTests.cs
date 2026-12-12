using Mining.Core.Logging;

namespace Mining.Core.Tests;

public class SeatTrackerTests
{
    // Lines as the game writes them (4.10 and 5.0): a crew channel is joined on boarding and left on the way out.
    // Only the line that adds the notification is the event; the queue dumps and fade-outs repeat old ones.
    private const string Joined = "<2026-12-10T00:51:31.413Z> [Notice] <SHUDEvent_OnNotification> Added notification \"You have joined channel 'Argo MOLE : Zer0Grav'.";
    private const string Left = "<2026-12-10T01:04:43.842Z> [Notice] <SHUDEvent_OnNotification> Added notification \"You have left the channel 'Argo MOLE : Zer0Grav'.";
    private const string LeftFading = "<2026-12-10T01:04:53.849Z> [Notice] <UpdateNotificationItem> Notification \"You have left the channel 'Argo MOLE : Zer0Grav'.";
    private const string LeftInQueueDump = "<2026-12-10T01:04:53.891Z>    \"You have left the channel 'Argo MOLE : Zer0Grav'.";
    private const string Menu = "<2026-12-10T00:54:44.918Z> Loading screen for Frontend_Main : SC_Frontend closed after 3.07 seconds";
    private const string Picked = "<2026-12-06T22:54:32.979Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][33924] | NOT AUTH | ANVL_Gladiator_899028277727[899028277727]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|x [Team_CGP4][QuantumTravel]";
    private const string Released = "<2026-12-06T22:55:01.000Z> [Notice] <Vehicle Control Flow> CVehicleMovementBase::ClearDriver: Local client node [204100515872] releasing control token for 'ANVL_Gladiator_899028277727' [899028277727] [Team_CGP4][Vehicle]";

    private static SeatTracker Run(params string[] lines)
    {
        var t = new SeatTracker();
        foreach (var l in lines) t.Apply(l);
        return t;
    }

    [Fact]
    public void Joining_a_crew_channel_is_boarding_that_ship()
    {
        var s = Run(Joined).State;
        Assert.Equal("Argo MOLE", s.Ship);
        Assert.True(s.InSeat);
    }

    [Fact]
    public void Leaving_the_channel_leaves_the_seat_and_keeps_the_ship()
    {
        var s = Run(Joined, Left).State;
        Assert.Equal("Argo MOLE", s.Ship);
        Assert.False(s.InSeat);
    }

    [Fact]
    public void Fading_notifications_and_queue_dumps_are_not_events()
    {
        var s = Run(Joined, LeftFading, LeftInQueueDump).State;
        Assert.True(s.InSeat);
    }

    [Fact]
    public void A_name_with_a_quote_in_it_is_read_whole()
    {
        var s = Run("<t> [Notice] <SHUDEvent_OnNotification> Added notification \"You have joined channel 'Argo MOLE Teach's Special : Zer0Grav'.").State;
        Assert.Equal("Argo MOLE Teach's Special", s.Ship);
    }

    [Fact]
    public void A_channel_that_is_not_a_ships_is_ignored()
    {
        var s = Run("<t> [Notice] <SHUDEvent_OnNotification> Added notification \"You have joined channel 'Voice Lobby'.").State;
        Assert.Null(s.Ship);
        Assert.False(s.InSeat);
    }

    [Fact]
    public void The_main_menu_is_out_of_every_seat_and_the_ship_stays_named()
    {
        var s = Run(Joined, Menu).State;
        Assert.Equal("Argo MOLE", s.Ship);
        Assert.False(s.InSeat);
    }

    [Fact]
    public void A_route_pick_sits_the_player_down_and_the_release_stands_them_up()
    {
        var picked = Run(Picked).State;
        Assert.Equal("ANVL_Gladiator", picked.Ship);
        Assert.True(picked.InSeat);
        Assert.False(Run(Picked, Released).State.InSeat);
    }

    [Fact]
    public void The_last_line_wins_when_the_channel_flickers()
    {
        Assert.True(Run(Joined, Left, Joined).State.InSeat);
        Assert.False(Run(Joined, Left, Joined, Left).State.InSeat);
    }

    [Fact]
    public void Reset_forgets_the_ship_and_the_seat()
    {
        var t = Run(Joined);
        t.Reset();
        Assert.Null(t.State.Ship);
        Assert.False(t.State.InSeat);
    }
}

public class SeatWatcherTests
{
    private const string Joined = "<2026-12-10T00:51:31.413Z> [Notice] <SHUDEvent_OnNotification> Added notification \"You have joined channel 'Argo MOLE : Zer0Grav'.\n";
    private const string Filler = "<2026-12-10T00:52:00.000Z> [Notice] <Other> some other line the game wrote here\n";

    private static void WithLog(Action<string, string> body)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try { body(dir, Path.Combine(dir, "Game.log")); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_seat_follows_the_log_as_it_grows()
    {
        WithLog((dir, log) =>
        {
            File.WriteAllText(log, Filler + Joined);
            var w = new GameLogShipWatcher();
            w.Poll(dir);
            Assert.Equal(new SeatState("Argo MOLE", true), w.Seat);
            File.AppendAllText(log, "<t> [Notice] <SHUDEvent_OnNotification> Added notification \"You have left the channel 'Argo MOLE : Zer0Grav'.\n");
            w.Poll(dir);
            Assert.Equal(new SeatState("Argo MOLE", false), w.Seat);
        });
    }

    [Fact]
    public void A_boarding_far_back_in_a_long_log_is_still_found_on_the_first_look()
    {
        WithLog((dir, log) =>
        {
            using (var f = new StreamWriter(log))
            {
                f.Write(Joined);
                for (var i = 0; i < 160_000; i++) f.Write(Filler); // ~12 MB after it
            }
            var w = new GameLogShipWatcher();
            w.Poll(dir);
            Assert.True(w.Seat.InSeat);
            Assert.Equal("Argo MOLE", w.Seat.Ship);
        });
    }

    [Fact]
    public void A_shorter_log_is_a_new_game_and_forgets_the_seat()
    {
        WithLog((dir, log) =>
        {
            File.WriteAllText(log, Filler + Filler + Filler + Joined);
            var w = new GameLogShipWatcher();
            w.Poll(dir);
            Assert.True(w.Seat.InSeat);
            File.WriteAllText(log, Filler);
            w.Poll(dir);
            Assert.Equal(new SeatState(null, false), w.Seat);
        });
    }

    [Fact]
    public void A_new_log_file_that_is_already_longer_is_still_a_new_game()
    {
        WithLog((dir, log) =>
        {
            File.WriteAllText(log, Joined);
            var w = new GameLogShipWatcher();
            w.Poll(dir);
            Assert.True(w.Seat.InSeat);
            File.Delete(log);
            File.WriteAllText(log, Filler + Filler + Filler + Filler);
            File.SetCreationTimeUtc(log, DateTime.UtcNow.AddMinutes(-30));
            w.Poll(dir);
            Assert.Equal(new SeatState(null, false), w.Seat);
        });
    }
}
