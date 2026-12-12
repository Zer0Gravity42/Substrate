namespace Mining.Core.Pipeline;

/// <summary>
/// When the rock panel gets a full look (the reference's lookForRock). The pings are read on every tick regardless.
/// <list type="bullet">
/// <item>A panel is up while fewer than <see cref="MissesUp"/> full looks in a row found nothing and a figure was read since
/// the rock was last forgotten (after <see cref="MissesGone"/> empty looks).</item>
/// <item>While it is up: a full look every <see cref="PanelUpWait"/>, and the reader may not rest between searches.</item>
/// <item>At once instead, while the panel settles (up to <see cref="SettlingLooks"/> looks in a row) or shows its labels
/// with no figure read (up to <see cref="QuickLooks"/>).</item>
/// <item>With none up, every tick goes to the reader, which rests between searches and glances at the last panel's place
/// (<see cref="IPacedPanelReader"/>); a tick it rested is not a look.</item>
/// </list>
/// One thread.
/// </summary>
public sealed class RockLookSchedule
{
    public static readonly TimeSpan PanelUpWait = TimeSpan.FromMilliseconds(700);
    public const int SettlingLooks = 4;
    public const int QuickLooks = 3;
    public const int MissesUp = 4;
    public const int MissesGone = 8;

    private DateTime? _last;
    private int _misses;
    private int _rockLooks;
    private bool _labelsOnly;
    private int _quick;
    private bool _settling;
    private int _settlingLooks;

    public bool PanelUp => _misses < MissesUp && _rockLooks > 0;

    private bool Quick => _labelsOnly && _quick < QuickLooks;
    private bool Settling => _settling && _settlingLooks < SettlingLooks;

    /// <summary>Whether the reader may rest between searches on the next look (only with no panel up and no quick look owed).</summary>
    public bool MayRest => !PanelUp && !Quick;

    /// <summary>True when this tick gets no full look: a panel is up, no re-look is owed and its wait has not passed; or none is up and
    /// <paramref name="panelsWanted"/> is false (the player sits in a ship that cannot mine, <see cref="Mining.Core.Logging.ShipPanels"/>).</summary>
    public bool Skip(DateTime now, bool panelsWanted = true) =>
        PanelUp ? !Quick && !Settling && _last is { } last && now - last < PanelUpWait : !panelsWanted;

    /// <summary>A full look was made at <paramref name="now"/>: what it found.</summary>
    /// <param name="figuresRead">At least one of the panel's figures was read.</param>
    /// <param name="labelsSeen">The panel's labels were found (with or without figures).</param>
    /// <param name="settling">The figures read have not settled yet, or the rock checks held them back.</param>
    public void Looked(DateTime now, bool figuresRead, bool labelsSeen, bool settling)
    {
        var quick = Quick;
        var settlingNow = Settling;
        _last = now;
        _labelsOnly = labelsSeen && !figuresRead;
        _quick = quick ? _quick + 1 : 0;
        _settlingLooks = settlingNow ? _settlingLooks + 1 : 0;
        _settling = figuresRead && settling;
        if (figuresRead)
        {
            _misses = 0;
            _rockLooks++;
        }
        else if (!labelsSeen && ++_misses >= MissesGone)
        {
            _rockLooks = 0; // the rock is gone
        }
    }
}
