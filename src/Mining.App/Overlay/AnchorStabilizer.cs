using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// Keeps the overlay from flickering between reads. Positions are not its concern: the far-tag pop-up and the
/// scan-panel group are placed by <see cref="FarTagPlacer"/> and <see cref="PanelGeometry"/>. It is drawing only: the pipeline's results (<see cref="ReadConfirmer"/>, alerts, the session
/// log) are decided before this and are never changed by it. Never throws. Not thread-safe.
/// <para>
/// The far-tag slot holds a read value steady while its number stays on screen. The reader often alternates
/// for one number between the value, an unread "Reading…" and a finder miss; drawn as read, the pop-up would
/// blink between them. So the last read number drawn is remembered with the game rectangle it was read at:
/// <list type="bullet">
/// <item>a read number is drawn and remembered (a different number replaces the old one at once);</item>
/// <item>an unread tag <see cref="ReadConfirmer.Near"/> the remembered rectangle keeps the value drawn for up
/// to <see cref="FarTagHold"/> since it was last read, then shows "Reading…";</item>
/// <item>an unread tag elsewhere, or any other tag (a ship, salvage), is drawn as read and the value is
/// forgotten, so a value is never shown for something else;</item>
/// <item>no tag at all this read keeps the value for up to <see cref="FarTagMissHold"/> since it was last seen
/// (read, or unread near it), then nothing.</item>
/// </list>
/// A tag that is not a remembered value ("Reading…", SHIP, SALVAGE) and the panel group get the short
/// <see cref="PresenceGrace"/> instead: missed for a read, they are drawn again exactly as they were for up to
/// that long, and the next read replaces them. Everything is forgotten on <see cref="Reset"/> (the overlay
/// inactive or hidden) and on a new frame size.
/// </para>
/// </summary>
public sealed class AnchorStabilizer
{
    public static readonly TimeSpan DefaultPresenceGrace = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// How long a read far-tag value stays locked to its tag, since it was last read, while the tag is still found but
    /// does not read ("Reading…": glare, a bright planet, an odd frame). The lock follows the tag box as it moves, look by
    /// look; a different number read there, or the tag missing for <see cref="FarTagMissHold"/>, ends it at once. The cap
    /// only stops a lock from outliving the rock; after it the tag shows "Reading…".
    /// </summary>
    public static readonly TimeSpan FarTagHold = TimeSpan.FromSeconds(60);

    /// <summary>How long a read far-tag value stays drawn, since its tag was last seen, while no tag is found at all.</summary>
    public static readonly TimeSpan FarTagMissHold = TimeSpan.FromSeconds(1.5);

    private sealed class Group
    {
        public IReadOnlyList<OverlayItem> Drawn { get; set; } = [];
        public DateTime Seen { get; set; }
    }

    /// <summary>The last read number drawn in the far-tag slot, the game rectangle it was (last) seen at, and when.</summary>
    private sealed record Value(FarTagItem Drawn, PixelRect Bounds, DateTime Read, DateTime Seen);

    private readonly Func<DateTime> _clock;
    private readonly Group _tag = new();
    private readonly Group _panel = new();
    private Value? _value;
    private IReadOnlyList<PixelRect> _lastTags = [];
    private (int X, int Y)? _shift;

    /// <summary>
    /// All the tags this read found. Pings are pinned to rocks, so a head turn or the ship's sway moves every tag by about
    /// the same amount: when at least two tags each moved by nearly the same offset from their nearest place last read,
    /// that offset is this read's camera shift, and a locked tag is looked for where the shift put it.
    /// </summary>
    public void NoteTags(IReadOnlyList<PixelRect> tags)
    {
        _shift = null;
        if (tags.Count >= 2 && _lastTags.Count >= 2)
        {
            var moves = tags.Select(t => _lastTags.MinBy(l => ReadConfirmer.CentreDistanceSquared(l, t)))
                .Zip(tags, (l, t) => (X: t.X + t.Width / 2 - (l.X + l.Width / 2), Y: t.Y + t.Height / 2 - (l.Y + l.Height / 2)))
                .ToList();
            var mx = moves.Select(m => m.X).Order().ElementAt(moves.Count / 2);
            var my = moves.Select(m => m.Y).Order().ElementAt(moves.Count / 2);
            var spread = tags.Max(t => t.Height);
            if (moves.All(m => Math.Abs(m.X - mx) <= spread && Math.Abs(m.Y - my) <= spread))
                _shift = (mx, my);
        }
        _lastTags = tags;
    }
    private DateTime _now;
    private (int W, int H) _frame;

