using Mining.App.Overlay;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class FarTagPlacerTests
{
    private const int W = 3840, H = 2160;
    private static readonly PixelRect At = new(1800, 1000, 36, 14);

    private static PingView Ping(TagKind kind, string text, PixelRect bounds, int? number = 3200, PingState state = PingState.Match) =>
        new(new PingResult(state, bounds, number, [], number?.ToString(System.Globalization.CultureInfo.InvariantCulture)), new TagView(kind, text));

    private static PingView Iron(PixelRect bounds) => Ping(TagKind.Resource, "Iron", bounds);

    [Fact]
    public void PlacesAtThePingsBounds()
    {
        Assert.Equal(At, new FarTagPlacer().Place(Iron(At), W, H));
    }

    [Fact]
    public void JitterKeepsPlace()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(At), W, H);

        Assert.Equal(At, placer.Place(Iron(new PixelRect(At.X + 1, At.Y + 1, At.Width + 1, At.Height - 1)), W, H));
    }

    [Fact]
    public void FarMoveReplacesAtOnce()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(At), W, H);
        var far = At with { X = At.X + 300, Y = At.Y - 40 };

        Assert.Equal(far, placer.Place(Iron(far), W, H));
    }

    [Fact]
    public void NoPingReturnsNull()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(At), W, H);

        Assert.Null(placer.Place(null, W, H));
        Assert.Equal(At, placer.Place(Iron(At with { X = At.X + 1 }), W, H));
    }

    [Fact]
    public void FrameSizeChangeStartsFresh()
    {
        var placer = new FarTagPlacer();
        placer.Place(Iron(At), W, H);
        var near = At with { X = At.X + 1 };

        Assert.Equal(near, placer.Place(Iron(near), 2560, 1440));
    }

    [Fact]
    public void PickSkipsShipGroupsAndTakesTheFirstDrawnTag()
    {
        var ship = Ping(TagKind.Ship, "Ship", new PixelRect(476, 938, 291, 31), null, PingState.Ship);
        var state = Make.State(EngineStatus.Active, pings: [ship, Ping(TagKind.Target, "Gold", At), Iron(new PixelRect(400, 300, 36, 14))]);

        Assert.Equal("Gold", FarTagPlacer.Pick(state)?.Tag.Text);
        Assert.Null(FarTagPlacer.Pick(Make.State(EngineStatus.Active, pings: [ship])));
    }

    [Fact]
    public void OnlyANumberReadIsANumberRead()
    {
        Assert.True(FarTagPlacer.IsNumberRead(Iron(At)));
        Assert.False(FarTagPlacer.IsNumberRead(Ping(TagKind.Resource, "Iron", At, null)));
        Assert.False(FarTagPlacer.IsNumberRead(Ping(TagKind.Salvage, "Salvage", At, 4000, PingState.Salvage)));
    }
}
