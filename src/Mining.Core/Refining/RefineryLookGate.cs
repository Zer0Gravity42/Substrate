namespace Mining.Core.Refining;

/// <summary>
/// When to look at the screen for a refinery terminal. The look is cheap (header bars only) but not free, and a terminal
/// is only ever used standing at it, so:
/// <list type="bullet">
/// <item>never while mining: not within <see cref="AfterMining"/> of the mining HUD (a rock's scan panel or a scan ping) being
/// on screen. The app has no seat or on-foot signal of its own; the mining HUD is the sign the player sits at the controls
/// of a mining ship, and its absence the stand-in for "at a station or on foot";</item>
/// <item>about once a second (<see cref="Calm"/>), twice a second (<see cref="Busy"/>) while a terminal is up (header bars
/// found within <see cref="TerminalUpFor"/>), so a quote that stands on screen for a second or two is caught.</item>
/// </list>
/// Pure and not thread-safe: the read thread owns it.
/// </summary>
public sealed class RefineryLookGate
{
    public static readonly TimeSpan Calm = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan AfterMining = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan TerminalUpFor = TimeSpan.FromSeconds(3);

    /// <summary>How long after a terminal was last seen the "WORK ORDER DELIVERED" notice is still looked for.</summary>
    public static readonly TimeSpan NoticeFor = TimeSpan.FromSeconds(60);

    private DateTimeOffset? _miningSeen;
    private DateTimeOffset? _lastLook;
    private DateTimeOffset? _barsSeen;

    /// <summary>The mining HUD (scan panel or pings) was on screen at <paramref name="at"/>.</summary>
    public void MiningHudSeen(DateTimeOffset at) => _miningSeen = at;

    /// <summary>Whether a terminal's bars were found lately.</summary>
    public bool TerminalUp(DateTimeOffset now) => _barsSeen is { } seen && now - seen <= TerminalUpFor;

    /// <summary>Whether to look now.</summary>
    public bool Due(DateTimeOffset now)
    {
        if (_miningSeen is { } mining && now - mining < AfterMining) return false;
        if (_lastLook is not { } last || now < last) return true;
        return now - last >= (TerminalUp(now) ? Busy : Calm);
    }

    /// <summary>
    /// Whether a look that found no bars should still read the screen for the "WORK ORDER DELIVERED" notice: only when an
    /// order on the book is done (<paramref name="anyDone"/>) and a terminal was up lately (collecting the last order
    /// empties the list, and then there is no bar to find).
    /// </summary>
    public bool WantNotice(DateTimeOffset now, bool anyDone) => anyDone && _barsSeen is { } seen && now - seen <= NoticeFor;

    /// <summary>A look was made at <paramref name="now"/>; <paramref name="foundBars"/> says whether it found a terminal.</summary>
    public void Looked(DateTimeOffset now, bool foundBars)
    {
        _lastLook = now;
        if (foundBars) _barsSeen = now;
    }
}
