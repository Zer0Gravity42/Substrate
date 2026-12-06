using Mining.App.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class PanelFollowerTests
{
    private const int W = 1200, H = 900;

    // Made-up label bars at the label column of a panel anchored at (300, 400), moved by (dx, dy).
    private static Frame Scene(int dx, int dy)
    {
        var f = new Frame(W, H, new byte[W * H * 4]);
        for (var i = 0; i < f.Bgra.Length; i += 4) { f.Bgra[i] = 50; f.Bgra[i + 1] = 30; f.Bgra[i + 2] = 20; f.Bgra[i + 3] = 255; }
        var bars = new Random(11);
        for (var row = 0; row < 3; row++)
        {
            var x = 300 + dx;
            for (var k = 0; k < 9; k++)
            {
                var len = 4 + bars.Next(10);
                for (var yy = 400 + dy + row * 25; yy < 411 + dy + row * 25; yy++)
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

    private static Frame Piece(Frame f, PixelRect r)
    {
        var p = new Frame(r.Width, r.Height, new byte[r.Width * r.Height * 4]);
        for (var y = 0; y < r.Height; y++)
            Array.Copy(f.Bgra, ((r.Y + y) * f.Width + r.X) * 4, p.Bgra, y * r.Width * 4, r.Width * 4);
        return p;
    }

    private static PanelReading Reading(bool anchored = true) =>
        new(new PixelRect(294, 368, 251, 337), 1000, 10, 1, Badge.Unknown, default, 1, [], 0.9) { Anchored = anchored };

    private sealed class Harness
    {
        public Frame Screen = Scene(0, 0);
        public List<(double X, double Y)> Applied { get; } = [];
        public PanelFollower Follower { get; }

        public Harness() => Follower = new PanelFollower(r => Piece(Screen, r), (x, y) => Applied.Add((x, y)), a => a(),
            work => { work(); return Task.CompletedTask; });
    }

    [Fact]
    public void Each_frame_moves_the_group_by_how_far_the_labels_moved()
    {
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (0, 0));
        h.Screen = Scene(6, -3);
        h.Follower.Tick();
        h.Screen = Scene(11, -7);
        h.Follower.Tick();

        Assert.Equal(3, h.Applied.Count);
        Assert.Equal(6, h.Applied[1].X, 0.6);
        Assert.Equal(-3, h.Applied[1].Y, 0.6);
        Assert.Equal(11, h.Applied[2].X, 0.6);
        Assert.Equal(-7, h.Applied[2].Y, 0.6);
        Assert.Equal(2, h.Follower.Tracked);
    }

    [Fact]
    public void A_pixel_of_dither_in_the_match_does_not_move_the_group_but_real_sway_does()
    {
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (0, 0));
        h.Screen = Scene(8, 4);
        h.Follower.Tick();
        var settled = h.Applied[^1];

        foreach (var (dx, dy) in new[] { (9, 4), (7, 5), (8, 3), (9, 5) }) // the match wandering by a pixel round the same place
        {
            h.Screen = Scene(dx, dy);
            h.Follower.Tick();
            Assert.Equal(settled, h.Applied[^1]);
        }

        h.Screen = Scene(14, 4); // the HUD really moved
        h.Follower.Tick();
        Assert.Equal(14, h.Applied[^1].X, 0.6);
    }

    [Fact]
    public void The_drift_a_read_held_back_is_added()
    {
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (1, -1));
        Assert.Equal((1d, -1d), h.Applied[0]);
        h.Screen = Scene(4, 4);
        h.Follower.Tick();
        Assert.Equal(5, h.Applied[^1].X, 0.6);
        Assert.Equal(3, h.Applied[^1].Y, 0.6);
    }

    [Fact]
    public void Switched_off_or_a_reader_without_its_label_column_it_does_not_follow()
    {
        var h = new Harness();
        h.Follower.Restart(false, Reading(), Scene(0, 0), (2, 2));
        Assert.False(h.Follower.Active);
        h.Follower.Restart(true, Reading(anchored: false), Scene(0, 0), (2, 2));
        Assert.False(h.Follower.Active);
        h.Follower.Tick();
        Assert.All(h.Applied, a => Assert.Equal((0d, 0d), a));
    }

    [Fact]
    public void A_frame_without_the_labels_keeps_the_last_shift()
    {
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (0, 0));
        h.Screen = Scene(5, 5);
        h.Follower.Tick();
        h.Screen = new Frame(W, H, new byte[W * H * 4]);
        h.Follower.Tick();
        Assert.Equal(2, h.Applied.Count); // nothing applied for the blank frame
    }

    [Fact]
    public void A_match_finishing_after_the_next_read_is_dropped()
    {
        Action? pending = null;
        var applied = new List<(double, double)>();
        var screen = Scene(9, 9);
        var follower = new PanelFollower(r => Piece(screen, r), (x, y) => applied.Add((x, y)), a => pending = a,
            work => { work(); return Task.CompletedTask; });
        follower.Restart(true, Reading(), Scene(0, 0), (0, 0));
        follower.Tick();                 // the match is done, its result waits for the UI thread
        follower.Restart(true, Reading(), Scene(0, 0), (0, 0)); // a new read
        pending!();                      // the old result arrives
        Assert.Equal([(0d, 0d), (0d, 0d)], applied);
    }
}
