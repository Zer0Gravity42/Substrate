using System.Globalization;
using System.Text;
using Mining.Core.Analysis;
using Mining.Core.Reading;

namespace Mining.Core.Logging;

/// <summary>One CSV row. Kind is "ping" or "panel"; State is match/complex/no_match/unclear/salvage for pings (salvage has no ore or count), ore/inert for panel rows.</summary>
public sealed record LogEntry(DateTime Time, string Kind, string? Ore, int? Count, int? Signature, string State,
    double? Percent, int? Quality, double? Scu, string? Context);

/// <summary>
/// Writes a session's pings and panel rows to session-yyyyMMdd-HHmmss.csv (RFC 4180, header row),
/// flushing after every write. The file is shared for reading while open. Thread-safe.
/// </summary>
public sealed class SessionLog : IDisposable
{
    public const string Header = "time,kind,signature,ore,count,state,percent,quality,scu,context";

    private static readonly TimeSpan ContextWindow = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly Func<DateTime> _clock;
    private readonly StreamWriter _writer;
    private readonly List<LogEntry> _entries = new();

    private DateTime _lastMatchTime;
    private string? _lastMatchText;
    private bool _disposed;

    public SessionLog(string folder, Func<DateTime> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;

        Directory.CreateDirectory(folder);
        FilePath = Path.Combine(folder, $"session-{clock().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.csv");

        var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { NewLine = "\r\n" };
        _writer.WriteLine(Header);
        _writer.Flush();
    }

    public string FilePath { get; }

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_gate)
                return _entries.ToArray();
        }
    }

    /// <summary>Logs Match, Complex, NoMatch, Unclear and Salvage results; Ship results are ignored.</summary>
    public void LogPing(PingResult r)
    {
        ArgumentNullException.ThrowIfNull(r);

        string state;
        string? ore = null;
        int? count = null;
        switch (r.State)
        {
            case PingState.Match when r.Candidates.Count > 0:
                state = "match";
                ore = r.Candidates[0].Ore.Name;
                count = r.Candidates[0].Count;
                break;
            case PingState.Match:
                state = "match";
                break;
            case PingState.Complex:
                state = "complex";
                ore = string.Join(", ", r.Candidates.Select(c => $"{c.Ore.Name} x{c.Count.ToString(CultureInfo.InvariantCulture)}"));
                break;
            case PingState.NoMatch:
                state = "no_match";
                break;
            case PingState.Unclear:
                state = "unclear";
                break;
            case PingState.Salvage:
                state = "salvage";
                break;
            case PingState.Ground:
                state = "ground";
                break;
            default:
                return;
        }

        lock (_gate)
        {
            ThrowIfDisposed();
            var now = _clock();
            if (ore is not null && count is int c)
            {
                _lastMatchTime = now;
                _lastMatchText = $"{ore} x{c.ToString(CultureInfo.InvariantCulture)}";
            }
            Write(new LogEntry(now, "ping", ore, count, r.Number, state, null, null, null, null));
            _writer.Flush();
        }
    }

    /// <summary>Logs one row per ore row, with the last confident (Match) ping of the previous 60 s as context.</summary>
    public void LogPanel(PanelSummary s)
    {
        ArgumentNullException.ThrowIfNull(s);

        lock (_gate)
        {
            ThrowIfDisposed();
            var now = _clock();
            var context = _lastMatchText is not null && now - _lastMatchTime <= ContextWindow ? _lastMatchText : null;
            foreach (var row in s.Rows)
            {
                Write(new LogEntry(now, "panel", row.OreName, null, null, row.IsInert ? "inert" : "ore",
                    row.Percent, row.Quality, row.Scu, context));
            }
            _writer.Flush();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _writer.Dispose();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void Write(LogEntry e)
    {
        _entries.Add(e);
        _writer.WriteLine(string.Join(',',
            Field(e.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
            Field(e.Kind),
            Field(e.Signature?.ToString(CultureInfo.InvariantCulture)),
            Field(e.Ore),
            Field(e.Count?.ToString(CultureInfo.InvariantCulture)),
            Field(e.State),
            Field(e.Percent?.ToString(CultureInfo.InvariantCulture)),
            Field(e.Quality?.ToString(CultureInfo.InvariantCulture)),
            Field(e.Scu?.ToString(CultureInfo.InvariantCulture)),
            Field(e.Context)));
    }

    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
