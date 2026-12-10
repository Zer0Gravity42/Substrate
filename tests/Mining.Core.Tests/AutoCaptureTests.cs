using Mining.Core.Health;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public class ReadDoubtTests
{
    private static readonly PixelRect Box = new(2640, 900, 330, 580);

    private static PanelReading Look(double? mass, char seat = 'Q', IReadOnlyList<PanelFigureLook>? figures = null) =>
        new(Box, mass, mass is null ? null : 10, mass is null ? null : 12.5, Badge.Easy, Box, mass is null ? null : 20.5,
            [new CompositionRow(100, "GOLD (ORE)", 500, Box)], 0.9) { Anchored = true, Seat = seat, Figures = figures };

    [Fact]
    public void A_look_that_agrees_with_what_settled_is_not_hard()
    {
        var look = Look(2614);
        Assert.Null(ReadDoubt.Of(look, look, look));
    }

    [Fact]
    public void A_look_still_settling_is_not_hard()
    {
        Assert.Null(ReadDoubt.Of(Look(2614), null, null));
    }

    [Fact]
    public void A_look_the_steadier_corrected_is_hard_and_keeps_the_raw_look()
    {
        var look = Look(1614);
        var doubt = ReadDoubt.Of(look, Look(2614), Look(2614));
        Assert.Equal(ReadDoubt.Corrected, doubt!.Reason);
        Assert.Same(look, doubt.Look);
    }

    [Fact]
    public void A_look_the_rock_checks_held_back_is_hard()
    {
        Assert.Equal(ReadDoubt.Held, ReadDoubt.Of(Look(2614), Look(2614), null)!.Reason);
    }

    [Fact]
    public void Labels_seen_with_no_figure_read_is_hard()
    {
        var unplaced = new PanelFigureLook("", [], false);
        Assert.Equal(ReadDoubt.NoFigures, ReadDoubt.Of(Look(null, figures: [unplaced, unplaced, unplaced]), null, null)!.Reason);
        Assert.Equal(ReadDoubt.NoFigures, ReadDoubt.Of(Look(null, seat: 'A'), null, null)!.Reason);
    }

    [Fact]
    public void A_reader_that_names_no_seat_is_never_judged()
    {
        Assert.Null(ReadDoubt.Of(Look(1614, seat: '\0'), Look(2614), Look(2614)));
    }
}

