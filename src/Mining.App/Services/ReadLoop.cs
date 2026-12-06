using Mining.Core.Pipeline;
using Mining.Reader.Capture;

namespace Mining.App.Services;

/// <summary>
/// Runs pipeline ticks off the UI thread, one at a time (<see cref="ReadScheduler{T}"/>): a
/// <see cref="Pump"/> while a read is running does nothing, so a slow 4K panel read never queues
/// reads up. Results go to <c>deliver</c>, faults to <c>fault</c>, both on a pool thread (marshal to
/// the dispatcher there). Every task is observed.
/// </summary>
public sealed class ReadLoop
{
    private readonly ReadScheduler<OverlayState> _scheduler = new();
    private readonly Func<OverlayState> _tick;
    private readonly Action<OverlayState> _deliver;
    private readonly Action<Exception> _fault;

    public ReadLoop(Func<OverlayState> tick, Action<OverlayState> deliver, Action<Exception> fault)
    {
        _tick = tick ?? throw new ArgumentNullException(nameof(tick));
        _deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
        _fault = fault ?? throw new ArgumentNullException(nameof(fault));
    }

    /// <summary>The continuation of the latest started read (completes after delivery), or null before the first.</summary>
    public Task? Current { get; private set; }

    public bool IsRunning => _scheduler.IsRunning;

    /// <summary>Starts a read unless one is running; true when one was started. Call from one thread (the UI timer).</summary>
    public bool Pump()
    {
        if (_scheduler.IsRunning)
            return false;

        Task<OverlayState?> read;
        try
        {
            // The tick is reader work: at the readers' priority (ReaderThreads, final review I4); delivery is not.
            read = _scheduler.RunSingleFlight(() =>
            {
                using var lowered = ReaderThreads.Lowered();
                return _tick();
            });
        }
        catch (Exception ex)
        {
            Report(ex);
            return false;
        }

        Current = read.ContinueWith(t =>
        {
            if (t.IsFaulted)
                Report(t.Exception!.GetBaseException()); // reading Exception observes it
            else if (t.IsCanceled)
                Report(new TaskCanceledException(t));
            else if (t.Result is { } state)
                Deliver(state);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return true;
    }

    private void Deliver(OverlayState state)
    {
        try
        {
            _deliver(state);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private void Report(Exception ex)
    {
        try
        {
            _fault(ex);
        }
        catch (Exception)
        {
            // Nothing more can be done; never let a continuation fault unobserved.
        }
    }
}
