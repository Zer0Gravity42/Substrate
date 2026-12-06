using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Services;

/// <summary>
/// Backup B: collects real examples of tags the reader cannot handle yet. When a frame holds a tag
/// whose icon matched no template (<see cref="PingReading.UnknownIcon"/>), any Unclear tag, or tags
/// side by side (a Ship group), the frame and a crop around those tags are saved to
/// <c>%LOCALAPPDATA%\MiningOverlay\unknown-tags\</c> as <c>&lt;stamp&gt;-&lt;why&gt;-frame.png</c> and
/// <c>-crop.png</c>. At most one save per <see cref="MinInterval"/>; saving stops for good once the
/// folder holds <see cref="MaxFiles"/> files, which is <see cref="MaxSaves"/> saves of two files
/// (nothing is ever deleted).
/// <para>Dedupe: a tag already saved this session, keyed by (reason, raw text with spaces removed),
/// or by its bounds rounded to 8 px when it has no raw text, is never saved again, so the slots go to
/// varied examples (e.g. different untrained digits). A frame holding only repeats is skipped before
/// the rate gate, so it never uses up the 30 s window. Thread-safe.</para>
/// </summary>
public sealed class UnknownTagCapture
{
    public const int MaxFiles = 50;
    public const int FilesPerSave = 2;
    public const int MaxSaves = MaxFiles / FilesPerSave;
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);

    private const int BoundsGrid = 8;

    private readonly string _folder;
    private readonly Func<DateTime> _clock;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private DateTime? _lastAttempt;
    private bool _full;

    public UnknownTagCapture(string folder, Func<DateTime> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(clock);
        _folder = Path.GetFullPath(folder);
        _clock = clock;
    }

    /// <summary>True once the folder has reached the cap; no more saves this session.</summary>
    public bool IsFull
    {
        get { lock (_gate) return _full; }
    }

    /// <summary>True for readings worth collecting: an unknown icon, an unclear tag, or a side-by-side (Ship) group.</summary>
    public static bool IsWorthCapturing(PingReading r) =>
        r.UnknownIcon || r.Kind is PingReadKind.Unclear or PingReadKind.Ship;

    /// <summary>
    /// Saves the frame and a crop when a reading is worth capturing and the rate limit and cap allow;
    /// returns the frame file's path, or null when nothing was saved. Throws on I/O failure
    /// (<see cref="CapturingPingReader"/> swallows it); a failed attempt still counts for the rate limit.
    /// </summary>
    public string? Offer(Frame frame, IReadOnlyList<PingReading> readings)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (readings is null)
            return null;
        var candidates = readings.Where(r => r is not null && IsWorthCapturing(r)).ToList();
        if (candidates.Count == 0)
            return null;

        DateTime now;
        List<PingReading> hits;
        lock (_gate)
        {
            if (_full)
                return null;
            // Repeats are dropped before the rate gate: a frame of known tags never uses up the window.
            hits = candidates.Where(r => !_seen.Contains(Key(r))).ToList();
            if (hits.Count == 0)
                return null;
            now = _clock();
            if (_lastAttempt is { } last && now - last < MinInterval)
                return null; // not marked seen: a new tag blocked here may be saved later
            if (CountFiles() + FilesPerSave > MaxFiles)
            {
                _full = true;
                return null;
            }
            _lastAttempt = now;
            foreach (var r in hits)
                _seen.Add(Key(r));
        }

        Directory.CreateDirectory(_folder);
        var why = Reason(hits.FirstOrDefault(r => r.UnknownIcon) ?? hits.FirstOrDefault(r => r.Kind == PingReadKind.Ship) ?? hits[0]);
        var stem = Path.Combine(_folder, $"{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{why}");
        var framePath = stem + "-frame.png";
        FramePng.Save(frame, framePath);
        var crop = FramePng.Crop(frame, Around(hits)) ?? frame;
        FramePng.Save(crop, stem + "-crop.png");

        lock (_gate)
        {
            if (CountFiles() + FilesPerSave > MaxFiles)
                _full = true;
        }
        return framePath;
    }

    private static string Reason(PingReading r) =>
        r.UnknownIcon ? "unknown-icon" : r.Kind == PingReadKind.Ship ? "side-by-side" : "unclear";

    /// <summary>(reason, raw text without spaces), or (reason, bounds rounded to 8 px) when there is no raw text.</summary>
    private static string Key(PingReading r)
    {
        var raw = string.Concat((r.Raw ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (raw.Length > 0)
            return $"{Reason(r)}|raw|{raw}";
        var b = r.Bounds;
        return string.Create(CultureInfo.InvariantCulture,
            $"{Reason(r)}|at|{Grid(b.X)},{Grid(b.Y)},{Grid(b.Width)},{Grid(b.Height)}");
    }

    private static int Grid(int v) => (int)Math.Round(v / (double)BoundsGrid, MidpointRounding.AwayFromZero) * BoundsGrid;

    private int CountFiles() => Directory.Exists(_folder) ? Directory.EnumerateFiles(_folder).Count() : 0;

    /// <summary>The union of the tags' bounds, padded by two tag heights (at least 40 px) on every side.</summary>
    private static PixelRect Around(IReadOnlyList<PingReading> hits)
    {
        var x0 = hits.Min(r => r.Bounds.X);
        var y0 = hits.Min(r => r.Bounds.Y);
        var x1 = hits.Max(r => r.Bounds.X + r.Bounds.Width);
        var y1 = hits.Max(r => r.Bounds.Y + r.Bounds.Height);
        var pad = Math.Max(40, 2 * hits.Max(r => r.Bounds.Height));
        return new PixelRect(x0 - pad, y0 - pad, x1 - x0 + 2 * pad, y1 - y0 + 2 * pad);
    }
}

/// <summary>Passes readings through unchanged and offers each frame to <see cref="UnknownTagCapture"/>; a failed save never fails the read.</summary>
public sealed class CapturingPingReader(IPingReader inner, UnknownTagCapture capture) : IPingReader
{
    /// <summary>Raised (on the read thread) with the saved frame path after each capture.</summary>
    public event Action<string>? Captured;

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        var readings = inner.Read(f);
        try
        {
            if (capture.Offer(f, readings) is { } path)
                Captured?.Invoke(path);
        }
        catch (Exception)
        {
            // Collecting examples is best effort: a full disk or a locked folder must not stop reading.
        }
        return readings;
    }
}
