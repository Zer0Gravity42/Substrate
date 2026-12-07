using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;

namespace Mining.App.Services;

/// <summary>
/// Notices when the UI thread stops answering. A 20 ms timer on the UI thread notes the gap between its ticks; a gap of
/// <see cref="ThresholdMs"/> or more is written to a file with what the app marked during that gap (reads delivered, price
/// refreshes, drags), so a stall can be matched to its cause.
/// </summary>
public sealed class UiStallWatch : IDisposable
{
    public const double ThresholdMs = 150;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly string _file;
    private readonly List<(double AtMs, string What)> _marks = [];
    private double _last = -1;

    /// <summary>Starts watching on the UI thread (call from it); lines go to <paramref name="file"/>.</summary>
    public UiStallWatch(Dispatcher dispatcher, string file)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _file = file ?? throw new ArgumentNullException(nameof(file));
        _timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        _timer.Tick += (_, _) => Beat();
        _timer.Start();
    }

    /// <summary>Notes something that happened now. UI thread only.</summary>
    public void Mark(string what)
    {
        _marks.Add((_clock.Elapsed.TotalMilliseconds, what));
        if (_marks.Count > 500)
            _marks.RemoveRange(0, _marks.Count - 500);
    }

    /// <summary>One line for a stall: when it ended, how long, and the marks inside it (times from the stall's start).</summary>
    public static string StallLine(DateTime at, double gapMs, IReadOnlyList<(double AtMs, string What)> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var inv = CultureInfo.InvariantCulture;
        var inside = marks.Count == 0 ? "nothing marked" : string.Join(", ", marks.Select(m => $"{m.What} +{m.AtMs.ToString("0", inv)} ms"));
        return $"{at.ToString("yyyy-MM-dd HH:mm:ss", inv)} UI stopped for {gapMs.ToString("0", inv)} ms: {inside}";
    }

    public void Dispose() => _timer.Stop();

    private void Beat()
    {
        var now = _clock.Elapsed.TotalMilliseconds;
        var last = _last;
        _last = now;
        if (last < 0)
        {
            _marks.Clear();
            return;
        }
        var gap = now - last;
        if (gap >= ThresholdMs)
        {
            var inside = _marks.Where(m => m.AtMs >= last).Select(m => (m.AtMs - last, m.What)).ToList();
            Write(StallLine(DateTime.Now, gap, inside));
        }
        _marks.Clear();
    }

    private void Write(string line)
    {
        try
        {
            File.AppendAllText(_file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A diagnostic line; losing one is fine.
        }
    }
}
