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
    public void The_group_follows_every_whole_pixel_change_as_it_happens()
    {
        // 2 px of dead band made the group move a few times a second in steps of 2 to 9 px (follow-timing.txt, 2026-12-07).
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (0, 0));
        foreach (var (dx, dy) in new[] { (1, 0), (2, 1), (2, 2), (3, 2), (3, 4) })
        {
            h.Screen = Scene(dx, dy);
            h.Follower.Tick();
            Assert.Equal(dx, h.Applied[^1].X, 0.6);
            Assert.Equal(dy, h.Applied[^1].Y, 0.6);
        }
    }

    [Fact]
    public void The_drift_a_read_held_back_is_added()
    {
        var h = new Harness();
        h.Follower.Restart(true, Reading(), Scene(0, 0), (1, -1));
        Assert.Equal(1, h.Applied[0].X, 0.6);
        Assert.Equal(-1, h.Applied[0].Y, 0.6);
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
        // Each restart starts the group where the labels are now (9, 9 here); the stale result adds nothing after the second one.
        Assert.Equal(2, applied.Count);
        Assert.All(applied, a => { Assert.Equal(9, a.Item1, 0.6); Assert.Equal(9, a.Item2, 0.6); });
    }
}

public class PanelFollowerRestartTests
{
    [Fact]
    public void A_new_read_starts_the_group_where_the_labels_are_now_not_where_the_read_saw_them()
    {
        // The read's frame has the labels at (0, 0); by the time it is drawn the HUD has swayed to (8, 4).
        var screen = SceneAt(8, 4);
        var applied = new List<(double X, double Y)>();
        var follower = new PanelFollower(r => CutOf(screen, r), (x, y) => applied.Add((x, y)), a => a(), work => { work(); return Task.CompletedTask; });

        follower.Restart(true, ReadingAt(), SceneAt(0, 0), (3, 1));

        var start = Assert.Single(applied);
        Assert.Equal(11, start.X, 0.6); // held 3 + the 8 px the labels have moved since the read's frame
        Assert.Equal(5, start.Y, 0.6);
        Assert.Equal(0, follower.Tracked); // the first match is the start, not a tracked frame
    }

    private const int W = 1200, H = 900;

    private static Frame SceneAt(int dx, int dy)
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

    private static Frame CutOf(Frame f, PixelRect r)
    {
        var p = new Frame(r.Width, r.Height, new byte[r.Width * r.Height * 4]);
        for (var y = 0; y < r.Height; y++)
            Array.Copy(f.Bgra, ((r.Y + y) * f.Width + r.X) * 4, p.Bgra, y * r.Width * 4, r.Width * 4);
        return p;
    }

    private static PanelReading ReadingAt() =>
        new(new PixelRect(294, 368, 251, 337), 1000, 10, 1, Badge.Unknown, default, 1, [], 0.9) { Anchored = true };
}

public class PanelFollowerGlideTests
{
    [Fact]
    public void A_restart_while_following_glides_to_the_labels_in_small_steps()
    {
        // Following at (0, 0); the next read puts the labels 6 px along: the group glides 2 px a match, not 6 at once.
        var screen = SceneAt(0, 0);
        var applied = new List<(double X, double Y)>();
        var follower = new PanelFollower(r => CutOf(screen, r), (x, y) => applied.Add((x, y)), a => a(), work => { work(); return Task.CompletedTask; });
        follower.Restart(true, ReadingAt(), SceneAt(0, 0), (0, 0));
        follower.Tick();
        var before = applied.Count;

        screen = SceneAt(6, 0);
        follower.Restart(true, ReadingAt(), SceneAt(0, 0), (0, 0));
        Assert.Equal(0, applied[^1].X, 0.6); // the group holds its place when the read arrives
        for (var i = 0; i < 4; i++)
            follower.Tick();

        var glide = applied.Skip(before).Select(a => a.X).ToList();
        Assert.Equal([2, 4, 6, 6], glide.Skip(1).Take(4).Select(x => Math.Round(x)).ToArray());
        Assert.All(glide.Zip(glide.Skip(1), (a, b) => Math.Abs(b - a)), step => Assert.True(step <= 2.0001));
    }

    [Fact]
    public void A_restart_keeps_the_panel_where_it_was_on_screen_when_the_drawn_place_moves()
    {
        // The labels sit 5 px along; the first read follows them (shift 5). The next read's bounds are 5 px along too, so the group
        // is drawn 5 px along and the shift must drop to 0 at once: holding 5 would move the panel 5 px on screen.
        var screen = SceneAt(5, 0);
        var applied = new List<(double X, double Y)>();
        var follower = new PanelFollower(r => CutOf(screen, r), (x, y) => applied.Add((x, y)), a => a(), work => { work(); return Task.CompletedTask; });
        follower.Restart(true, ReadingAt(), SceneAt(0, 0), (0, 0));
        follower.Restart(true, ReadingAt(5), SceneAt(5, 0), (0, 0));
        Assert.Equal(5, applied[^2].X, 0.6);
        Assert.Equal(0, applied[^1].X, 0.6);
        for (var i = 0; i < 4; i++)
            follower.Tick();
        Assert.Equal(0, applied[^1].X, 0.6);
    }

    private const int W = 1200, H = 900;

    private static Frame SceneAt(int dx, int dy)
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

    private static Frame CutOf(Frame f, PixelRect r)
    {
        var p = new Frame(r.Width, r.Height, new byte[r.Width * r.Height * 4]);
        for (var y = 0; y < r.Height; y++)
            Array.Copy(f.Bgra, ((r.Y + y) * f.Width + r.X) * 4, p.Bgra, y * r.Width * 4, r.Width * 4);
        return p;
    }

    private static PanelReading ReadingAt(int dx = 0) =>
        new(new PixelRect(294 + dx, 368, 251, 337), 1000, 10, 1, Badge.Unknown, default, 1, [], 0.9) { Anchored = true };
}

public class PanelFollowerEaseTests
{
    [Fact]
    public void A_pixel_or_more_passes_straight_through()
    {
        Assert.Equal((4.0, -2.0), PanelFollower.Ease((3, -2), (4, -2)));
        Assert.Equal((9.0, 5.0), PanelFollower.Ease((3, -2), (9, 5)));
    }

    [Fact]
    public void A_fraction_of_a_pixel_moves_the_group_part_way_and_it_catches_up()
    {
        // Slow sway: the labels move 0.3 px a match. The group moves every match and stays within a pixel of them.
        var shown = (X: 0.0, Y: 0.0);
        var moves = new List<double>();
        for (var i = 1; i <= 30; i++)
        {
            var next = PanelFollower.Ease(shown, (0.3 * i, 0));
            moves.Add(next.X - shown.X);
            shown = next;
            Assert.InRange(0.3 * i - shown.X, 0, 1.0);
        }
        Assert.All(moves, m => Assert.InRange(m, 0.01, 0.6));
    }

    [Fact]
    public void A_wobble_of_a_tenth_of_a_pixel_barely_moves_the_group()
    {
        var shown = (X: 5.0, Y: 5.0);
        var wobble = new[] { 0.1, -0.1, 0.12, -0.08, 0.1, -0.1, 0.09, -0.11 };
        foreach (var w in wobble)
        {
            shown = PanelFollower.Ease(shown, (5 + w, 5 - w));
            Assert.InRange(shown.X, 4.95, 5.05);
            Assert.InRange(shown.Y, 4.95, 5.05);
        }
    }
}
