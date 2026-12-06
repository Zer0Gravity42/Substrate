namespace Mining.Reader.Capture;

/// <summary>
/// Runs at most one read at a time on the thread pool. A request made while a read is running is
/// skipped, never queued: it completes at once with the last successful result (default before the
/// first one). A 4K panel read can take about a second, so a fast timer must not pile reads up.
/// Thread-safe.
/// </summary>
public sealed class ReadScheduler<T>
{
    private readonly Lock _gate = new();
    private int _running;
    private T? _last;

    /// <summary>The result of the most recent read that completed without throwing.</summary>
    public T? Last
    {
        get { lock (_gate) return _last; }
    }

    /// <summary>True while a read started by <see cref="RunSingleFlight"/> is still running.</summary>
    public bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <summary>
    /// Starts <paramref name="work"/> on the thread pool when no read is running and returns its task
    /// (faulted if the work throws; the scheduler is free again either way). When a read is already
    /// running, returns a completed task holding <see cref="Last"/> and does not run the work.
    /// </summary>
    public Task<T?> RunSingleFlight(Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return Task.FromResult(Last);

        try
        {
            return Task.Run(() =>
            {
                try
                {
                    var result = work();
                    lock (_gate) _last = result;
                    return (T?)result;
                }
                finally
                {
                    Volatile.Write(ref _running, 0);
                }
            });
        }
        catch
        {
            // Task.Run itself failed to schedule: release the slot so later requests can run.
            Volatile.Write(ref _running, 0);
            throw;
        }
    }
}