public class AutoCaptureTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 20, 0, 0, TimeSpan.Zero);
    private static readonly HealthSnapshot Health = new(0, 0, 0, 0, 0, HealthLevel.Green);
    private static readonly PixelRect Box = new(2640, 900, 330, 580);

    private static PanelReading Reading(double mass) =>
        new(Box, mass, 10, 12.5, Badge.Easy, Box, 20.5, [new CompositionRow(100, "GOLD (ORE)", 500, Box)], 0.9) { Seat = 'Q' };

    private static OverlayState Panel(double shown, string? doubt = null, double? looked = null, EngineStatus status = EngineStatus.Active) =>
        new(status, null, [], new PanelView(Reading(shown), new PanelValidation(true, null), null, []), Health, [],
            Doubt: doubt is null ? null : new ReadDoubt(doubt, Reading(looked ?? shown)));

    private static OverlayState Unread(int x = 2640) =>
        new(EngineStatus.Active, null, [], null, Health, [],
            Doubt: new ReadDoubt(ReadDoubt.NoFigures, Reading(1) with { Bounds = new PixelRect(x, 900, 330, 580), MassKg = null }));

    private static OverlayState Pings(PingState state, params string[] raws) =>
        new(EngineStatus.Active, null,
            raws.Select(r => new PingView(new PingResult(state, new PixelRect(1800, 650, 120, 46), null, [], r), new TagView(TagKind.Unsure, ""))).ToList(),
            null, Health, []);

    [Fact]
    public void Frames_the_reader_read_cleanly_are_saved_as_routine_ones()
    {
        var gate = new AutoCaptureGate();
        var panel = gate.Decide(T0, Panel(2614));
        Assert.Equal(AutoCaptureKind.Closeup, panel!.Kind);
        Assert.Equal(AutoCaptureGate.CloseUp, panel.Why);
        Assert.True(panel.Routine);
        var pings = gate.Decide(T0.AddSeconds(30), Pings(PingState.NoMatch, "5,200"));
        Assert.Equal(AutoCaptureKind.Pings, pings!.Kind);
        Assert.Equal(AutoCaptureGate.PingsSeen, pings.Why);
        Assert.True(pings.Routine);
        Assert.Equal(2, gate.Saved);
    }

    [Fact]
    public void A_screen_with_nothing_read_is_not_saved()
    {
        var gate = new AutoCaptureGate();
        Assert.Null(gate.Decide(T0, new OverlayState(EngineStatus.Active, null, [], null, Health, [])));
        Assert.Equal(0, gate.Saved);
    }

    [Fact]
    public void A_routine_save_does_not_hold_back_a_hard_one()
    {
        var gate = new AutoCaptureGate();
        Assert.True(gate.Decide(T0, Panel(2614))!.Routine);
        var hard = gate.Decide(T0.AddSeconds(2), Panel(3500, ReadDoubt.Corrected, looked: 1500));
        Assert.False(hard!.Routine);
    }

    [Fact]
    public void The_same_rock_is_saved_again_routinely_only_after_a_while()
    {
        var gate = new AutoCaptureGate();
        Assert.NotNull(gate.Decide(T0, Panel(2614)));
        Assert.Null(gate.Decide(T0.AddSeconds(30), Panel(2614)));
        Assert.NotNull(gate.Decide(T0.AddMinutes(3), Panel(2614)));
    }

    [Fact]
    public void A_corrected_look_and_an_unclear_ping_are_saved()
    {
        var gate = new AutoCaptureGate();
        var d = gate.Decide(T0, Panel(2614, ReadDoubt.Corrected, looked: 1614));
        Assert.Equal(AutoCaptureKind.Closeup, d!.Kind);
        Assert.Equal(ReadDoubt.Corrected, d.Why);
        var p = gate.Decide(T0.AddSeconds(30), Pings(PingState.Unclear, "5,2?0"));
        Assert.Equal(AutoCaptureKind.Pings, p!.Kind);
        Assert.Equal(2, gate.Saved);
    }

    [Fact]
    public void Saves_are_spaced_out_and_each_rock_is_saved_once_per_reason()
    {
        var gate = new AutoCaptureGate();
        Assert.NotNull(gate.Decide(T0, Panel(2614, ReadDoubt.Corrected, looked: 1614)));
        Assert.Null(gate.Decide(T0.AddSeconds(5), Panel(3500, ReadDoubt.Corrected))); // too soon
        Assert.Null(gate.Decide(T0.AddSeconds(25), Panel(2614, ReadDoubt.Corrected, looked: 2014))); // the same rock again
        Assert.NotNull(gate.Decide(T0.AddSeconds(50), Panel(2614, ReadDoubt.Held))); // the same rock, another trouble
        Assert.NotNull(gate.Decide(T0.AddSeconds(75), Panel(3500, ReadDoubt.Corrected)));
    }

    [Fact]
    public void An_unread_panel_is_saved_again_after_a_while_and_a_game_off_screen_never()
    {
        var gate = new AutoCaptureGate();
        Assert.NotNull(gate.Decide(T0, Unread()));
        Assert.Null(gate.Decide(T0.AddSeconds(30), Unread()));
        Assert.NotNull(gate.Decide(T0.AddMinutes(3), Unread()));
        Assert.Null(gate.Decide(T0.AddMinutes(10), Panel(1234, ReadDoubt.Held, status: EngineStatus.GameNotFocused)));
    }

    [Fact]
    public void Each_kind_stops_at_its_own_limit_and_the_session_is_full_when_both_have()
    {
        var gate = new AutoCaptureGate();
        for (var i = 0; i < AutoCaptureGate.MaxPerSession; i++)
            Assert.NotNull(gate.Decide(T0.AddMinutes(i), Panel(1000 + i, ReadDoubt.Corrected, looked: 9)));
        Assert.False(gate.Full);
        Assert.Null(gate.Decide(T0.AddHours(2), Panel(9999, ReadDoubt.Corrected, looked: 9)));
        for (var i = 0; i < AutoCaptureGate.MaxRoutinePerSession; i++)
            Assert.NotNull(gate.Decide(T0.AddDays(1).AddMinutes(i * 3), Panel(5000 + i)));
        Assert.True(gate.Full);
        Assert.Null(gate.Decide(T0.AddDays(2), Panel(9998)));
    }
}

public class AutoFolderBudgetTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_missing_folder_is_not_full_and_a_small_one_is_not_either()
    {
        var budget = new AutoFolderBudget();
        Assert.False(budget.Exceeded(Path.Combine(Path.GetTempPath(), "no-such-auto-" + Guid.NewGuid().ToString("N")), T0));
        var dir = Directory.CreateTempSubdirectory("auto-budget-");
        try
        {
            File.WriteAllBytes(Path.Combine(dir.FullName, "a.png"), new byte[1000]);
            Assert.False(new AutoFolderBudget().Exceeded(dir.FullName, T0));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void The_size_is_counted_again_only_after_the_recheck_interval()
    {
        var dir = Directory.CreateTempSubdirectory("auto-budget-");
        try
        {
            var budget = new AutoFolderBudget();
            Assert.False(budget.Exceeded(dir.FullName, T0));
            using (var big = File.Create(Path.Combine(dir.FullName, "big.png")))
                big.SetLength(AutoFolderBudget.MaxBytes);
            Assert.False(budget.Exceeded(dir.FullName, T0.AddSeconds(30))); // not counted again yet
            Assert.True(budget.Exceeded(dir.FullName, T0.Add(AutoFolderBudget.Recheck).AddSeconds(1)));
        }
        finally { dir.Delete(true); }
    }
}

public class ShipForCaptureTests
{
    [Theory]
    [InlineData('A', null, null, "gatac", "seat")]
    [InlineData('Q', "GATAC_Hyun", null, "argo", "seat")]
    [InlineData('\0', "GATAC_Hyun", "Argo MOLE", "gatac", "game log")]
    [InlineData('\0', "ARGO_MOLE", null, "argo", "game log")]
    [InlineData('\0', "AEGS_Avenger_Titan", "Argo MOLE", "argo", "loadout")]
    [InlineData('\0', null, null, "drake", "setting")]
    public void The_ship_comes_from_the_seat_then_the_game_log_then_the_loadout_then_the_setting(char seat, string? log, string? loadout, string want, string source)
    {
        var guess = ShipForCapture.Decide(seat, log, loadout, "drake");
        Assert.Equal(want, guess.Manufacturer);
        Assert.Equal(source, guess.Source);
    }
}
