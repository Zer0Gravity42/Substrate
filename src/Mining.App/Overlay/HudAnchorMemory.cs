using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>Where the game drew its close-up scan panel: the panel, its composition rows and its difficulty badge (null = not read).</summary>
public sealed record RememberedPanel(PixelRect Bounds, IReadOnlyList<PixelRect> Rows, PixelRect? Badge);

/// <summary>
/// The most recent real HUD anchors the overlay drew (one far tag, one scan panel) with the frame size they
/// were read at, so edit mode can draw its sample where the game's HUD really is. Only the last of each is kept.
/// <para>
/// It is fed the reader's <see cref="OverlayState"/>, never the planner's output: elements the
/// <see cref="AnchorStabilizer"/> holds for a moment after a missed read (presence grace) are copies of an
/// earlier real read and never reach it, and a read that misses an element leaves the last real read in place.
/// Only what the overlay would draw counts: an active state, a tag kind that is drawn, a non-empty rectangle,
/// and a panel that validated (or is pending, i.e. validated once and waits for an agreeing read).
/// </para>
/// Thread-safe (the overlay window uses it on the UI thread only).
/// </summary>
public sealed class HudAnchorMemory
{
    private readonly object _gate = new();
    private (PixelRect Rect, int W, int H)? _tag;
    private (RememberedPanel Panel, int W, int H)? _panel;

    public void Remember(OverlayState state, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active || frameWidth <= 0 || frameHeight <= 0)
            return;

        // Pings come nearest the frame centre first: the first drawn one is the tag the player is looking at
        // (the one the overlay's pop-up is drawn for; an unclear ping is never it).
        var tag = FarTagPinner.Pick(state);
        var panel = state.Panel is { } view && (view.Summary is not null || view.Pending) ? PanelOf(view.Reading) : null;

        lock (_gate)
        {
            if (tag is not null)
                _tag = (tag.Result.Bounds, frameWidth, frameHeight);
            if (panel is not null)
                _panel = (panel, frameWidth, frameHeight);
        }
    }

    /// <summary>The last far-tag rectangle, mapped to a frame of this size (see <see cref="Map"/>).</summary>
    public bool TryGetTag(int frameWidth, int frameHeight, out PixelRect tag)
    {
        tag = default;
        lock (_gate)
        {
            if (_tag is not { } t || frameWidth <= 0 || frameHeight <= 0)
                return false;
            tag = Map(t.Rect, t.W, t.H, frameWidth, frameHeight);
            return true;
        }
    }

    /// <summary>The last scan panel, mapped to a frame of this size (see <see cref="Map"/>).</summary>
    public bool TryGetPanel(int frameWidth, int frameHeight, out RememberedPanel panel)
    {
        panel = null!;
        lock (_gate)
        {
            if (_panel is not { } p || frameWidth <= 0 || frameHeight <= 0)
                return false;
            PixelRect M(PixelRect r) => Map(r, p.W, p.H, frameWidth, frameHeight);
            panel = new RememberedPanel(M(p.Panel.Bounds), p.Panel.Rows.Select(M).ToList(), p.Panel.Badge is { } b ? M(b) : null);
            return true;
        }
    }

    /// <summary>
    /// A rectangle read on a <paramref name="fromW"/> x <paramref name="fromH"/> frame, on a frame of another size:
    /// its position keeps its fraction of the frame, its size follows the frame height (the game's UI scale does).
    /// The same size returns it unchanged.
    /// </summary>
    public static PixelRect Map(PixelRect r, int fromW, int fromH, int toW, int toH)
    {
        if (fromW == toW && fromH == toH)
            return r;
        var sx = (double)toW / fromW;
        var sy = (double)toH / fromH;
        return new PixelRect((int)Math.Round(r.X * sx), (int)Math.Round(r.Y * sy),
            Math.Max(1, (int)Math.Round(r.Width * sy)), Math.Max(1, (int)Math.Round(r.Height * sy)));
    }

    private static bool Real(PixelRect r) => r.Width > 0 && r.Height > 0;

    private static RememberedPanel? PanelOf(PanelReading reading)
    {
        var rows = (reading.Rows ?? []).Select(r => r.Bounds).Where(Real).ToList();
        if (rows.Count == 0)
            return null;
        return new RememberedPanel(reading.Bounds, rows, Real(reading.BadgeBounds) ? reading.BadgeBounds : null);
    }
}
