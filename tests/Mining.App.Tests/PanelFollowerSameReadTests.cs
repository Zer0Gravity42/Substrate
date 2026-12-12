using Mining.App.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>
/// Between two looks at the panel, every tick hands the overlay the last read again with a newer frame. The follower must
/// keep following from that read's own frame; re-cutting at the old read's place on the newer frame took the sway since the
/// read as no movement and slid the group back by it.
/// </summary>
public class PanelFollowerSameReadTests
{
    private const int W = 1200, H = 900;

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

    private static PanelReading Reading(int dx = 0) =>
        new(new PixelRect(294 + dx, 368, 251, 337), 1000, 10, 1, Badge.Unknown, default, 1, [], 0.9) { Anchored = true };

    private sealed class Harness
    {
        public Frame Screen = Scene(0, 0);
        public double Now;
        public PanelFollower Follower { get; }

        public Harness() => Follower = new PanelFollower(r => Piece(Screen, r), (_, _) => { }, a => a(),
            work => { work(); return Task.CompletedTask; }, () => Now);

        public void Frame(int dx, int dy)
        {
            Screen = Scene(dx, dy);
            Now += 16;
            Follower.Tick();
        }
    }

    [Fact]
    public void The_same_read_handed_on_again_keeps_the_sway_since_it()
    {
        var h = new Harness();
        var read = Reading();
        h.Follower.Restart(read, Scene(0, 0), (0, 0));
        h.Frame(3, -2);
        h.Frame(5, -3);

        // A tick that did not look at the panel: the same read, with this tick's (newer) frame.
        h.Follower.Restart(read, Scene(5, -3), (0, 0));
        for (var i = 0; i < 12; i++)
            h.Frame(5, -3);

        Assert.Equal(5, h.Follower.Shown.X, 0.6);
        Assert.Equal(-3, h.Follower.Shown.Y, 0.6);

        h.Frame(7, -3);
        Assert.Equal(7, h.Follower.Shown.X, 0.6);
        Assert.Equal(-3, h.Follower.Shown.Y, 0.6);
    }

    [Fact]
    public void Held_drift_taken_in_on_the_same_read_keeps_the_panel_still_on_screen()
    {
        // The drawn place moves by what the pinner takes in, so the shift moves the other way by the same amount.
        var h = new Harness();
        var read = Reading();
        h.Follower.Restart(read, Scene(0, 0), (2, 0));
        Assert.Equal(2, h.Follower.Shown.X, 0.6);

        h.Follower.Restart(read, Scene(0, 0), (0, 0));
        for (var i = 0; i < 12; i++)
            h.Frame(0, 0);

        Assert.Equal(0, h.Follower.Shown.X, 0.6);
        Assert.Equal(0, h.Follower.Shown.Y, 0.6);
    }

    [Fact]
    public void A_new_read_still_restarts_from_its_own_frame()
    {
        var h = new Harness();
        h.Follower.Restart(Reading(), Scene(0, 0), (0, 0));
        h.Frame(3, 0);

        // A real new look: its bounds are where the labels were in its frame, so the drawn place moves and the shift starts
        // again from there.
        h.Follower.Restart(Reading(dx: 3), Scene(3, 0), (0, 0));
        for (var i = 0; i < 12; i++)
            h.Frame(3, 0);

        Assert.Equal(0, h.Follower.Shown.X, 0.6);
    }
}
