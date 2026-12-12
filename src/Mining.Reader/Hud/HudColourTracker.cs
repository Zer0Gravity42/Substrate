using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Hud;

/// <summary>
/// Keeps the ship's HUD colour for the overlay. Run <see cref="Observe"/> on the read thread after
/// each tick: it checks the ship label region (cheap: a 16 x 4 thumbnail) and, only while a sample
/// is due (from start, and again after a ship change) and a game tag is on screen, samples the tag's
/// box. The first sample is kept until the next ship change; after that a new colour needs two
/// agreeing samples (see <see cref="Accept"/>). Pass only Resource and Complex tags: other pings may
/// be false positives over a saturated sky. <see cref="Current"/> is the colour <see cref="KnownShipColours.ByShipLabel"/>
/// gives for the ship, else the sampled colour (the last one), else <see cref="KnownShipColours.Default"/>. Never throws. Thread-safe.
/// </summary>
public sealed class HudColourTracker
{
    /// <summary>Tags tried per tick while a sample is due (nearest the centre first).</summary>
    public const int MaxTagsPerTick = 3;

    private readonly ShipChangeDetector _detector;
    private readonly Func<string?>? _shipLabel;
    private readonly Lock _gate = new();
    /// <summary>Per-channel difference within which two samples agree.</summary>
    public const int AgreeTolerance = 24;

    private Rgb? _last;
    private Rgb? _candidate; // a sample that differs from _last, waiting for a second that agrees
    private bool _pending = true;

    /// <summary>
    /// One successful sample (under the lock). The first colour is taken as it is. After that a sample
    /// that agrees with the current colour just ends the resample; one that differs is held, and replaces
    /// the colour only when a later sample agrees with it, so one stray sample never changes the colour.
    /// </summary>
    private void Accept(Rgb c)
    {
        if (_last is not { } last)
        {
            _last = c;
            _pending = false;
        }
        else if (Agree(c, last))
        {
            _candidate = null;
            _pending = false;
        }
        else if (_candidate is { } held && Agree(c, held))
        {
            _last = c;
            _candidate = null;
            _pending = false;
        }
        else
        {
            _candidate = c;
        }
    }

    private static bool Agree(Rgb a, Rgb b) =>
        Math.Abs(a.R - b.R) <= AgreeTolerance && Math.Abs(a.G - b.G) <= AgreeTolerance && Math.Abs(a.B - b.B) <= AgreeTolerance;

    /// <param name="shipLabel">The ship's name, when something can tell it (no reader does yet).</param>
    public HudColourTracker(ShipChangeDetector detector, Func<string?>? shipLabel = null)
    {
        _detector = detector ?? throw new ArgumentNullException(nameof(detector));
        _shipLabel = shipLabel;
    }

    /// <summary>True while a sample is due (from start, or after a ship change, until one succeeds).</summary>
    public bool Pending
    {
        get { lock (_gate) return _pending; }
    }

    /// <summary>The last successful sample, if any.</summary>
    public Rgb? Sampled
    {
        get { lock (_gate) return _last; }
    }

    public Rgb Current
    {
        get
        {
            // A ship the app knows keeps its own colour: over a bright sky the box is hard to tell from the sky, and the
            // sample comes out as the sky's colour. Other ships take the sample.
            try
            {
                if (KnownShipColours.ByShipLabel(_shipLabel?.Invoke()) is { } known) return known;
            }
            catch (Exception)
            {
                // A failing label source must never break drawing.
            }
            Rgb? last;
            lock (_gate) last = _last;
            return last ?? KnownShipColours.Default;
        }
    }

    /// <summary>Looks at one frame and the game tags read from it (frame pixels); returns <see cref="Current"/>.</summary>
    public Rgb Observe(Frame? frame, IEnumerable<PixelRect>? gameTags)
    {
        try
        {
            if (frame is null) return Current;
            lock (_gate)
            {
                if (_detector.Changed(frame))
                    _pending = true;
                if (_pending && gameTags is not null)
                {
                    foreach (var tag in gameTags.Take(MaxTagsPerTick))
                    {
                        if (HudColourSampler.Sample(frame, tag) is not { } c) continue;
                        Accept(c);
                        break;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Never into the read loop: keep what we have.
        }
        return Current;
    }
}
