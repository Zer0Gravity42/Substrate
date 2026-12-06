namespace Mining.App.Overlay;

/// <summary>
/// When edit mode leaves by itself: the game window has been gone for <see cref="GameGoneLimit"/>
/// (live only), or nothing was dragged, scaled or reset for <see cref="IdleLimit"/>. Pure, with an
/// injectable clock, so the timing is tested without a game.
/// </summary>
public sealed class EditFailsafe
{
    public static readonly TimeSpan DefaultGameGone = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultIdle = TimeSpan.FromMinutes(10);

    private readonly Func<DateTime> _now;
    private DateTime _lastTouch;
    private DateTime? _gameGoneSince;

    public EditFailsafe(Func<DateTime> now, TimeSpan? gameGone = null, TimeSpan? idle = null)
    {
        _now = now ?? throw new ArgumentNullException(nameof(now));
        GameGoneLimit = gameGone ?? DefaultGameGone;
        IdleLimit = idle ?? DefaultIdle;
        _lastTouch = _now();
    }

    public TimeSpan GameGoneLimit { get; }
    public TimeSpan IdleLimit { get; }

    /// <summary>Edit mode was entered: the idle clock starts and the game counts as present.</summary>
    public void Start()
    {
        _lastTouch = _now();
        _gameGoneSince = null;
    }

    /// <summary>The user dragged, scaled, reset or clicked something.</summary>
    public void Touch() => _lastTouch = _now();

    /// <summary>Whether the game window is known right now.</summary>
    public void Game(bool present)
    {
        if (present)
            _gameGoneSince = null;
        else
            _gameGoneSince ??= _now();
    }

    /// <summary>Why edit mode should leave now, or null to stay.</summary>
    public string? ExitReason()
    {
        var now = _now();
        if (_gameGoneSince is { } gone && now - gone >= GameGoneLimit)
            return "the game window is gone";
        if (now - _lastTouch >= IdleLimit)
            return $"no change for {IdleLimit.TotalMinutes:0} minutes";
        return null;
    }
}
