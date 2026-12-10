using Mining.Core.Config;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// Where the overlay's scan-panel group is drawn for each read: at this read's panel, in any ship and seat. Nothing is saved.
/// <para>
/// A part a read lacks (the badge, the rows, a measured pitch) comes from the last validated read of the same seat and label
/// size on the same frame size, kept relative to the panel's top-left. A kept part is replaced only when a validated read
/// finds it 2 px or more away, so the notes do not shimmer. Unclear reads never change what is kept. The memory is dropped
/// when the seat, the size or the frame size changes, when the reader names no seat or size, and after
/// <see cref="GoneReads"/> reads without a panel.
/// </para>
/// A panel that moved less than <see cref="DriftDeadband"/> pixels since the last read is drawn where it was (the reader's
/// own jitter); <see cref="Unapplied"/> says how far that left the drawing from the read, for <see cref="PanelFollower"/>.
/// UI thread only.
/// </summary>
public sealed class PanelGeometry
{
    /// <summary>Frame pixels a move must reach on an axis to count; smaller ones are the reader's own jitter.</summary>
    public const int DriftDeadband = 2;

    /// <summary>How many measured row pitches the grid's pitch is taken from.</summary>
    public const int PitchReads = 5;

    /// <summary>Reads without a panel after which the memory is dropped (the rock view's own hold).</summary>
    public const int GoneReads = RockViewHold.Misses;

    /// <summary>How far two label sizes may differ (as a ratio) and still be the same seat size.</summary>
    public const double ScaleTolerance = 0.03;

    private sealed record Key(char Seat, double Scale, int FrameWidth, int FrameHeight)
    {
        public bool Known => Seat != '\0' && Scale > 0 && FrameWidth > 0 && FrameHeight > 0;

        public bool Matches(Key other) =>
            Known && other.Known && Seat == other.Seat && FrameWidth == other.FrameWidth && FrameHeight == other.FrameHeight
            && Math.Abs(other.Scale / Scale - 1) <= ScaleTolerance;
    }

    // The memory: parts relative to the panel bounds' top-left, for the seat and size in _key.
    private Key? _key;
    private PixelRect? _row;
    private int _pitch;
    private bool _pitchGuessed;
    private readonly List<int> _pitches = []; // the last PitchReads measured pitches, oldest first
    private PixelRect? _badge;

    // Where the panel was last drawn, for the dead band and Unapplied.
    private PixelRect? _drawn;
    private (char Seat, int Width, int Height) _drawnOn;
    private int _gone;

    /// <summary>
    /// The geometry to draw this read's panel group with, in this frame's pixels, or null when there is no panel (or the
    /// overlay is not active).
    /// </summary>
    public PanelPin? Update(OverlayState state, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active || frameWidth <= 0 || frameHeight <= 0 || state.Panel is not { } view)
        {
            if (++_gone >= GoneReads)
                Reset();
            return null;
        }
        _gone = 0;

        var reading = view.Reading;
        var key = new Key(reading.Seat, reading.LabelScale, frameWidth, frameHeight);
        if (_key is not null && !_key.Matches(key))
            Forget();
        if (Measure(view, frameWidth, frameHeight) is not { } measured)
            return null;

        var bounds = measured.Bounds;
        if (_drawn is { } drawn && _drawnOn == (reading.Seat, frameWidth, frameHeight)
            && Math.Abs(bounds.X - drawn.X) < DriftDeadband && Math.Abs(bounds.Y - drawn.Y) < DriftDeadband)
            bounds = drawn;
        _drawn = bounds;
        _drawnOn = (reading.Seat, frameWidth, frameHeight);

        if ((view.Summary is not null || view.Pending) && key.Known)
            Remember(measured, key);

        var (dx, dy) = (bounds.X - measured.Bounds.X, bounds.Y - measured.Bounds.Y);
        PixelRect Shift(PixelRect r) => r with { X = r.X + dx, Y = r.Y + dy };
        PixelRect On(PixelRect rel) => rel with { X = bounds.X + rel.X, Y = bounds.Y + rel.Y };

