using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Capture;

namespace Mining.Reader.Tests;

/// <summary>The reader's routing between the game window and the screen copy, with fake sources.</summary>
public sealed class ReaderCaptureTests
{
    private static readonly GameWindowInfo Game = new(new PixelRect(0, 0, 10, 10), @"\\.\DISPLAY1", 1.0);

    [Fact]
    public void Game_window_frame_is_used_and_the_screen_is_never_copied()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));

        Assert.NotNull(capture.Capture());
        Assert.NotNull(capture.Capture());

        Assert.DoesNotContain(log, entry => entry.StartsWith("screen"));
        Assert.Equal(CaptureRoute.GameWindow, capture.Route);
        Assert.Equal(["window.capture", "overlay:False", "window.capture"], log); // the overlay change is made once
    }

    [Fact]
    public void Without_the_game_nothing_is_copied_and_the_overlay_is_left_alone()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = null, Window = null };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));

        Assert.Null(capture.Capture());

        Assert.Equal(["window.capture"], log);
        Assert.Equal(CaptureRoute.None, capture.Route);
    }

    [Fact]
    public void Screen_copy_excludes_the_overlay_before_it_copies()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = null, Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));

        Assert.NotNull(capture.Capture());

        Assert.Equal(["window.capture", "overlay:True", "screen.capture"], log);
        Assert.Equal(CaptureRoute.ScreenCopy, capture.Route);
    }

    [Fact]
    public void No_screen_copy_happens_when_the_overlay_cannot_be_excluded()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = null, Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => false);

        Assert.Null(capture.Capture());

        Assert.DoesNotContain(log, entry => entry.StartsWith("screen"));
        Assert.Equal(CaptureRoute.None, capture.Route);
    }

    [Fact]
    public void Falling_back_again_after_the_window_returns_to_the_excluded_state()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));

        capture.Capture();          // window: overlay shown
        window.Next = null;
        capture.Capture();          // window fails: overlay excluded, then the screen copy
        window.Next = Solid();
        capture.Capture();          // window back: overlay shown again

        Assert.Equal(
            ["window.capture", "overlay:False",   // window frame: overlay shown
             "window.capture", "overlay:True", "screen.capture", // window fails: excluded, then the screen copy
             "window.capture", "overlay:False"],  // window back: shown again
            log);
    }

    [Fact]
    public void Region_copies_follow_the_same_rules()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Region = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Region = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));
        var piece = new PixelRect(1, 1, 8, 8);

        Assert.NotNull(capture.CaptureRegion(piece));
        window.Region = null;
        Assert.NotNull(capture.CaptureRegion(piece));

        Assert.Equal(
            ["window.region", "overlay:False", "window.region", "overlay:True", "screen.region"],
            log);
    }

    [Fact]
    public void Reading_is_not_affected_by_the_overlay_being_visible_when_the_window_source_is_used()
    {
        // The window source never shows the overlay's pixels: the router needs no copy from the screen then.
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded));

        for (var i = 0; i < 5; i++) capture.Capture();

        Assert.DoesNotContain(log, entry => entry.StartsWith("screen"));
    }

    [Fact]
    public void With_the_screen_copy_preferred_the_game_window_is_never_captured()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded), () => true);

        Assert.NotNull(capture.Capture());
        Assert.NotNull(capture.Capture());

        Assert.DoesNotContain(log, entry => entry.StartsWith("window"));
        Assert.Equal(["overlay:True", "screen.capture", "screen.capture"], log); // excluded once, before the first copy
        Assert.Equal(CaptureRoute.ScreenCopy, capture.Route);
    }

    [Fact]
    public void With_the_screen_copy_preferred_the_game_window_info_comes_from_the_screen_source()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = null };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded), () => true);

        capture.Capture();

        Assert.Equal(Game, capture.GameWindow);
    }

    [Fact]
    public void With_the_screen_copy_preferred_and_no_game_nothing_is_returned()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = null, Window = null };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded), () => true);

        Assert.Null(capture.Capture());

        Assert.DoesNotContain(log, entry => entry.StartsWith("window"));
        Assert.Equal(CaptureRoute.None, capture.Route);
    }

    [Fact]
    public void Region_copies_use_the_screen_when_it_is_preferred()
    {
        var log = new List<string>();
        var window = new FakeGameFrames("window", log) { Region = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Region = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded), () => true);

        Assert.NotNull(capture.CaptureRegion(new PixelRect(1, 1, 8, 8)));

        Assert.Equal(["overlay:True", "screen.region"], log);
    }

    [Fact]
    public void Switching_the_preference_takes_effect_on_the_next_capture()
    {
        var log = new List<string>();
        var prefer = false;
        var window = new FakeGameFrames("window", log) { Next = Solid(), Window = Game };
        var screen = new FakeGameFrames("screen", log) { Next = Solid(), Window = Game };
        var capture = new ReaderCapture(window, screen, excluded => Record(log, excluded), () => prefer);

        capture.Capture();
        prefer = true;
        capture.Capture();

        Assert.Equal(["window.capture", "overlay:False", "overlay:True", "screen.capture"], log);
    }

    private static bool Record(List<string> log, bool excluded)
    {
        log.Add($"overlay:{excluded}");
        return true;
    }

    private static Frame Solid() => new(2, 2, new byte[16]);

    private sealed class FakeGameFrames(string name, List<string> log) : IGameFrames
    {
        public Frame? Next { get; set; }
        public Frame? Region { get; set; }
        public GameWindowInfo? Window { get; set; }
        public GameWindowInfo? GameWindow => Window;

        public Frame? Capture()
        {
            log.Add($"{name}.capture");
            return Next;
        }

        public Frame? CaptureRegion(PixelRect clientRegion)
        {
            log.Add($"{name}.region");
            return Region;
        }
    }
}
