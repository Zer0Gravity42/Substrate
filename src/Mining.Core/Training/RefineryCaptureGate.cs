namespace Mining.Core.Training;

/// <summary>
/// When to save a training frame of the refinery terminal without a key press: when a terminal is on screen, at most one
/// save per <see cref="MinInterval"/> and no more than <see cref="MaxPerSession"/> per session (4K frames are about 10 MB each).
/// The terminal reader is unvalidated, so its captures are what sets its numbers (docs/refinery-terminal-captures.md).
/// Not thread-safe: the read thread owns it.
/// </summary>
public sealed class RefineryCaptureGate
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(20);
    public const int MaxPerSession = 40;

    /// <summary>Why the frame was saved, as the capture's note and the app window's line say it.</summary>
    public const string Why = "refinery terminal";

    private DateTimeOffset? _last;

    /// <summary>Saves decided this session.</summary>
    public int Saved { get; private set; }

    public bool Full => Saved >= MaxPerSession;

    /// <summary>Whether to save the frame of a tick that shows a terminal; counts it when so.</summary>
    public bool Due(DateTimeOffset now)
    {
        if (Full) return false;
        if (_last is { } last && now >= last && now - last < MinInterval) return false;
        _last = now;
        Saved++;
        return true;
    }
}
