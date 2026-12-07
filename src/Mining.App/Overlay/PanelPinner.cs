using Mining.Core.Config;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// Pins the overlay's scan-panel group (row notes, quality washes, top line, CANNOT MINE pill, grey pill) per
/// monitor, so it never moves on its own: the game's panel is a fixed HUD element, while the reader's boxes
/// for it change with the background behind the HUD (e.g. when the ship pitches).
/// <para>
/// The first panel read on a monitor that validated (summary set) or is pending sets the pin, once, and it is
/// saved in <see cref="Settings.PanelPins"/>. Before that, the first unclear panel's bounds set a session-only
/// pin (for the grey pill) that the first validated read replaces. After that nothing read moves it; a pin
/// without a badge takes the first badge read, once, and a pin taken from a one-row panel (pitch guessed)
/// takes the measured pitch of the first validated read with two or more rows, once. Edit mode's reset of a panel element clears it
/// (<see cref="EditMode.Reset"/> in settings, <see cref="Forget"/> here). Pins are in the frame pixels they
/// were read at and are mapped to the current frame size like <see cref="HudAnchorMemory.Map"/>.
/// </para>
/// A save that throws is reported through <see cref="SaveFailed"/>; the pin stays in memory. UI thread only.
/// </summary>
public sealed class PanelPinner
{
    private readonly Action<Settings>? _save;
    private readonly Dictionary<string, PanelPin> _kept = new(StringComparer.Ordinal); // validated pins when not saving
    private readonly Dictionary<string, PanelPin> _temporary = new(StringComparer.Ordinal); // from unclear panels
    private readonly Dictionary<string, Drift> _drift = new(StringComparer.Ordinal);

    /// <summary>
    /// How far the game's panel has moved since the first read that found it by its label column (<see cref="PanelReading.Anchored"/>)
    /// on this monitor: that read's panel bounds, the frame size they are in, and the offset now. A move under
    /// <see cref="DriftDeadband"/> pixels on both axes is noise and leaves the offset alone.
    /// </summary>
    private sealed record Drift(PixelRect Reference, int FrameWidth, int FrameHeight, int Dx, int Dy);

    /// <summary>Pixels (in a 2160-line frame) a move must reach on an axis to count; smaller ones are the reader's own jitter.</summary>
    public const int DriftDeadband = 2;

    /// <param name="save">Persists the settings; null keeps validated pins for this session only (debug replay).</param>
    public PanelPinner(Action<Settings>? save) => _save = save;

    /// <summary>A pin could not be saved (the message is for the app window's warning area).</summary>
    public event Action<string>? SaveFailed;

    /// <summary>
    /// Takes this read's panel into account (see the class summary) and returns the monitor's pin mapped to a
    /// <paramref name="frameWidth"/> x <paramref name="frameHeight"/> frame, or null when there is none.
    /// </summary>
    public PanelPin? Update(OverlayState state, Settings settings, string monitor, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        if (state.Status != EngineStatus.Active || state.Panel is not { } panel || monitor is null || frameWidth <= 0 || frameHeight <= 0)
            return Current(settings, monitor!, frameWidth, frameHeight, drift: true);

        Follow(settings, panel, monitor, frameWidth, frameHeight);
        var validated = panel.Summary is not null || panel.Pending;
        var read = From(panel, frameWidth, frameHeight);
        if (Pinned(settings, monitor) is { } pinned)
        {
            // Two parts a pin may lack are filled once, from a validated read; nothing pinned moves.
            var filled = pinned;
            if (validated && pinned.Badge is null && read?.Badge is { } badge)
                filled = filled with { Badge = Map(badge, read, pinned.FrameWidth, pinned.FrameHeight) };
            if (validated && pinned.PitchGuessed && read is { PitchGuessed: false, RowPitch: > 0 } measured)
                filled = filled with { RowPitch = Map(measured, pinned.FrameWidth, pinned.FrameHeight).RowPitch, PitchGuessed = false };
            if (filled != pinned)
                Store(settings, monitor, filled);
        }
        else if (validated && read is { IsUsable: true })
        {
            Store(settings, monitor, read);
            _temporary.Remove(monitor);
        }
        else if (!_temporary.ContainsKey(monitor) && read is not null)
        {
            _temporary[monitor] = read with { FirstRow = null, RowPitch = 0 };
        }
        return Current(settings, monitor, frameWidth, frameHeight, drift: true);
    }

