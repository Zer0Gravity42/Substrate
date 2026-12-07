using Mining.Core.Training;

namespace Mining.Core.Tests;

/// <summary>
/// Automatic capture of the refinery terminal (owner, 2026-12-07: the refinery was meant to capture by itself while its
/// reader is checked). A frame is saved when a terminal is on screen, spaced out and capped, so standing at it does not
/// fill the disk with 10 MB frames.
/// </summary>
public class RefineryCaptureGateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_first_sight_of_a_terminal_is_saved()
    {
        Assert.True(new RefineryCaptureGate().Due(T0));
    }

    [Fact]
    public void A_terminal_that_stays_up_is_saved_again_only_after_the_spacing()
    {
        var gate = new RefineryCaptureGate();
        Assert.True(gate.Due(T0));
        Assert.False(gate.Due(T0.AddSeconds(5)));
        Assert.False(gate.Due(T0.AddSeconds(19)));
        Assert.True(gate.Due(T0.AddSeconds(20)));
        Assert.False(gate.Due(T0.AddSeconds(25)));
    }

    [Fact]
    public void A_clock_that_goes_back_does_not_block_saving_for_ever()
    {
        var gate = new RefineryCaptureGate();
        Assert.True(gate.Due(T0));
        Assert.True(gate.Due(T0.AddMinutes(-5)));
    }

    [Fact]
    public void No_more_than_the_cap_are_saved_in_a_session()
    {
        var gate = new RefineryCaptureGate();
        var saved = 0;
        for (var i = 0; i < RefineryCaptureGate.MaxPerSession + 20; i++)
            if (gate.Due(T0.AddMinutes(i))) saved++;
        Assert.Equal(RefineryCaptureGate.MaxPerSession, saved);
        Assert.True(gate.Full);
    }
}
