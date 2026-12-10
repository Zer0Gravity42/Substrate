using Mining.Core.Overlay;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// The agreeing-reads rule, as the reference scan does it. A ping that carries a number (Match, Complex, NoMatch, Salvage)
/// is shown once the reads of that number within <see cref="WindowSeconds"/> reach what its evidence asks: a clean single
/// read (<see cref="SingleFrameProof"/>) shows at once, a number the line model read alone needs three reads, any other
/// needs two. The window holds the last <see cref="WindowSlots"/> reads that found a number, so the reads need not come
/// in a row: a read that found nothing, or an unclear one, neither enters the window nor cancels what is in it. Until the
/// number is shown it becomes a grey "Reading…" (Unclear, no number, raw text kept). A valid panel is passed on only when
/// the previous read had a valid panel with the same content (<see cref="PanelKeys.Content"/>: the rock, not position);
/// otherwise it becomes <see cref="PanelView.Pending"/>. Ship and Unclear pings and invalid panels pass straight through.
/// <see cref="Reset"/> after a tick that read nothing (not focused, no capture, an error). Not thread-safe.
/// </summary>
public sealed class ReadConfirmer
{
    /// <summary>How far a tag may move between two agreeing reads, in multiples of its larger side.</summary>
    public const double MaxMoveInTagSizes = 2.0;

    /// <summary>How long a read of a number stays in the window (the reference's RECENT_SECONDS).</summary>
    public const int WindowSeconds = 20;

    /// <summary>How many reads of numbers the window keeps (the reference's RECENT_SLOTS).</summary>
    public const int WindowSlots = 6;

    /// <summary>How many reads in a row may miss the panel before its memory is forgotten (the reference holds a rock view for 8 misses).</summary>
    public const int PanelMissGraceReads = 8;

    private static readonly IReadOnlySet<string> NoTargets = new HashSet<string>();

    /// <summary>The reads of numbers kept: the number, where, when, whether the line model read it alone, and how it was shown.</summary>
    private readonly List<(int Number, PixelRect Bounds, DateTime? At, bool Alone, PingView View)> _window = [];
    private string? _lastPanel;
    private int _panelMisses;

    /// <summary>Forgets the previous read.</summary>
    public void Reset()
    {
        _window.Clear();
        _lastPanel = null;
        _panelMisses = 0;
    }

    /// <summary>
    /// The pings to show for this read (same order), and the reads of numbers the window keeps. <paramref name="now"/> ages
    /// the window out after <see cref="WindowSeconds"/>; without it only the slot count limits the window.
    /// </summary>
    public IReadOnlyList<PingView> Pings(IReadOnlyList<PingView> pings, IReadOnlySet<string>? targets, DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(pings);
        if (now is { } at)
            _window.RemoveAll(w => w.At is { } seen && at - seen > TimeSpan.FromSeconds(WindowSeconds));

        var shown = new List<PingView>(pings.Count);
        var readNow = new List<(int Number, PixelRect Bounds, DateTime? At, bool Alone, PingView View)>();
        foreach (var ping in pings)
        {
            if (ping.Result.State is PingState.Ship or PingState.Unclear || ping.Result.Number is not int number)
            {
                shown.Add(ping);
                continue;
            }
            // A figure lost off a number read moments ago ("17,080" with its thin 1 gone reads 7,080) is not a new number: it
            // counts for the whole one, never shows itself, and needs three reads like a repaired one. Only a number not read
            // by the line model alone can be the whole: that reader can take the pin for a leading figure.
            var view = ping;
            var repaired = false;
            var whole = _window.LastOrDefault(w => !w.Alone && FragmentOf(number, w.Number) && Near(w.Bounds, ping.Result.Bounds));
            if (whole.View is { } wholeView)
            {
                number = whole.Number;
                view = wholeView with { Result = wholeView.Result with { Bounds = ping.Result.Bounds } };
                repaired = true;
            }
            // Counted against the window as it stood before this read: two tags with one number in the same read do not
            // agree with each other.
            var agreeing = 1 + _window.Count(w => w.Number == number && Near(w.Bounds, ping.Result.Bounds));
            readNow.Add((number, ping.Result.Bounds, now, ping.Result.LineAlone, view));
            var proof = !repaired && SingleFrameProof(ping.Result);
            if (proof || agreeing >= (repaired ? 3 : RequiredReads(ping.Result)))
            {
                shown.Add(view);
                continue;
            }
            var waiting = new PingResult(PingState.Unclear, ping.Result.Bounds, null, [], ping.Result.Raw);
            shown.Add(new PingView(waiting, TagDecider.Decide(waiting, targets ?? NoTargets)));
        }

        foreach (var r in readNow)
        {
            _window.Add(r);
            if (_window.Count > WindowSlots) _window.RemoveAt(0);
        }
        return shown;
    }

    /// <summary>The reads of a number the window needs before it shows: three for the line model alone, two for the rest.</summary>
    public static int RequiredReads(PingResult result) => result.LineAlone ? 3 : 2;

    /// <summary>
    /// Whether <paramref name="part"/> is <paramref name="whole"/> with its last figure or its leading figures lost (7,080 of
    /// 17,080; 3,900 of 39,000; 3,000 of 63,000). The tables cannot object: every multiple of 3,000 or 4,000 is a signature.
    /// </summary>
    public static bool FragmentOf(int part, int whole)
    {
        if (part <= 0 || whole <= part) return false;
        if (whole == part * 10) return true;
        for (long p = 10; p <= 100_000 && p <= whole; p *= 10)
            if (p > part && whole % p == part) return true;
        return false;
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
    /// <see cref="SingleFrameConfidence"/> or better; or any number the tables know that two readers read the same off one
    /// row (<see cref="PingResult.BothAgreed"/>). Markers can stand on screen for one scan only, a misread rarely repeats,
    /// and two readers that fail in different ways rarely fail the same way; anything less waits for more reads to agree.
    /// </summary>
    public static bool SingleFrameProof(PingResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.BothAgreed && result.State is PingState.Match or PingState.Complex or PingState.Salvage or PingState.Ground)
            return true;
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
