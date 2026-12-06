using Mining.Core.Pipeline;

namespace Mining.App.Services;

/// <summary>Remembers the last frame captured, for "that was wrong" saves. Thread-safe.</summary>
public sealed class LastFrameSource(IFrameSource inner) : IFrameSource
{
    private volatile Frame? _last;
    private Frame? _captured;

    public Frame? Last => _last;

    public Frame? Capture()
    {
        var frame = inner.Capture();
        if (frame is not null)
            _last = frame;
        Volatile.Write(ref _captured, frame);
        return frame;
    }

    /// <summary>The frame from the latest <see cref="Capture"/> since the last call (null if none or it captured nothing), then clears it.</summary>
    public Frame? TakeCaptured() => Interlocked.Exchange(ref _captured, null);
}

/// <summary>A frame and the reading made from it, for "that was wrong" saves.</summary>
public sealed record CapturedReading(Frame Frame, OverlayState State);

/// <summary>
/// Wraps the pipeline tick so the frame captured during a tick is stored together with that tick's
/// state: the saved PNG and JSON always agree. A tick that captured nothing (game not focused, no
/// capture) keeps the previous pair. Call <see cref="Tick"/> from one thread (the read loop).
/// </summary>
public sealed class ReadingRecorder(LastFrameSource frames, Func<OverlayState> tick)
{
    private volatile CapturedReading? _last;

    public CapturedReading? Last => _last;

    public OverlayState Tick()
    {
        frames.TakeCaptured(); // drop anything captured outside a tick
        var state = tick();
        if (frames.TakeCaptured() is { } frame)
            _last = new CapturedReading(frame, state);
        return state;
    }
}

/// <summary>
/// Replay loops its folder forever; its alerts (sounds and "Alert:" notices) belong to the first pass only,
/// so each distinct screenshot reading sounds once, not on every loop. The app window's test buttons do
/// not go through here.
/// </summary>
public static class ReplayAlerts
{
    /// <param name="pass">Completed passes through the folder before this reading's screenshot (0 = first pass).</param>
    public static OverlayState FirstPassOnly(OverlayState state, int pass)
    {
        ArgumentNullException.ThrowIfNull(state);
        return pass > 0 && state.NewAlerts.Count > 0 ? state with { NewAlerts = [] } : state;
    }
}

/// <summary>Replay mode: the "game" is always in front.</summary>
public sealed class AlwaysForeground : IForegroundProbe
{
    public bool GameIsForeground => true;
}

/// <summary>Captures nothing (replay folder without PNGs): the status then reads "Can't capture the screen".</summary>
public sealed class NoFrames : IFrameSource
{
    public Frame? Capture() => null;
}
