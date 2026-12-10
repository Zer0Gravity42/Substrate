using Mining.Core.Config;
using Mining.Core.Stats;
using Mining.Core.Training;

namespace Mining.App.Services;

/// <summary>
/// Sends the shared mining stats summary to the upload Worker (the same address frames go to), on its own background task.
/// Every <see cref="Interval"/> it checks that sharing is on with the current consent; then, at most once per
/// <see cref="StatsPolicy.Interval"/> and only when something new was gathered, it makes a summary into the outbox and
/// sends what waits there. The first pass runs at start-up, so what waited since the last run goes at once. Closing the app
/// sends what is new straight away (<see cref="FlushOnClose"/>). A summary that did not go stays (up to
/// <see cref="StatsPolicy.MaxQueued"/>) and is tried again after a backoff (5 minutes, doubling to 6 hours), or at the next
/// start. With sharing off it sends nothing and deletes what waits.
/// </summary>
public sealed class StatsService : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan FirstBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(6);

    private readonly Func<Settings> _settings;
    private readonly MiningStats _stats;
    private readonly StatsOutbox _outbox;
    private readonly IStatsTransport _transport;
    private readonly Func<Settings, StatsEnvironment> _environment;
    private readonly Func<DateTime> _clock;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _pass = new(1, 1);
    private readonly object _statusLock = new();
    private Task? _loop;
    private DateTime _retryAt = DateTime.MinValue;
    private TimeSpan _backoff = FirstBackoff;
    private string _status = "Off";

    /// <param name="settings">A snapshot of the settings (any thread).</param>
    /// <param name="environment">The app's side of a summary, from the settings.</param>
    public StatsService(Func<Settings> settings, MiningStats stats, string outboxFolder, IStatsTransport transport,
        Func<Settings, StatsEnvironment> environment, Func<DateTime>? utcClock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _stats = stats ?? throw new ArgumentNullException(nameof(stats));
        _outbox = new StatsOutbox(outboxFolder ?? throw new ArgumentNullException(nameof(outboxFolder)));
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _clock = utcClock ?? (() => DateTime.UtcNow);
    }

    /// <summary>The Settings card's line.</summary>
    public string Status
    {
        get { lock (_statusLock) return _status; }
        private set
        {
            bool changed;
            lock (_statusLock) { changed = _status != value; _status = value; }
            if (changed) StatusChanged?.Invoke();
        }
    }

    /// <summary>Raised on a background thread when <see cref="Status"/> changes; the caller posts it to the UI.</summary>
    public event Action? StatusChanged;

    public void Start()
    {
        if (_loop is null) _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>Sharing was switched off: deletes what waits straight away (after any pass under way).</summary>
    public void SharingOff() => _ = Task.Run(async () =>
    {
        await _pass.WaitAsync().ConfigureAwait(false);
        try
        {
            _outbox.Clear();
            Status = "Off";
        }
        finally
        {
            _pass.Release();
        }
    });

    /// <summary>Runs a pass soon (sharing was just switched on).</summary>
    public void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { /* a pass is already due */ }
    }

    private bool Sharing()
    {
        return StatsPolicy.Decide(_settings()) == SharingState.On;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PassAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Status = "Stopped by an error: " + ex.Message;
            }

            try
            {
                await Task.WhenAny(Task.Delay(Interval, ct), _wake.WaitAsync(ct)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One pass. Internal so a test can drive it without the timer.</summary>
    internal async Task PassAsync(CancellationToken ct)
    {
        await _pass.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await PassLockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _pass.Release();
        }
    }

    private async Task PassLockedAsync(CancellationToken ct)
    {
        if (!Sharing())
        {
            _outbox.Clear();
            Status = "Off";
            return;
        }
        var now = _clock();
        if (_stats.Share is { } share && StatsPolicy.SummaryDue(share.LastSummaryUtc, now, !share.Pending.IsEmpty)
            && _stats.TakePending(now) is { } taken)
        {
            var s = _settings();
            _outbox.Add(StatsSummary.Build(taken, _environment(s), s.StatsInstallId, now), now);
            _stats.SaveIfChanged();
        }
        if (now < _retryAt) return;
        if (_outbox.Pending().Count == 0)
        {
            if (Status is "Off" or "" || Status.StartsWith("Stopped", StringComparison.Ordinal)) Status = "Nothing new to send";
            return;
        }

        var result = await StatsSender.SendAsync(_outbox, _transport, Sharing, ct).ConfigureAwait(false);
        if (result.Stopped is not { } stop)
        {
            _backoff = FirstBackoff;
            Status = result.Sent > 0 ? $"Sent a summary at {now.ToLocalTime():HH:mm}"
                : result.Dropped > 0 ? "The server refused the summary, so it was dropped."
                : "Nothing new to send";
            return;
        }
        switch (stop.Outcome)
        {
            case UploadOutcome.Paused:
                _retryAt = now + TimeSpan.FromHours(1);
                Status = "The developer paused stats sharing. Your summary waits on this PC.";
                break;
            case UploadOutcome.RateLimited:
                _retryAt = now + (stop.RetryAfter ?? MaxBackoff);
                Status = "Daily limit reached. Trying again later.";
                break;
            default:
                _retryAt = now + _backoff;
                _backoff = TimeSpan.FromTicks(Math.Min(_backoff.Ticks * 2, MaxBackoff.Ticks));
                Status = "No answer from the server. Trying again later.";
                break;
        }
    }

    /// <summary>
    /// At a normal close: makes a summary of what is new (whatever the interval) and sends what waits, giving up after
    /// <paramref name="timeout"/> so closing is never held up for long. What did not go is already in the outbox and goes at
    /// the next start. Blocks the caller; never throws.
    /// </summary>
    public void FlushOnClose(TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            Task.Run(() => CloseAsync(limit.Token)).Wait(timeout);
        }
        catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
        {
            // Timed out or the network failed: the summary waits in the outbox for the next start.
        }
    }

    /// <summary>The close pass. Internal so a test can drive it.</summary>
    internal async Task CloseAsync(CancellationToken ct)
    {
        await _pass.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!Sharing()) return;
            var now = _clock();
            if (_stats.TakePending(now) is { } taken)
            {
                var s = _settings();
                _outbox.Add(StatsSummary.Build(taken, _environment(s), s.StatsInstallId, now), now);
            }
            _stats.SaveIfChanged();
            if (now < _retryAt || _outbox.Pending().Count == 0) return; // paused or rate-limited: leave it for the next start
            var result = await StatsSender.SendAsync(_outbox, _transport, Sharing, ct).ConfigureAwait(false);
            if (result.Sent > 0) Status = $"Sent a summary at {now.ToLocalTime():HH:mm}";
        }
        finally
        {
            _pass.Release();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _wake.Dispose();
    }
}
