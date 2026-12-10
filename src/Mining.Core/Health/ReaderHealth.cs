namespace Mining.Core.Health;

public enum HealthLevel { Green, Amber, Red }

/// <param name="ScaleLadderHits">Times the ping reader needed a HUD-scale retry (x0.9 / x1.1) to read a tag.</param>
/// <param name="ScaleFactor">The factor of the latest ladder hit; 1.0 until there is one.</param>
/// <param name="Warning">Why the reader cannot work fully, e.g. "digit set incomplete: missing 3,4,9"; null when none.</param>
public sealed record HealthSnapshot(int PingsRead, int PingsUnclear, int PanelsFound, int PanelsValid, double MeanLatencyMs, HealthLevel Level,
    int ScaleLadderHits = 0, double ScaleFactor = 1.0, string? Warning = null);

/// <summary>
/// Running counts of how well the screen reader is doing. A level other than Green needs at least
/// <see cref="MinPanels"/> panels or <see cref="MinPings"/> pings. Thread-safe.
/// </summary>
public sealed class ReaderHealth
{
    public const int MinPanels = 5;
    public const int MinPings = 10;

    private const double RedValidBelow = 0.60;
    private const double AmberValidBelow = 0.90;
    private const double RedUnclearAbove = 0.40;
    private const double AmberUnclearAbove = 0.10;

    private readonly object _gate = new();
    private int _pingsRead;
    private int _pingsUnclear;
    private int _panelsFound;
    private int _panelsValid;
    private long _latencyCount;
    private double _latencyTotalMs;
    private int _scaleLadderHits;
    private double _scaleFactor = 1.0;
    private string? _warning;

    public void RecordPing(bool unclear)
    {
        lock (_gate)
        {
            _pingsRead++;
            if (unclear)
                _pingsUnclear++;
        }
    }

    /// <summary>A tag is the same tag while it overlaps one seen within this many seconds.</summary>
    public const double TagMemorySeconds = 3;

    private readonly List<(Reading.PixelRect Bounds, DateTime Seen, bool Unclear)> _tags = [];

    /// <summary>
    /// One ping tag as this look read it. A tag counts once while it stays on screen, however many looks see it, and it
    /// counts as unclear only while no look has read it: the reader often misses a tag on one look and reads it on the next.
    /// </summary>
    public void RecordPingTag(Reading.PixelRect bounds, bool unclear, DateTime now)
    {
        lock (_gate)
        {
            _tags.RemoveAll(t => (now - t.Seen).TotalSeconds > TagMemorySeconds);
            var i = _tags.FindIndex(t => Overlaps(t.Bounds, bounds));
            if (i < 0)
            {
                _tags.Add((bounds, now, unclear));
                _pingsRead++;
                if (unclear) _pingsUnclear++;
                return;
            }
            var known = _tags[i];
            if (known.Unclear && !unclear) _pingsUnclear--;
            _tags[i] = (bounds, now, known.Unclear && unclear);
        }
    }

    private static bool Overlaps(Reading.PixelRect a, Reading.PixelRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    public void RecordPanel(bool valid)
    {
        lock (_gate)
        {
            _panelsFound++;
            if (valid)
                _panelsValid++;
        }
    }

    public void RecordLatency(TimeSpan t)
    {
        lock (_gate)
        {
            _latencyCount++;
            _latencyTotalMs += t.TotalMilliseconds;
        }
    }

    /// <summary>The ping reader found tags only after retrying the frame at <paramref name="factor"/>.</summary>
    public void RecordScaleLadderHit(double factor)
    {
        lock (_gate)
        {
            _scaleLadderHits++;
            _scaleFactor = factor;
        }
    }

    /// <summary>Records why the reader cannot work fully (shown to the user); the latest one wins.</summary>
    public void RecordWarning(string warning)
    {
        lock (_gate)
            _warning = warning;
    }

    public HealthSnapshot Snapshot()
    {
        lock (_gate)
        {
            var mean = _latencyCount == 0 ? 0 : _latencyTotalMs / _latencyCount;
            return new HealthSnapshot(_pingsRead, _pingsUnclear, _panelsFound, _panelsValid, mean, Level(), _scaleLadderHits, _scaleFactor, _warning);
        }
    }

    private HealthLevel Level()
    {
        var panelsCount = _panelsFound >= MinPanels;
        var pingsCount = _pingsRead >= MinPings;
        var validShare = panelsCount ? (double)_panelsValid / _panelsFound : 1.0;
        var unclearShare = pingsCount ? (double)_pingsUnclear / _pingsRead : 0.0;

        if (validShare < RedValidBelow || unclearShare > RedUnclearAbove)
            return HealthLevel.Red;
        if (validShare < AmberValidBelow || unclearShare > AmberUnclearAbove)
            return HealthLevel.Amber;
        return HealthLevel.Green;
    }
}