    public AnchorStabilizer(Func<DateTime> clock, TimeSpan? presenceGrace = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        PresenceGrace = presenceGrace is { } g && g >= TimeSpan.Zero ? g : DefaultPresenceGrace;
    }

    /// <summary>How long a missed tag that is not a held value, or a missed panel group, is still drawn.</summary>
    public TimeSpan PresenceGrace { get; }

    /// <summary>Starts a read: takes the time, and forgets everything when the frame size changed.</summary>
    public void BeginTick(int frameWidth, int frameHeight)
    {
        try
        {
            _now = _clock();
        }
        catch (Exception)
        {
            _now = DateTime.UtcNow;
        }
        if (_frame != (frameWidth, frameHeight))
        {
            Reset();
            _frame = (frameWidth, frameHeight);
        }
    }

    /// <summary>Forgets every held element and the held far-tag value (the overlay went inactive).</summary>
    public void Reset()
    {
        _tag.Drawn = [];
        _panel.Drawn = [];
        _value = null;
        _lastTags = [];
        _shift = null;
    }

    /// <summary>
    /// The far tag to draw (see the class summary). <paramref name="ping"/> is this read's ping for the slot
    /// (<see cref="FarTagPlacer.Pick"/>) and <paramref name="drawn"/> the tag drawn for it as read; either null
    /// = no tag this read.
    /// </summary>
    public IReadOnlyList<OverlayItem> HoldTag(PingView? ping, FarTagItem? drawn)
    {
        if (ping?.Result is null || drawn is null)
        {
            if (_value is { } held)
            {
                if (_now - held.Seen <= FarTagMissHold)
                    return [held.Drawn];
                _value = null;
            }
            return Hold(_tag, []);
        }

        if (FarTagPlacer.IsNumberRead(ping))
        {
            _value = new Value(drawn, ping.Result.Bounds, _now, _now);
            _tag.Drawn = []; // a held "Reading…" or SHIP never comes back over a value
            return [drawn];
        }

        if (ping.Tag?.Kind == TagKind.Unsure && _value is { } value && (ReadConfirmer.Near(value.Bounds, ping.Result.Bounds)
                || _shift is { } sh && ReadConfirmer.Near(value.Bounds with { X = value.Bounds.X + sh.X, Y = value.Bounds.Y + sh.Y }, ping.Result.Bounds))
            && _now - value.Read <= FarTagHold)
        {
            // The value stays, drawn where the ping is now placed (live placement: the ping may have moved).
            var moved = value.Drawn with { Anchor = drawn.Anchor };
            _value = value with { Drawn = moved, Bounds = ping.Result.Bounds, Seen = _now };
            return [moved];
        }

        _value = null; // unread elsewhere, past the hold, or another kind of tag: never the old value
        return Hold(_tag, [drawn]);
    }

    /// <summary>
    /// The panel group to draw (notes, highlights, top line, pills): this read's when it has any, which
    /// replaces the last one entirely; else the last one drawn, exactly, for up to <see cref="PresenceGrace"/>.
    /// </summary>
    public IReadOnlyList<OverlayItem> HoldPanel(IReadOnlyList<OverlayItem> drawn) => Hold(_panel, drawn);

    private IReadOnlyList<OverlayItem> Hold(Group group, IReadOnlyList<OverlayItem> drawn)
    {
        if (drawn is { Count: > 0 })
        {
            group.Drawn = drawn;
            group.Seen = _now;
            return drawn;
        }
        if (group.Drawn.Count > 0 && _now - group.Seen <= PresenceGrace)
            return group.Drawn;
        group.Drawn = [];
        return [];
    }
}
