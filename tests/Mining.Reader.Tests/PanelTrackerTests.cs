using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public class PanelTrackerTests
{
    private const int W = 1200, H = 900;

    /// <summary>A dark frame with made-up "labels" (bright bars of varied length) drawn at the panel's label column, moved by (dx, dy).</summary>
    private static Frame Scene(int dx, int dy, int seed = 5)
    {
        var rng = new Random(seed);
        var f = new Frame(W, H, new byte[W * H * 4]);
        for (var i = 0; i < f.Bgra.Length; i += 4)
        {
            var v = (byte)(30 + rng.Next(20));
            f.Bgra[i] = (byte)(v + 20); f.Bgra[i + 1] = v; f.Bgra[i + 2] = (byte)(v / 2); f.Bgra[i + 3] = 255;
        }
        var bars = new Random(11);
        for (var row = 0; row < 3; row++)
        {
            var y = 400 + dy + row * 25;
            var x = 300 + dx;
            for (var k = 0; k < 9; k++)
            {
                var len = 4 + bars.Next(10);
                for (var yy = y; yy < y + 11; yy++)
                    for (var xx = x; xx < x + len; xx++)
                    {
                        var i = (yy * W + xx) * 4;
                        f.Bgra[i] = 60; f.Bgra[i + 1] = 170; f.Bgra[i + 2] = 240;
                    }
                x += len + 3;
            }
        }
        return f;
    }

    // The panel bounds a reading gives for labels whose anchor is (300, 400), at one unit per pixel.
    private static readonly PixelRect Bounds = new(300 - 6, 400 - 32, 251, 337);

    private static Frame Piece(Frame f, PixelRect r)
    {
        var p = new Frame(r.Width, r.Height, new byte[r.Width * r.Height * 4]);
        for (var y = 0; y < r.Height; y++)
            Array.Copy(f.Bgra, ((r.Y + y) * f.Width + r.X) * 4, p.Bgra, y * r.Width * 4, r.Width * 4);
        return p;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, -4)]
    [InlineData(-15, 11)]
    [InlineData(12, 12)]
    public void The_label_column_is_found_where_the_panel_moved(int dx, int dy)
    {
        var tracker = PanelTracker.From(Scene(0, 0), Bounds)!;
        var at = tracker.SearchRect();
        var shift = tracker.Track(Piece(Scene(dx, dy, seed: 9), at), at);
        Assert.NotNull(shift);
        Assert.Equal(dx, shift!.Value.Dx, 0.6);
        Assert.Equal(dy, shift.Value.Dy, 0.6);
        Assert.True(shift.Value.Score > 0.8);
    }

    [Fact]
    public void The_next_search_follows_the_last_find()
    {
        var tracker = PanelTracker.From(Scene(0, 0), Bounds)!;
        var first = tracker.SearchRect();
        var moved = tracker.SearchRect(new TrackShift(30, -20, 0.9));
        Assert.Equal(first.X + 30, moved.X); // the reach at 900 lines is 15 px
        Assert.Equal(first.Y - 20, moved.Y);
        // and keeps going when the panel keeps going
        var at = moved;
        var shift = tracker.Track(Piece(Scene(40, -28, seed: 3), at), at);
        Assert.Equal(40, shift!.Value.Dx, 0.6);
        Assert.Equal(-28, shift.Value.Dy, 0.6);
    }

    [Fact]
    public void A_panel_that_has_gone_is_no_match()
    {
        var tracker = PanelTracker.From(Scene(0, 0), Bounds)!;
        var empty = new Frame(W, H, new byte[W * H * 4]);
        var rng = new Random(2);
        rng.NextBytes(empty.Bgra);
        var at = tracker.SearchRect();
        Assert.Null(tracker.Track(Piece(empty, at), at));
    }

    [Fact]
    public void A_panel_at_the_frame_edge_gives_no_tracker()
    {
        Assert.Null(PanelTracker.From(Scene(0, 0), new PixelRect(-50, 400, 251, 337)));
        Assert.Null(PanelTracker.From(Scene(0, 0), new PixelRect(10, 10, 0, 0)));
    }

    [Fact]
    public void Its_search_piece_stays_inside_the_frame()
    {
        var tracker = PanelTracker.From(Scene(0, 0), Bounds)!;
        var r = tracker.SearchRect(new TrackShift(-5000, 5000, 1));
        Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.Width <= W && r.Y + r.Height <= H);
    }
}
