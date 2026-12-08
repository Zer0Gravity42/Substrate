using Mining.Core.Overlay;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// The two-agreeing-reads rule. A ping that carries a number (Match, Complex, NoMatch, Salvage) is passed
/// on at once when one frame proves it (<see cref="SingleFrameProof"/>), else only when the previous read had the same number at the same tag (centres within
/// <see cref="MaxMoveInTagSizes"/> tag sizes); otherwise it becomes a grey "Reading…" (Unclear, no number,
/// raw text kept). A valid panel is passed on only when the previous read had a valid panel with the same
/// content (<see cref="PanelKeys.Content"/>: rock and badge, not position); otherwise it becomes
/// <see cref="PanelView.Pending"/>. Ship and Unclear pings and invalid panels pass straight through.
/// One frame (a tag fading in, motion blur, a residual misread) can therefore never show, alert or log a
/// value. <see cref="Reset"/> after a tick that read nothing (not focused, no capture, an error), so only
/// reads of an unbroken run count. Within a run, a read that simply did not find a tag (or the panel), with
/// nothing else read in its place, does not break the pair for up to <see cref="MissGraceReads"/> reads: a
/// tag the finder misses one read in five would otherwise rarely get two reads in a row and stay "Reading…".
/// The next read must still agree with the last one that was made. Not thread-safe.
/// </summary>
public sealed class ReadConfirmer
{
    /// <summary>How far a tag may move between two agreeing reads, in multiples of its larger side.</summary>
    public const double MaxMoveInTagSizes = 2.0;

    /// <summary>
    /// How many reads in a row may miss a tag or panel (nothing read there) before its pending read is
    /// forgotten: 3 reads, about 0.6 s at the app's 5 reads a second.
    /// </summary>
    public const int MissGraceReads = 3;

    /// <summary>How many reads in a row may miss the panel before its memory is forgotten (the reference holds a rock view for 8 misses).</summary>
    public const int PanelMissGraceReads = 8;

    private static readonly IReadOnlySet<string> NoTargets = new HashSet<string>();

    private List<(int Number, PixelRect Bounds, int Misses)> _lastNumbers = [];
    private string? _lastPanel;
    private int _panelMisses;

    /// <summary>Forgets the previous read.</summary>
    public void Reset()
    {
        _lastNumbers = [];
        _lastPanel = null;
        _panelMisses = 0;
    }

    /// <summary>The pings to show for this read (same order), remembering this read's numbers for the next.</summary>
    public IReadOnlyList<PingView> Pings(IReadOnlyList<PingView> pings, IReadOnlySet<string>? targets)
    {
        ArgumentNullException.ThrowIfNull(pings);
        var previous = _lastNumbers;
        var current = new List<(int, PixelRect, int)>();
        var shown = new List<PingView>(pings.Count);
        foreach (var ping in pings)
        {
            if (ping.Result.State is PingState.Ship or PingState.Unclear || ping.Result.Number is not int number)
            {
                shown.Add(ping);
                continue;
            }
            current.Add((number, ping.Result.Bounds, 0));
            if (SingleFrameProof(ping.Result) || previous.Any(p => p.Number == number && Near(p.Bounds, ping.Result.Bounds)))
            {
                shown.Add(ping);
                continue;
            }
            var waiting = new PingResult(PingState.Unclear, ping.Result.Bounds, null, [], ping.Result.Raw);
            shown.Add(new PingView(waiting, TagDecider.Decide(waiting, targets ?? NoTargets)));
        }

        // A number this read saw nothing at all near (a finder miss) is kept for a few reads, so the next
        // read of it can still agree with it; anything read there (another number, an unclear read, a ship)
        // replaces it, as before.
        foreach (var p in previous)
        {
            if (p.Misses < MissGraceReads && !pings.Any(x => Near(p.Bounds, x.Result.Bounds)))
                current.Add((p.Number, p.Bounds, p.Misses + 1));
        }
        _lastNumbers = current;
        return shown;
    }

    /// <summary>
    /// The panel to show for this read, remembering a valid panel's content for the next. No panel at all (a
    /// missed read) keeps that memory for <see cref="PanelMissGraceReads"/> reads; an invalid panel clears it. A panel
    /// <paramref name="steadied"/> over several looks already (<see cref="PanelSteadier"/>) needs no second agreeing read.
    /// A look that found the panel's labels but read none of its figures (<paramref name="labelsSeen"/>) is not a miss.
    /// </summary>
    public PanelView? Panel(PanelView? panel, bool steadied = false, bool labelsSeen = false)
    {
        if (panel is null)
        {
            if (labelsSeen) return null;
            if (++_panelMisses > PanelMissGraceReads)
                _lastPanel = null;
            return panel;
        }
        _panelMisses = 0;
        if (!panel.Validation.IsValid)
        {
            _lastPanel = null;
            return panel;
        }

        var key = PanelKeys.Content(panel.Reading);
        var agreed = key == _lastPanel;
        _lastPanel = key;
        if (agreed || steadied)
            return panel;
        return new PanelView(panel.Reading, PanelView.PendingValidation, null, new string?[panel.RowValues.Count], null, Pending: true);
    }

    /// <summary>The weakest glyph of a ping shown off one frame (<see cref="SingleFrameProof"/>) is at least this sure.</summary>
    public const double SingleFrameConfidence = 0.90;

    /// <summary>
    /// A ping that needs no second read (the reference method): exactly one ore's signature times a count, every glyph read at
    /// <see cref="SingleFrameConfidence"/> or better. Markers can stand on screen for one scan only, a misread rarely repeats,
    /// and a value read that cleanly that the table knows is the marker; anything less waits for the next read to agree.
    /// </summary>
    public static bool SingleFrameProof(PingResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.State == PingState.Match && result.ReadConfidence >= SingleFrameConfidence;
    }

    /// <summary>
    /// Whether two reads are the same tag: centres within <see cref="MaxMoveInTagSizes"/> times the larger side
    /// of either. Also how the overlay follows a tag from one read to the next.
    /// </summary>
    public static bool Near(PixelRect a, PixelRect b)
    {
        var limit = MaxMoveInTagSizes * Math.Max(Math.Max(a.Width, a.Height), Math.Max(b.Width, b.Height));
        return CentreDistanceSquared(a, b) <= limit * limit;
    }

    /// <summary>The squared distance between the two rectangles' centres, in pixels².</summary>
    public static double CentreDistanceSquared(PixelRect a, PixelRect b)
    {
        var dx = a.X + a.Width / 2.0 - (b.X + b.Width / 2.0);
        var dy = a.Y + a.Height / 2.0 - (b.Y + b.Height / 2.0);
        return dx * dx + dy * dy;
    }
}
