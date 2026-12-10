using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Capture;

/// <summary>A frame source that knows where the game window is (client area, screen pixels).</summary>
public interface IGameFrames : IFrameSource
{
    /// <summary>The game window at the last <see cref="IFrameSource.Capture"/>; null when it is absent.</summary>
    GameWindowInfo? GameWindow { get; }

    /// <summary>A piece of the game's client area (client pixels), or null when it cannot be copied.</summary>
    Frame? CaptureRegion(PixelRect clientRegion);
}

/// <summary>Where the last frame came from.</summary>
public enum CaptureRoute
{
    /// <summary>No game window, or nothing could be copied.</summary>
    None,

    /// <summary>The game window itself (Windows.Graphics.Capture): the overlay may be visible in captures.</summary>
    GameWindow,

    /// <summary>A screen copy (GDI BitBlt): the overlay must be excluded from capture first.</summary>
    ScreenCopy,
}

/// <summary>
/// The reader's frame source. Frames come from the game window when it can deliver them. When it cannot
/// but the game is still there, the reader copies the screen, and only after the overlay has been excluded
/// from capture: a screen copy with the overlay visible would read the overlay's own tags. When the game
/// window is absent, nothing is copied from the screen at all.
/// <para>
/// The overlay is visible in other people's captures only while the game window is the source. Not thread-safe
/// beyond its own lock; <see cref="Capture"/> and <see cref="CaptureRegion"/> may be called from different threads.
/// </para>
/// </summary>
public sealed class ReaderCapture : IFrameSource
{
    private readonly object _gate = new();
    private readonly IGameFrames _window;
    private readonly IGameFrames _screen;
    private readonly Func<bool, bool> _setOverlayExcluded;
    private bool? _excluded; // null until the overlay has been asked once: its real state is then unknown

    /// <param name="window">The game-window source (Windows.Graphics.Capture).</param>
    /// <param name="screen">The screen-copy fallback (GDI).</param>
    /// <param name="setOverlayExcluded">Excludes (true) or shows (false) the overlay in screen capture; returns false when it could not be applied.</param>
    /// <param name="preferScreenCopy">When it returns true the game window is not captured at all (no Windows capture border).</param>
    public ReaderCapture(IGameFrames window, IGameFrames screen, Func<bool, bool> setOverlayExcluded, Func<bool>? preferScreenCopy = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(setOverlayExcluded);
        _window = window;
        _screen = screen;
        _setOverlayExcluded = setOverlayExcluded;
        _preferScreenCopy = preferScreenCopy;
    }

    private readonly Func<bool>? _preferScreenCopy;

    /// <summary>True while the player chose the screen copy: the game window is then never captured, so Windows draws no capture border.</summary>
    private bool PreferScreen => _preferScreenCopy?.Invoke() == true;

    /// <summary>Where the last frame came from.</summary>
    public CaptureRoute Route { get; private set; }

    /// <summary>The game window at the last capture (from the game-window source).</summary>
    public GameWindowInfo? GameWindow => PreferScreen ? _screen.GameWindow : _window.GameWindow;

    public Frame? Capture()
    {
        lock (_gate)
        {
            if (!PreferScreen && _window.Capture() is { } frame)
            {
                Route = CaptureRoute.GameWindow;
                SetExcluded(false);
                return frame;
            }
            return ScreenFallback(() => _screen.Capture());
        }
    }

    /// <summary>A piece of the game's client area, from the game window when possible, else the screen (excluded first).</summary>
    public Frame? CaptureRegion(PixelRect clientRegion)
    {
        lock (_gate)
        {
            if (!PreferScreen && _window.CaptureRegion(clientRegion) is { } frame)
            {
                Route = CaptureRoute.GameWindow;
                SetExcluded(false);
                return frame;
            }
            return ScreenFallback(() => _screen.CaptureRegion(clientRegion));
        }
    }

    private Frame? ScreenFallback(Func<Frame?> copy)
    {
        if (PreferScreen)
        {
            // The screen source finds the game window itself, so it is asked to copy first (after the overlay is excluded).
            if (!SetExcluded(true))
            {
                Route = CaptureRoute.None;
                return null;
            }
            var copied = copy();
            if (_screen.GameWindow is null || copied is null)
            {
                Route = CaptureRoute.None;
                return null;
            }
            Route = CaptureRoute.ScreenCopy;
            return copied;
        }
        if (_window.GameWindow is null)
        {
            Route = CaptureRoute.None; // no game: nothing to copy, and the overlay is not drawn
            return null;
        }
        if (!SetExcluded(true))
        {
            Route = CaptureRoute.None; // the overlay is not known to be excluded: never copy the screen
            return null;
        }
        Route = CaptureRoute.ScreenCopy;
        return copy();
    }

    /// <summary>Applies the overlay state when it changes; true when the overlay is now in the wanted state.</summary>
    private bool SetExcluded(bool excluded)
    {
        if (_excluded == excluded) return true;
        if (!_setOverlayExcluded(excluded)) return false;
        _excluded = excluded;
        return true;
    }
}
