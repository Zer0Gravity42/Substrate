using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// Pins the overlay's single far-scan tag pop-up per monitor, so it never moves on its own (user, 2026-12-03:
/// "The overlay should NOT move unless the user moves it. Ever").
/// <para>
/// The pop-up is drawn for one ping only, <see cref="FarTagPlacer.Pick"/>: the first one the overlay draws a tag for (pings
/// come nearest the frame centre first; an unclear ping gets no tag). The first time it is a read number
/// (<see cref="FarTagPlacer.IsNumberRead"/>; never a SHIP group or Salvage marker) on a monitor without a pin, its game
/// rectangle becomes the pin, once, and is saved in <see cref="Settings.FarTagPins"/>.
/// After that nothing read moves it; the text and colour still come from each read. Edit mode moves and scales
/// it (the farTag layout) and its reset clears the pin (<see cref="EditMode.Reset"/> in settings,
/// <see cref="Forget"/> here). Pins are mapped to the current frame size like <see cref="HudAnchorMemory.Map"/>.
/// </para>
/// A save that throws is reported through <see cref="SaveFailed"/>; the pin stays in memory. UI thread only.
/// </summary>
public sealed class FarTagPinner
{
    private readonly Action<Settings>? _save;
    private readonly Dictionary<string, FarTagPin> _kept = new(StringComparer.Ordinal); // pins when not saving

    /// <param name="save">Persists the settings; null keeps pins for this session only (debug replay).</param>
    public FarTagPinner(Action<Settings>? save) => _save = save;

    /// <summary>A pin could not be saved (the message is for the app window's warning area).</summary>
    public event Action<string>? SaveFailed;

    /// <summary>
    /// Pins this read's tag when the monitor has no pin yet and it is a number read (<see cref="FarTagPlacer.IsNumberRead"/>), and returns the monitor's pin mapped to a
    /// <paramref name="frameWidth"/> x <paramref name="frameHeight"/> frame, or null when there is none.
    /// </summary>
    public PixelRect? Update(OverlayState state, Settings settings, string monitor, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        if (state.Status == EngineStatus.Active && monitor is not null && frameWidth > 0 && frameHeight > 0
            && Pinned(settings, monitor) is null && FarTagPlacer.Pick(state) is { } ping && FarTagPlacer.IsNumberRead(ping))
        {
            Store(settings, monitor, new FarTagPin(ping.Result.Bounds, frameWidth, frameHeight));
        }
        return Current(settings, monitor!, frameWidth, frameHeight);
    }

    /// <summary>The monitor's pin mapped to this frame size, or null.</summary>
    public PixelRect? Current(Settings settings, string monitor, int frameWidth, int frameHeight)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (monitor is null || frameWidth <= 0 || frameHeight <= 0 || Pinned(settings, monitor) is not { } pin)
            return null;
        return HudAnchorMemory.Map(pin.Anchor, pin.FrameWidth, pin.FrameHeight, frameWidth, frameHeight);
    }

    /// <summary>Forgets the session pin of one monitor (edit mode's reset; the saved one is cleared by <see cref="EditMode.Reset"/>).</summary>
    public void Forget(string monitor)
    {
        if (monitor is not null)
            _kept.Remove(monitor);
    }

    /// <summary>Forgets every session pin (debug replay: a new screenshot may be another HUD).</summary>
    public void ForgetAll() => _kept.Clear();

    private FarTagPin? Pinned(Settings settings, string monitor)
    {
        var pin = _save is null ? _kept.GetValueOrDefault(monitor) : settings.FarTagPins?.GetValueOrDefault(monitor);
        return pin is { IsUsable: true } ? pin : null; // a damaged entry counts as none
    }

    private void Store(Settings settings, string monitor, FarTagPin pin)
    {
        if (_save is null)
        {
            _kept[monitor] = pin;
            return;
        }
        settings.FarTagPins ??= new Dictionary<string, FarTagPin>();
        settings.FarTagPins[monitor] = pin;
        try
        {
            _save(settings);
        }
        catch (Exception ex)
        {
            SaveFailed?.Invoke($"Overlay far-tag position not saved ({ex.Message}); it applies until the app closes");
        }
    }
}
