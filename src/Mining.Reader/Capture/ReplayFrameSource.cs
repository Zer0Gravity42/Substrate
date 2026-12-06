using Mining.Core.Pipeline;

namespace Mining.Reader.Capture;

/// <summary>
/// Cycles through saved screenshots, each held for <see cref="Hold"/> captures (default
/// <see cref="DefaultHold"/>: a number or a valid panel is shown only when two reads agree, so each
/// screenshot is read twice; replay therefore runs at half the tick rate). Used for development and demos.
/// Each PNG is decoded when its turn comes and only the latest decoded frame is kept (reused while
/// it is held, or when the same file comes round again, e.g. a one-file replay), so a long replay of 4K
/// screenshots holds one frame in memory, not all of them. A file that cannot be loaded yields null for its turn.
/// Thread-safe.
/// </summary>
public sealed class ReplayFrameSource : IFrameSource
{
    /// <summary>Captures per screenshot: two, for the two-agreeing-reads rule.</summary>
    public const int DefaultHold = 2;

    private readonly string[] _paths;
    private readonly Lock _gate = new();
    private long _captures;
    private int _cachedIndex = -1;
    private Frame? _cached;
    private volatile int _lastPass;

    public ReplayFrameSource(IReadOnlyList<string> pngPaths, int hold = DefaultHold)
    {
        ArgumentNullException.ThrowIfNull(pngPaths);
        if (pngPaths.Count == 0)
            throw new ArgumentException("At least one PNG path is required.", nameof(pngPaths));
        ArgumentOutOfRangeException.ThrowIfLessThan(hold, 1);
        _paths = [.. pngPaths];
        Hold = hold;
    }

    public int Hold { get; }

    /// <summary>
    /// How many full cycles through the folder came before the screenshot of the latest <see cref="Capture"/>:
    /// 0 on the first pass. Replay uses it to play alert sounds on the first pass only.
    /// </summary>
    public int LastPass => _lastPass;

    /// <summary>The next screenshot in the cycle, or null if that file cannot be loaded. Never throws.</summary>
    public Frame? Capture()
    {
        lock (_gate)
        {
            var step = _captures++ / Hold;
            var i = (int)(step % _paths.Length);
            _lastPass = (int)Math.Min(int.MaxValue, step / _paths.Length);
            if (i != _cachedIndex)
            {
                _cached = null; // release the previous frame before decoding the next
                _cached = TryLoad(_paths[i]);
                _cachedIndex = i;
            }
            return _cached;
        }
    }

    private static Frame? TryLoad(string path)
    {
        try
        {
            return FrameLoader.FromPng(path);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
