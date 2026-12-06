using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel.Shape;

namespace Mining.App.Overlay;

/// <summary>
/// Moves the overlay's panel group with the game's panel on every display frame, between reads (owner, 2026-12-04: "it
/// needs to move like on frame, at least 60 FPS"). Each read that found the panel by its label column restarts it with a
/// <see cref="PanelTracker"/> cut from that read's frame; then, once per display frame (<see cref="Tick"/>), a small piece of
/// the screen round the labels is captured and matched off the UI thread, one at a time, and the group's shift is set to
/// the read's held-back drift plus how far the labels have moved since that frame. A frame where the labels are not found
/// keeps the last shift. UI thread only, except the matching it starts.
/// </summary>
public sealed class PanelFollower
{
    private readonly Func<PixelRect, Frame?> _capture;
    private readonly Action<double, double> _apply;
    private readonly Action<Action> _post;
    private readonly Func<Action, Task> _run;
    private PanelTracker? _tracker;
    private TrackShift? _last;
    private (int X, int Y) _held;
    private int _generation;
    private bool _busy;
    private double _shownX, _shownY;

    /// <param name="capture">Captures a piece of the game's client area (client pixels).</param>
    /// <param name="apply">Sets the group's shift in frame pixels (UI thread).</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="run">Runs the matching off the UI thread; tests pass a synchronous runner.</param>
    public PanelFollower(Func<PixelRect, Frame?> capture, Action<double, double> apply, Action<Action> post, Func<Action, Task>? run = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _post = post ?? throw new ArgumentNullException(nameof(post));
        _run = run ?? (work => Task.Run(() =>
        {
            using var lowered = ReaderThreads.Lowered();
            work();
        }));
    }

    /// <summary>True while a panel is being followed.</summary>
    public bool Active => _tracker is not null;

    /// <summary>Matches done since start (for a frame-rate figure).</summary>
    public int Tracked { get; private set; }

    /// <summary>
    /// A new read was drawn. Follows its panel when following is on, the read found the panel by its label column and its
    /// frame is known; otherwise stops. <paramref name="held"/> is the part of the read's drift the drawing held back
    /// (<see cref="PanelPinner.Unapplied"/>); the group starts at that shift.
    /// </summary>
    public void Restart(bool follow, PanelReading? reading, Frame? frame, (int X, int Y) held)
    {
        _generation++;
        _last = null;
        _held = held;
        _tracker = follow && reading is { Anchored: true } r && frame is not null ? PanelTracker.From(frame, r.Bounds) : null;
        (_shownX, _shownY) = (_tracker is null ? 0 : held.X, _tracker is null ? 0 : held.Y);
        _apply(_shownX, _shownY);
    }

    /// <summary>Stops following and puts the group back on its drawn place.</summary>
    public void Stop()
    {
        _generation++;
        _tracker = null;
        _last = null;
        (_shownX, _shownY) = (0, 0);
        _apply(0, 0);
    }

    /// <summary>
    /// A change in the tracked shift smaller than this, in frame pixels in both directions, is the match dithering by a pixel
    /// or two from frame to frame (the panel is found to whole pixels), not the HUD moving: the group stays where it is. Real
    /// sway moves several pixels between frames and passes straight through.
    /// </summary>
    public const double Deadband = 2.0;

    /// <summary>The shift to draw: the new one, unless it is within <see cref="Deadband"/> of the one on screen.</summary>
    private (double X, double Y) Settle(double x, double y)
    {
        if (Math.Abs(x - _shownX) >= Deadband || Math.Abs(y - _shownY) >= Deadband)
            (_shownX, _shownY) = (x, y);
        return (_shownX, _shownY);
    }

    /// <summary>One display frame: starts a match unless one is still running.</summary>
    public void Tick()
    {
        if (_tracker is not { } tracker || _busy)
            return;
        _busy = true;
        var generation = _generation;
        var at = tracker.SearchRect(_last);
        var held = _held;
        _run(() =>
        {
            TrackShift? shift = null;
            try
            {
                if (_capture(at) is { } piece)
                    shift = tracker.Track(piece, at);
            }
            catch (Exception)
            {
                // a failed capture or match is a frame without a find
            }
            _post(() =>
            {
                _busy = false;
                if (generation != _generation || shift is not { } s)
                    return; // a new read came in meanwhile, or nothing was found: keep the shift
                Tracked++;
                _last = s;
                var (x, y) = Settle(held.X + s.Dx, held.Y + s.Dy);
                _apply(x, y);
            });
        });
    }
}
