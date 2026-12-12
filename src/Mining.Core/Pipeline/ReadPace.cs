namespace Mining.Core.Pipeline;

/// <summary>
/// How often the screen is read, timed from the start of the last look (the reference method's cadence):
/// <list type="bullet">
/// <item>nothing on screen: every <see cref="Quiet"/>;</item>
/// <item>a panel, a tag, or a panel's labels on screen: every <see cref="Busy"/>;</item>
/// <item>a panel still settling: again at once, up to <see cref="SettlingRelooks"/> looks in a row; a panel whose labels
/// were seen but whose figures were not read: again at once, up to <see cref="LabelsOnlyRelooks"/>.</item>
/// </list>
/// The look-counting rules (the rock view's hold, the panel steadier) assume this pace. Reading back to back instead
/// kept a CPU core busy the whole time the game was up. One thread.
/// </summary>
public sealed class ReadPace
{
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(700);
    public const int SettlingRelooks = 4;
    public const int LabelsOnlyRelooks = 3;

    private DateTime? _started;
    private TimeSpan _wait = TimeSpan.Zero;
    private int _settling;
    private int _labelsOnly;

    /// <summary>Whether a look should start now.</summary>
    public bool Due(DateTime now) => _started is not { } started || now - started >= _wait;

    /// <summary>A look started at <paramref name="now"/>.</summary>
    public void Started(DateTime now) => _started = now;

    /// <summary>What the last look found; sets the wait before the next one.</summary>
    public void Observe(OverlayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active)
        {
            Settle(Quiet);
            return;
        }
        if (state.Panel is { Pending: true } && _settling < SettlingRelooks)
        {
            _settling++;
            _labelsOnly = 0;
            _wait = TimeSpan.Zero;
            return;
        }
        if (state.Panel is null && state.Doubt is not null && _labelsOnly < LabelsOnlyRelooks)
        {
            _labelsOnly++;
            _settling = 0;
            _wait = TimeSpan.Zero;
            return;
        }
        var busy = state.Panel is not null || state.Doubt is not null || state.Pings.Count > 0;
        if (state.Panel is not { Pending: true })
            _settling = 0;
        if (state.Doubt is null || state.Panel is not null)
            _labelsOnly = 0;
        _wait = busy ? Busy : Quiet;
    }

    private void Settle(TimeSpan wait)
    {
        _settling = 0;
        _labelsOnly = 0;
        _wait = wait;
    }
}