    /// <summary>
    /// The monitor's pin (the validated one, else the session one) mapped to this frame size, or null. With
    /// <paramref name="drift"/> (and <see cref="Settings.FollowPanelDrift"/>) it is moved by how far the game's panel has
    /// drifted; edit mode asks without, to lay its sample where the pin was set.
    /// </summary>
    public PanelPin? Current(Settings settings, string monitor, int frameWidth, int frameHeight, bool drift = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (monitor is null || frameWidth <= 0 || frameHeight <= 0)
            return null;
        var pin = Pinned(settings, monitor) ?? _temporary.GetValueOrDefault(monitor);
        if (pin is null)
            return null;
        var mapped = Map(pin, frameWidth, frameHeight);
        if (drift && settings.FollowPanelDrift && _drift.GetValueOrDefault(monitor) is { } d
            && d.FrameWidth == frameWidth && d.FrameHeight == frameHeight && (d.Dx != 0 || d.Dy != 0))
            return Shifted(mapped, d.Dx, d.Dy);
        return mapped;
    }

    /// <summary>Takes this read's panel position into the drift of the monitor (see <see cref="Drift"/>).</summary>
    private void Follow(Settings settings, PanelView panel, string monitor, int frameWidth, int frameHeight)
    {
        var bounds = panel.Reading.Bounds;
        if (!settings.FollowPanelDrift || !panel.Reading.Anchored || !Real(bounds))
            return;
        if (_drift.GetValueOrDefault(monitor) is not { } d || d.FrameWidth != frameWidth || d.FrameHeight != frameHeight)
        {
            // The first anchored read at this frame size. With a pin the reference is the pin's own panel place: the group was set
            // up against the panel there, and a launch's first read is any pose of the HUD's sway (it left the group 10 px off
            // for a whole session, 2026-12-07). Without one the panel is where the pin will be set.
            // (A pin from another frame size is only a scaled guess: a resized window starts again from this read.)
            var reference = Pinned(settings, monitor) is { } pin && pin.FrameWidth == frameWidth && pin.FrameHeight == frameHeight ? pin.Bounds : bounds;
            _drift[monitor] = new Drift(reference, frameWidth, frameHeight, bounds.X - reference.X, bounds.Y - reference.Y);
            return;
        }
        var dx = bounds.X - d.Reference.X;
        var dy = bounds.Y - d.Reference.Y;
        if (Math.Abs(dx - d.Dx) >= DriftDeadband || Math.Abs(dy - d.Dy) >= DriftDeadband)
            _drift[monitor] = d with { Dx = dx, Dy = dy };
    }

