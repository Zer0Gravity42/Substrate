namespace Mining.Core.Pipeline;

/// <summary>
/// Keeps the rock's panel on view across looks that read nothing new (the reference method), so the overlay does not
/// flick between the panel and the signature tags whenever a reading is missed.
/// <list type="bullet">
/// <item>A panel shown (read, valid, confirmed) is the view; it stands until it is replaced or dropped.</item>
/// <item>A look that finds the panel's labels but reads none of its figures is "seen", not a miss: the view stays.</item>
/// <item>A look that finds nothing is a miss; after <see cref="Misses"/> in a row (twelve seconds at the usual pace)
/// the view is dropped. Nobody scans a new rock inside that time.</item>
/// <item>A signature read on a look that found nothing drops the view at once: the player is scanning again.</item>
/// </list>
/// Pure; one thread.
/// </summary>
public sealed class RockViewHold
{
    /// <summary>Looks in a row that find nothing before the view is dropped.</summary>
    public const int Misses = 8;

    private PanelView? _view;
    private int _misses;
    private bool _empty; // the last look found nothing

    /// <summary>Whether a panel is held (it may be shown again by <see cref="Apply"/>).</summary>
    public bool Holding => _view is not null;

    public void Reset()
    {
        _view = null;
        _misses = 0;
        _empty = false;
    }

    /// <summary>A signature was read between looks: true (and the view is dropped) when the last look found nothing.</summary>
    public bool SignatureRead()
    {
        if (_view is null || !_empty) return false;
        Reset();
        return true;
    }

    /// <summary>
    /// The panel to show after this look. <paramref name="shown"/> is what the confirmation gave (null when no panel was
    /// read); <paramref name="labelsSeen"/> whether the panel reader found anything of a panel at all (its labels, with or
    /// without figures); <paramref name="signatureRead"/> whether a signature (ping) was read on this look.
    /// </summary>
    public PanelView? Apply(PanelView? shown, bool labelsSeen, bool signatureRead)
    {
        if (shown is not null)
        {
            // An unclear or still-pending panel is shown as it is; only a settled one becomes the held view.
            if (shown is { Pending: false, Summary: not null })
            {
                _view = shown;
                _misses = 0;
                _empty = false;
            }
            return shown;
        }
        if (_view is null) return null;
        if (labelsSeen)
        {
            _empty = false;
            return _view; // seen, not a miss
        }
        _empty = true;
        if (signatureRead || ++_misses > Misses)
        {
            Reset();
            return null;
        }
        return _view;
    }
}
