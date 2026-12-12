using Mining.App.Overlay;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>
/// The pop-up's size comes from the ping's box, and the reader's box for one ping comes back at different heights from read to
/// read (32 to 54 px at 2160 lines in the read logs): drawn as read, the pop-up flicked between big and small.
/// </summary>
public class FarTagPlacerSizeTests
{
    private const int W = 3840, H = 2160;
    private static readonly PixelRect Big = new(1800, 1000, 148, 46);
    private static readonly PixelRect Small = new(1822, 1007, 104, 32); // the same centre as Big

    private static PingView Iron(PixelRect bounds) =>
        new(new PingResult(PingState.Match, bounds, 3200, [], "3200"), new TagView(TagKind.Resource, "Iron"));

    private static (int X, int Y) Centre(PixelRect r) => (r.X + r.Width / 2, r.Y + r.Height / 2);

    [Fact]
    public void A_box_that_comes_back_smaller_now_and_then_keeps_the_size()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Big), W, H);

        var drawn = placer.Place(Iron(Small), W, H);

        Assert.Equal(Big.Height, drawn!.Value.Height);
        Assert.Equal(Big.Width, drawn.Value.Width);
    }

    [Fact]
    public void A_box_that_stays_smaller_is_taken_after_a_while()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Big), W, H);

        PixelRect? drawn = null;
        for (var i = 0; i < FarTagPlacer.ShrinkAfter; i++)
            drawn = placer.Place(Iron(Small), W, H);

        Assert.Equal(Small.Height, drawn!.Value.Height);
    }

    [Fact]
    public void One_full_size_read_starts_the_count_again()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Big), W, H);
        for (var i = 0; i < FarTagPlacer.ShrinkAfter - 1; i++)
            placer.Place(Iron(Small), W, H);
        placer.Place(Iron(Big), W, H);

        var drawn = placer.Place(Iron(Small), W, H);

        Assert.Equal(Big.Height, drawn!.Value.Height);
    }

    [Fact]
    public void A_bigger_box_is_taken_at_once()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Small), W, H);

        Assert.Equal(Big, placer.Place(Iron(Big), W, H));
    }

    [Fact]
    public void The_held_size_follows_the_ping_as_it_moves()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Big), W, H);
        var moved = Small with { X = Small.X + 20, Y = Small.Y - 10 };

        var drawn = placer.Place(Iron(moved), W, H)!.Value;

        Assert.Equal(Big.Height, drawn.Height);
        Assert.Equal(Centre(moved), Centre(drawn));
    }

    [Fact]
    public void Another_ping_far_off_takes_its_own_size()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(Big), W, H);
        var other = Small with { X = 400, Y = 300 };

        Assert.Equal(other, placer.Place(Iron(other), W, H));
    }
}
