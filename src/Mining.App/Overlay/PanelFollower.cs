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

    // Timing for follow-timing.txt: one line per ReportSeconds of following.
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<double> _matchMs = [], _applyGaps = [], _steps = [], _resets = [];
    private double _windowStart, _lastApplyMs = -1;
    private bool _gliding;
    private (int X, int Y) _readAt, _heldAt; // the last read's bounds and held drift: how far the drawn place moved at a restart
    private int _misses;

    /// <summary>Gets one timing line per <see cref="ReportSeconds"/> while following (UI thread).</summary>
    public Action<string>? Report { get; set; }

    public const double ReportSeconds = 5;

    /// <summary>
    /// One timing line: the matches (and how many found nothing) with their time, the gaps between shifts put on screen and the
    /// size of each shift step, and the restarts by new reads with how far each moved the group.
    /// </summary>
    public static string FollowLine(DateTime at, double seconds, IReadOnlyList<double> matchMs, int misses, IReadOnlyList<double> applyGaps,
        IReadOnlyList<double> steps, IReadOnlyList<double> resets)
    {
        ArgumentNullException.ThrowIfNull(matchMs);
        ArgumentNullException.ThrowIfNull(applyGaps);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(resets);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string Spread(IReadOnlyList<double> all)
        {
            var sorted = all.Order().ToList();
            string P(double q) => sorted.Count == 0 ? "-" : sorted[(int)Math.Round(q * (sorted.Count - 1))].ToString("0.0", inv);
            return $"median {P(0.5)} p90 {P(0.9)} max {P(1)}";
        }
        return $"{at.ToString("yyyy-MM-dd HH:mm:ss", inv)} follow {seconds.ToString("0.0", inv)} s: {matchMs.Count} matches ({misses} found nothing), "
            + $"match ms {Spread(matchMs)}; {applyGaps.Count} moves on screen, gap ms {Spread(applyGaps)}, step px {Spread(steps)}; "
            + $"{resets.Count} restarts by reads, jump px {Spread(resets)}";
    }

    private void MaybeReport()
    {
        var now = _clock.Elapsed.TotalMilliseconds;
        if (now - _windowStart < ReportSeconds * 1000)
            return;
        if (Report is { } report && (_matchMs.Count > 0 || _resets.Count > 0))
            report(FollowLine(DateTime.Now, (now - _windowStart) / 1000, _matchMs, _misses, _applyGaps, _steps, _resets));
        _windowStart = now;
        _matchMs.Clear(); _applyGaps.Clear(); _steps.Clear(); _resets.Clear();
        _misses = 0;
    }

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
        var (wasX, wasY, wasFollowing) = (_shownX, _shownY, _tracker is not null);
        var (prevRead, prevHeld) = (_readAt, _heldAt);
        _tracker = follow && reading is { Anchored: true } r && frame is not null ? PanelTracker.From(frame, r.Bounds) : null;
        (_shownX, _shownY) = (_tracker is null ? 0 : held.X, _tracker is null ? 0 : held.Y);
        if (reading is not null)
            (_readAt, _heldAt) = ((reading.Bounds.X, reading.Bounds.Y), held);
        // A read is older than the screen (its own time to read). Matching once now puts the group where the labels are, not
        // back on the read's place for the frame or two until the first match: that snap was a 7-10 px jump at every read.
        if (_tracker is { } fresh && FirstMatch(fresh) is { } first)
        {
            _last = first;
            var (tx, ty) = (held.X + first.Dx, held.Y + first.Dy);
            if (!wasFollowing)
                (_shownX, _shownY) = (tx, ty);
            else
            {
                // Already following. The drawn place moves when the pinner takes in the read's drift (a few pixels at most reads),
                // so the shift must move by the opposite amount or the panel jumps by it. Start there (the panel stays where it
                // was on screen) and glide to the labels (Settle); a start far from the labels is a lost track: go straight there.
                var (mx, my) = (reading!.Bounds.X - prevRead.X - (held.X - prevHeld.X), reading.Bounds.Y - prevRead.Y - (held.Y - prevHeld.Y));
                var (sx, sy) = (wasX - mx, wasY - my);
                _resets.Add(Math.Sqrt((tx - sx) * (tx - sx) + (ty - sy) * (ty - sy)));
                if (Math.Abs(tx - sx) <= GlideReach && Math.Abs(ty - sy) <= GlideReach)
                {
                    _gliding = true;
                    (_shownX, _shownY) = (sx, sy);
                }
                else
                    (_shownX, _shownY) = (tx, ty);
            }
        }
        _apply(_shownX, _shownY);
    }

    private TrackShift? FirstMatch(PanelTracker tracker)
    {
        try
        {
            var at = tracker.SearchRect(null);
            return _capture(at) is { } piece ? tracker.Track(piece, at) : null;
        }
        catch (Exception)
        {
            return null; // a failed capture or match: start on the read's place and let the next frame find it
        }
    }

    /// <summary>How far (frame pixels) the group is shown off its drawn place right now.</summary>
    public (double X, double Y) Shown => (_shownX, _shownY);

    /// <summary>Stops following and puts the group back on its drawn place.</summary>
    public void Stop()
    {
        _generation++;
        _tracker = null;
        _last = null;
        (_shownX, _shownY) = (0, 0);
        _apply(0, 0);
    }

    /// <summary>A glide after a restart ends once the group is this close to the labels in both directions (frame pixels).</summary>
    public const double Deadband = 0.5;

    /// <summary>
    /// A change of this many frame pixels or more is drawn at once. A smaller one is drawn as that share of it per match: the
    /// matches find the labels to a fraction of a pixel, so slow sway now moves the group a little every match. Before this,
    /// a 0.5 px dead band sent it out in 0.5-1 px ticks about 16 times a second (follow-timing.txt, 2026-12-07). A match
    /// wobbling by a tenth of a pixel moves the group by a fiftieth, and the group is never more than about a pixel behind.
    /// </summary>
    public const double EaseFull = 1.0;

    /// <summary>The least share of a change drawn per match.</summary>
    public const double EaseFloor = 0.2;

    /// <summary>The shift to draw next, from the one on screen and the one just matched (see <see cref="EaseFull"/>).</summary>
    public static (double X, double Y) Ease((double X, double Y) shown, (double X, double Y) target)
    {
        var (dx, dy) = (target.X - shown.X, target.Y - shown.Y);
        var share = Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / EaseFull, EaseFloor, 1);
        return share >= 1 ? target : (shown.X + share * dx, shown.Y + share * dy);
    }

    /// <summary>The shift to draw: gliding after a restart, otherwise eased (<see cref="Ease"/>).</summary>
    private (double X, double Y) Settle(double x, double y)
    {
        if (_gliding)
        {
            // After a restart: at most GlideStep pixels a match toward the restart's place, until it is reached.
            _shownX += Math.Clamp(x - _shownX, -GlideStep, GlideStep);
            _shownY += Math.Clamp(y - _shownY, -GlideStep, GlideStep);
            if (Math.Abs(x - _shownX) < Deadband && Math.Abs(y - _shownY) < Deadband)
                _gliding = false;
            return (_shownX, _shownY);
        }
        (_shownX, _shownY) = Ease((_shownX, _shownY), (x, y));
        return (_shownX, _shownY);
    }

    /// <summary>The most the group moves toward a restart's place on one match (sway between matches is about a pixel).</summary>
    public const double GlideStep = 2.0;

    /// <summary>The farthest a restart's continued place may be from the labels and still glide to them (frame pixels).</summary>
    public const double GlideReach = 8.0;

    /// <summary>One display frame: starts a match unless one is still running.</summary>
    public void Tick()
    {
        MaybeReport();
        if (_tracker is not { } tracker || _busy)
            return;
        _busy = true;
        var generation = _generation;
        var at = tracker.SearchRect(_last);
        var held = _held;
        _run(() =>
        {
            TrackShift? shift = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (_capture(at) is { } piece)
                    shift = tracker.Track(piece, at);
            }
            catch (Exception)
            {
                // a failed capture or match is a frame without a find
            }
            var took = watch.Elapsed.TotalMilliseconds;
            _post(() =>
            {
                _busy = false;
                if (generation != _generation)
                    return; // a new read came in meanwhile
                _matchMs.Add(took);
                if (shift is not { } s)
                {
                    _misses++;
                    return; // nothing was found: keep the shift
                }
                Tracked++;
                _last = s;
                var (wasX, wasY) = (_shownX, _shownY);
                var (x, y) = Settle(held.X + s.Dx, held.Y + s.Dy);
                if (x != wasX || y != wasY)
                {
                    var now = _clock.Elapsed.TotalMilliseconds;
                    if (_lastApplyMs >= 0)
                        _applyGaps.Add(now - _lastApplyMs);
                    _lastApplyMs = now;
                    _steps.Add(Math.Sqrt((x - wasX) * (x - wasX) + (y - wasY) * (y - wasY)));
                }
                _apply(x, y);
            });
        });
    }
}