    /// <summary>
    /// How far (frame pixels) the panel of a read at <paramref name="readBounds"/> stands from where the group is drawn for
    /// it: the part of its drift the dead band held back. Zero without drift following or a drift reference.
    /// </summary>
    public (int X, int Y) Unapplied(Settings settings, string monitor, PixelRect readBounds, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.FollowPanelDrift || monitor is null || _drift.GetValueOrDefault(monitor) is not { } d
            || d.FrameWidth != frameWidth || d.FrameHeight != frameHeight)
            return (0, 0);
        return (readBounds.X - d.Reference.X - d.Dx, readBounds.Y - d.Reference.Y - d.Dy);
    }

    /// <summary>
    /// The pin moved to where the game's panel stood in one frame (<paramref name="panel"/>, that read's panel bounds): edit mode
    /// lays its sample there, on the still frame it shows. Only the place moves; the pin's rows and badge keep their place on the panel.
    /// </summary>
    public static PanelPin MovedTo(PanelPin pin, PixelRect panel)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return Real(panel) ? Shifted(pin, panel.X - pin.Bounds.X, panel.Y - pin.Bounds.Y) : pin;
    }

    /// <summary>The pin moved by a shift in frame pixels, rounded.</summary>
    public static PanelPin Moved(PanelPin pin, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var (x, y) = ((int)Math.Round(dx), (int)Math.Round(dy));
        return x == 0 && y == 0 ? pin : Shifted(pin, x, y);
    }

    private static PanelPin Shifted(PanelPin pin, int dx, int dy)
    {
        PixelRect S(PixelRect r) => r with { X = r.X + dx, Y = r.Y + dy };
        return pin with { Bounds = S(pin.Bounds), FirstRow = pin.FirstRow is { } row ? S(row) : null, Badge = pin.Badge is { } b ? S(b) : null };
    }

    /// <summary>Forgets the session pins of one monitor (edit mode's reset; the saved one is cleared by <see cref="EditMode.Reset"/>).</summary>
    public void Forget(string monitor)
    {
        if (monitor is null)
            return;
        _kept.Remove(monitor);
        _drift.Remove(monitor);
        _temporary.Remove(monitor);
    }

    /// <summary>Forgets every session pin (debug replay: a new screenshot may be another HUD).</summary>
    public void ForgetAll()
    {
        _kept.Clear();
        _drift.Clear();
        _temporary.Clear();
    }

    /// <summary>
    /// The pin this panel read would set, in its own frame pixels: the panel bounds, the first row spanning
    /// the rows' left-most to right-most edge, the median distance between row tops (a single row: 1.85 row
    /// heights, the game's spacing), and the badge when it was read. Rows come from the summary when there is
    /// one, else the reading. FirstRow is null without a row; null when the panel bounds are empty.
    /// </summary>
    public static PanelPin? From(PanelView panel, int frameWidth = 0, int frameHeight = 0)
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
            pitch = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
            if (pitch < 1)
            {
                pitch = Math.Max(rows[0].Height + 1, (int)Math.Round(rows[0].Height * 1.85));
                guessed = true;
            }
        }
        return new PanelPin(reading.Bounds, first, pitch, Real(reading.BadgeBounds) ? reading.BadgeBounds : null, frameWidth, frameHeight,
            guessed);
    }

    /// <summary>The pin on a frame of another size (positions keep their fraction, sizes and pitch follow the height).</summary>
    public static PanelPin Map(PanelPin pin, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if ((pin.FrameWidth == frameWidth && pin.FrameHeight == frameHeight) || pin.FrameWidth <= 0 || pin.FrameHeight <= 0)
            return pin with { FrameWidth = frameWidth, FrameHeight = frameHeight };
        PixelRect M(PixelRect r) => Map(r, pin, frameWidth, frameHeight);
        var pitch = pin.RowPitch > 0 ? Math.Max(1, (int)Math.Round(pin.RowPitch * (double)frameHeight / pin.FrameHeight)) : 0;
        return pin with
        {
            Bounds = M(pin.Bounds), FirstRow = pin.FirstRow is { } row ? M(row) : null, RowPitch = pitch,
            Badge = pin.Badge is { } b ? M(b) : null, FrameWidth = frameWidth, FrameHeight = frameHeight,
        };
    }

    private static PixelRect Map(PixelRect r, PanelPin from, int toW, int toH) =>
        HudAnchorMemory.Map(r, from.FrameWidth, from.FrameHeight, toW, toH);

    private PanelPin? Pinned(Settings settings, string monitor)
    {
        var pin = _save is null ? _kept.GetValueOrDefault(monitor) : settings.PanelPins?.GetValueOrDefault(monitor);
        return pin is { IsUsable: true } ? pin : null; // a damaged entry counts as none
    }

    private void Store(Settings settings, string monitor, PanelPin pin)
    {
        if (_save is null)
        {
            _kept[monitor] = pin;
            return;
        }
        settings.PanelPins ??= new Dictionary<string, PanelPin>();
        settings.PanelPins[monitor] = pin;
        try
        {
            _save(settings);
        }
        catch (Exception ex)
        {
            SaveFailed?.Invoke($"Overlay panel position not saved ({ex.Message}); it applies until the app closes");
        }
    }

    private static bool Real(PixelRect r) => r.Width > 0 && r.Height > 0;
}