        var row = _row is { } keptRow ? On(keptRow) : measured.FirstRow is { } r ? Shift(r) : (PixelRect?)null;
        var (pitch, guessed) = _pitch > 0 ? (_pitch, _pitchGuessed) : (measured.RowPitch, measured.PitchGuessed);
        var badge = _badge is { } keptBadge ? On(keptBadge) : measured.Badge is { } b ? Shift(b) : (PixelRect?)null;
        return new PanelPin(bounds, row, pitch, badge, frameWidth, frameHeight, guessed, _badge is null && measured.BadgeGuessed);
    }

    /// <summary>How far (frame pixels) a read's panel at <paramref name="readBounds"/> stands from where the group was last drawn.</summary>
    public (int X, int Y) Unapplied(PixelRect readBounds) =>
        _drawn is { } drawn ? (readBounds.X - drawn.X, readBounds.Y - drawn.Y) : (0, 0);

    /// <summary>Forgets everything (the overlay hid, or debug replay moved to another screenshot).</summary>
    public void Reset()
    {
        Forget();
        _drawn = null;
        _gone = 0;
    }

    private void Forget()
    {
        _key = null;
        _row = null;
        _pitch = 0;
        _pitchGuessed = false;
        _pitches.Clear();
        _badge = null;
    }

    private void Remember(PanelPin measured, Key key)
    {
        _key = key;
        PixelRect Rel(PixelRect r) => r with { X = r.X - measured.Bounds.X, Y = r.Y - measured.Bounds.Y };
        if (measured.FirstRow is { } row && Moved(_row, Rel(row)))
            _row = Rel(row);
        if (measured.FirstRow is not null && measured.RowPitch > 0)
        {
            // The grid's pitch is the one most of the last few reads measured (the oldest on a tie), so one odd read neither
            // sets nor moves it and later good reads correct an odd first one. A guessed pitch is used only until one is measured.
            if (measured.PitchGuessed)
            {
                if (_pitch <= 0)
                    (_pitch, _pitchGuessed) = (measured.RowPitch, true);
            }
            else
            {
                _pitches.Add(measured.RowPitch);
                if (_pitches.Count > PitchReads)
                    _pitches.RemoveAt(0);
                (_pitch, _pitchGuessed) = (MostCommon(_pitches), false);
            }
        }
        if (!measured.BadgeGuessed && measured.Badge is { } badge && Moved(_badge, Rel(badge)))
            _badge = Rel(badge);
    }

    private static int MostCommon(List<int> values) =>
        values.Select((v, i) => (v, i)).GroupBy(p => p.v).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(p => p.i)).First().Key;

    private static bool Moved(PixelRect? kept, PixelRect now) =>
        kept is not { } k || Math.Abs(k.X - now.X) >= DriftDeadband || Math.Abs(k.Y - now.Y) >= DriftDeadband
        || Math.Abs(k.Width - now.Width) >= DriftDeadband || Math.Abs(k.Height - now.Height) >= DriftDeadband;

    /// <summary>
    /// The geometry this panel read gives on its own, in its frame pixels: the panel bounds, the first row spanning the rows'
    /// left-most to right-most edge, the median distance between row tops (a single row: 1.85 row heights, the game's spacing),
    /// and the badge when it was read. Rows come from the summary when there is one, else the reading. FirstRow is null without
    /// a row; null when the panel bounds are empty.
    /// </summary>
    public static PanelPin? Measure(PanelView panel, int frameWidth = 0, int frameHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var reading = panel.Reading;
        if (!Real(reading.Bounds))
            return null;
        var rows = (panel.Summary?.Rows.Select(r => r.Bounds) ?? (reading.Rows ?? []).Select(r => r.Bounds))
            .Where(Real).OrderBy(r => r.Y).ToList();

        PixelRect? first = null;
        var pitch = 0;
        var guessed = false;
        if (rows.Count > 0)
        {
            var left = rows.Min(r => r.X);
            var right = rows.Max(r => (long)r.X + r.Width);
            first = new PixelRect(left, rows[0].Y, (int)Math.Min(int.MaxValue, right - left), rows[0].Height);
            var gaps = rows.Zip(rows.Skip(1), (a, b) => b.Y - a.Y).Where(g => g > 0).Order().ToList();
            pitch = gaps.Count > 0 ? gaps[(gaps.Count - 1) / 2] : 0; // the lower middle of the gaps
            if (pitch < 1)
            {
                pitch = Math.Max(rows[0].Height + 1, (int)Math.Round(rows[0].Height * 1.85));
                guessed = true;
            }
        }
        var badgeRead = Real(reading.BadgeBounds);
        return new PanelPin(reading.Bounds, first, pitch, badgeRead ? reading.BadgeBounds : EstimateBadge(reading.Bounds), frameWidth, frameHeight,
            guessed, !badgeRead);
    }

    /// <summary>
    /// Where the game's difficulty badge stands in a panel when none was read (the break pill sits under it): 0.313 of the panel's
    /// height down, 0.015 of its width in, 0.82 wide, 0.042 high. Measured on the MOLE bottom seat (panel 477x641, bar 392x27 at 7, 201),
    /// and the gap between the instability and composition lines of the pilot seat's panel fits the same shares.
    /// </summary>
    private static PixelRect EstimateBadge(PixelRect panel) => new(
        panel.X + (int)Math.Round(panel.Width * 0.015), panel.Y + (int)Math.Round(panel.Height * 0.313),
        (int)Math.Round(panel.Width * 0.82), (int)Math.Round(panel.Height * 0.042));

    private static bool Real(PixelRect r) => r.Width > 0 && r.Height > 0;
}
