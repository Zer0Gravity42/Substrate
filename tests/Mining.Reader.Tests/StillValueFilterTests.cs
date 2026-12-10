using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;

namespace Mining.Reader.Tests;

/// <summary>A number that never moves is part of the cockpit, not a rock (the reference's still-value rule).</summary>
public class StillValueFilterTests
{
    private sealed class Script : IPingReader
    {
        public IReadOnlyList<PingReading> Next = [];
        public IReadOnlyList<PingReading> Read(Frame f) => Next;
    }

    private static readonly Frame Blank = new(10, 10, new byte[400]);
    private static readonly PixelRect Pill = new(300, 1800, 120, 30), Rock = new(1500, 900, 120, 30);

    private static PingReading Number(int n, PixelRect at) => new(PingReadKind.Number, at, n);

    private sealed class Clock { public DateTime Now = new(2026, 12, 10, 12, 0, 0); }

    private static (StillValueFilter Filter, Script Inner, Clock Clock) Make()
    {
        var inner = new Script();
        var clock = new Clock();
        return (new StillValueFilter(inner, () => clock.Now), inner, clock);
    }

    /// <summary>Reads every 200 ms for <paramref name="seconds"/>, returning the last look.</summary>
    private static IReadOnlyList<PingReading> Hold(StillValueFilter f, Clock clock, double seconds)
    {
        IReadOnlyList<PingReading> last = [];
        for (var t = 0.0; t <= seconds; t += 0.2)
        {
            last = f.Read(Blank);
            clock.Now = clock.Now.AddSeconds(0.2);
        }
        return last;
    }

    [Fact]
    public void A_number_that_stays_on_the_same_pixels_is_ignored_for_a_while_then_read_again()
    {
        Assert.Equal(15, StillValueFilter.StillAfterSeconds);
        Assert.Equal(60, StillValueFilter.IgnoreForSeconds);
        var (f, inner, clock) = Make();
        inner.Next = [Number(8390, Pill)];
        Assert.Single(Hold(f, clock, StillValueFilter.StillAfterSeconds - 1));
        Assert.Empty(Hold(f, clock, 2));                      // still for 15 s: cockpit furniture
        Assert.Empty(Hold(f, clock, StillValueFilter.IgnoreForSeconds - 5));
        clock.Now = clock.Now.AddSeconds(10);
        Assert.Single(f.Read(Blank));                           // the spot is looked at again after a minute
    }

    [Fact]
    public void A_number_that_sways_by_a_few_pixels_is_never_ignored()
    {
        var (f, inner, clock) = Make();
        for (var i = 0; i < 150; i++)
        {
            inner.Next = [Number(8390, Pill with { X = Pill.X + (i % 2 == 0 ? 0 : StillValueFilter.DriftPixels + 1) })];
            Assert.Single(f.Read(Blank));
            clock.Now = clock.Now.AddSeconds(0.2);
        }
    }

    [Fact]
    public void Looks_that_miss_it_do_not_start_the_count_again()
    {
        var (f, inner, clock) = Make();
        for (var i = 0; i < 100; i++)
        {
            inner.Next = i % 3 == 0 ? [] : [Number(8390, Pill)];
            f.Read(Blank);
            clock.Now = clock.Now.AddSeconds(0.2);
        }
        inner.Next = [Number(8390, Pill)];
        Assert.Empty(f.Read(Blank));
    }

    [Fact]
    public void Another_number_on_the_spot_starts_the_count_again()
    {
        var (f, inner, clock) = Make();
        inner.Next = [Number(8390, Pill)];
        Hold(f, clock, StillValueFilter.StillAfterSeconds - 2);
        inner.Next = [Number(4200, Pill)];
        f.Read(Blank);
        inner.Next = [Number(8390, Pill)];
        Assert.Single(Hold(f, clock, 5));
    }

    [Fact]
    public void Other_tags_are_read_while_one_spot_is_ignored()
    {
        var (f, inner, clock) = Make();
        inner.Next = [Number(8390, Pill)];
        Hold(f, clock, StillValueFilter.StillAfterSeconds + 1);
        inner.Next = [Number(8390, Pill), Number(11700, Rock)];
        Assert.Equal(11700, Assert.Single(f.Read(Blank)).Number);
    }
}
