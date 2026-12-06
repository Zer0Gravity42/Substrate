using System.Globalization;
using System.Text;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Services;

/// <summary>
/// A run log of the reads that came back unclear: one CSV line per distinct unclear tag (time, the reader's reason,
/// the raw glyphs, confidence, where on screen, whether its icon was unknown) and a small crop of the frame around it
/// (<c>%LOCALAPPDATA%\MiningOverlay\reads\</c>, one file per run), so a grey "Reading…" with nothing under it can be traced
/// to what the reader was looking at. The same tag at the same place is written at most once per <see cref="MinGap"/>;
/// a run stops writing at <see cref="MaxBytes"/> of CSV and <see cref="MaxCrops"/> crops. Thread-safe; never throws
/// from <see cref="Offer"/> into the read (see <see cref="TracingPingReader"/>).
/// </summary>
public sealed class ReadTrace
{
    public const int MaxBytes = 1_000_000;
    public const int MaxCrops = 40;
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(5);
    public const string Header = "time,reason,raw,confidence,x,y,w,h,unknownIcon,crop";

    private const int BoundsGrid = 16;
    private const int CropPad = 40;

    private readonly string _folder;
    private readonly Func<DateTime> _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTime> _last = new(StringComparer.Ordinal);
    private string? _file;
    private long _bytes;
    private int _crops;

    public ReadTrace(string folder, Func<DateTime> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(clock);
        _folder = Path.GetFullPath(folder);
        _clock = clock;
    }

    /// <summary>The CSV of this run, or null until something has been written.</summary>
    public string? FilePath
    {
        get { lock (_gate) return _file; }
    }

    /// <summary>How many unclear reads this run has written.</summary>
    public int Written { get; private set; }

    /// <summary>Writes a line (and maybe a crop) for each unclear read in <paramref name="readings"/> that is new.</summary>
    public void Offer(Frame frame, IReadOnlyList<PingReading> readings)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (readings is null || readings.Count == 0)
            return;

        lock (_gate)
        {
            var now = _clock();
            foreach (var r in readings)
            {
                if (r is null || r.Kind != PingReadKind.Unclear && !r.UnknownIcon)
                    continue;
                if (_bytes >= MaxBytes)
                    return;
                var key = $"{r.Reason}|{r.Raw}|{Grid(r.Bounds.X)},{Grid(r.Bounds.Y)},{Grid(r.Bounds.Width)}";
                if (_last.TryGetValue(key, out var at) && now - at < MinGap)
                    continue;
                _last[key] = now;

                Directory.CreateDirectory(_folder);
                _file ??= Path.Combine(_folder, $"reads-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.csv");
                var crop = SaveCrop(frame, r, now);
                var line = string.Join(',',
                    now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    Csv(r.Reason ?? ""), Csv(r.Raw ?? ""),
                    r.Confidence.ToString("0.00", CultureInfo.InvariantCulture),
                    r.Bounds.X.ToString(CultureInfo.InvariantCulture), r.Bounds.Y.ToString(CultureInfo.InvariantCulture),
                    r.Bounds.Width.ToString(CultureInfo.InvariantCulture), r.Bounds.Height.ToString(CultureInfo.InvariantCulture),
                    r.UnknownIcon ? "yes" : "no", Csv(crop ?? "")) + "\n";
                var text = _bytes == 0 && !File.Exists(_file) ? Header + "\n" + line : line;
                File.AppendAllText(_file, text, Encoding.UTF8);
                _bytes += text.Length;
                Written++;
            }
        }
    }

    private string? SaveCrop(Frame frame, PingReading r, DateTime now)
    {
        if (_crops >= MaxCrops)
            return null;
        var rect = new PixelRect(r.Bounds.X - CropPad, r.Bounds.Y - CropPad, r.Bounds.Width + 2 * CropPad, r.Bounds.Height + 2 * CropPad);
        if (FramePng.Crop(frame, rect) is not { } crop)
            return null;
        var name = $"{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{Slug(r.Reason)}.png";
        FramePng.Save(crop, Path.Combine(_folder, name));
        _crops++;
        return name;
    }

    private static int Grid(int v) => (int)Math.Round(v / (double)BoundsGrid, MidpointRounding.AwayFromZero) * BoundsGrid;

    private static string Slug(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? "unclear" : string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')).Trim('-');

    private static string Csv(string s) =>
        s.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

/// <summary>Passes readings through unchanged and offers each frame to <see cref="ReadTrace"/>; a failed write never fails the read.</summary>
public sealed class TracingPingReader(IPingReader inner, ReadTrace trace) : IPingReader
{
    public IReadOnlyList<PingReading> Read(Frame f)
    {
        var readings = inner.Read(f);
        try
        {
            trace.Offer(f, readings);
        }
        catch (Exception)
        {
            // A trace is best effort: a full disk or a locked folder must not stop reading.
        }
        return readings;
    }
}
