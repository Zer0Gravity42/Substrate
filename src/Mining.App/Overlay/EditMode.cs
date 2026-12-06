using Mining.Core.Config;

namespace Mining.App.Overlay;

/// <summary>
/// The overlay's edit mode (Alt+Shift+E): moves and scales the elements of the layout saved for
/// <see cref="Monitor"/>. Offsets are in reference pixels (a 2160 px high game UI) and stay within
/// +/-<see cref="ElementLayout.MaxOffset"/>; scale stays within
/// <see cref="ElementLayout.MinScale"/>..<see cref="ElementLayout.MaxScale"/>. Every change is applied
/// to the settings object in memory first and then saved; a save that throws is reported through
/// <see cref="SaveFailed"/>, never thrown, and the change stays in memory. Leaving edit mode saves again.
/// UI thread only.
/// </summary>
public sealed class EditMode
{
    private static readonly HashSet<string> Elements =
        [OverlayElements.FarTag, OverlayElements.CloseNotes, OverlayElements.TopLine, OverlayElements.BadgePill];

    private readonly Func<Settings> _get;
    private readonly Action<Settings> _save;
    private string _monitor;

    public EditMode(Func<Settings> get, Action<Settings> save, string monitorKey)
    {
        _get = get ?? throw new ArgumentNullException(nameof(get));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        ArgumentException.ThrowIfNullOrWhiteSpace(monitorKey);
        _monitor = monitorKey;
    }

    /// <summary>Every element name, in drawing order.</summary>
    public static IReadOnlyList<string> AllElements { get; } =
        [OverlayElements.FarTag, OverlayElements.CloseNotes, OverlayElements.TopLine, OverlayElements.BadgePill];

    public bool Active { get; private set; }

    /// <summary>The monitor key whose layout is edited; the overlay updates it when the game changes monitor.</summary>
    public string Monitor
    {
        get => _monitor;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _monitor = value;
        }
    }

    /// <summary>A save failed (the message is for the app window's persistent warning area).</summary>
    public event Action<string>? SaveFailed;

    /// <summary>Edit mode was entered or left.</summary>
    public event Action<bool>? ActiveChanged;

    /// <summary>Enters or leaves edit mode; leaving saves.</summary>
    public void Toggle()
    {
        Active = !Active;
        if (!Active)
            Save();
        ActiveChanged?.Invoke(Active);
    }

    /// <summary>The element's layout on the current monitor (clamped; the default if none is saved).</summary>
    public ElementLayout LayoutOf(string element)
    {
        Check(element);
        return _get().LayoutFor(_monitor, element);
    }

    /// <summary>Adds to the saved offset (reference pixels), clamped to +/-<see cref="ElementLayout.MaxOffset"/> on each axis, and saves.</summary>
    public void Drag(string element, int dxPx, int dyPx)
    {
        var current = LayoutOf(element);
        var x = (int)Math.Clamp((long)current.OffsetX + dxPx, -ElementLayout.MaxOffset, ElementLayout.MaxOffset);
        var y = (int)Math.Clamp((long)current.OffsetY + dyPx, -ElementLayout.MaxOffset, ElementLayout.MaxOffset);
        Store(element, current with { OffsetX = x, OffsetY = y });
    }

    /// <summary>Multiplies the saved scale, clamped to 0.75..3, and saves. A non-finite or non-positive factor does nothing.</summary>
    public void Scale(string element, double factor)
    {
        var current = LayoutOf(element);
        if (!double.IsFinite(factor) || factor <= 0)
            return;
        var scale = current.Scale * factor;
        if (!double.IsFinite(scale))
            return;
        Store(element, current with { Scale = Math.Clamp(scale, ElementLayout.MinScale, ElementLayout.MaxScale) });
    }

    /// <summary>The elements drawn from the scan panel's pin (<see cref="Settings.PanelPins"/>).</summary>
    public static bool IsPanelElement(string element) =>
        element is OverlayElements.CloseNotes or OverlayElements.TopLine or OverlayElements.BadgePill;

    /// <summary>
    /// Back to the default layout (no saved entry) on the current monitor, and saves. It also clears the
    /// element's pin on the current monitor (a panel element: the panel pin; the far tag: the far-tag pin), so
    /// the next read pins it again; returns true when a pin was cleared.
    /// </summary>
    public bool Reset(string element)
    {
        Check(element);
        var s = _get();
        s.Layouts ??= new Dictionary<string, ElementLayout>();
        s.Layouts.Remove(Settings.LayoutKey(_monitor, element));
        var unpinned = IsPanelElement(element)
            ? s.PanelPins is { } pins && pins.Remove(_monitor)
            : s.FarTagPins is { } tags && tags.Remove(_monitor);
        Save();
        return unpinned;
    }

    private void Store(string element, ElementLayout layout)
    {
        var s = _get();
        s.Layouts ??= new Dictionary<string, ElementLayout>();
        s.Layouts[Settings.LayoutKey(_monitor, element)] = layout.Clamped();
        Save();
    }

    private void Save()
    {
        try
        {
            _save(_get());
        }
        catch (Exception ex)
        {
            SaveFailed?.Invoke($"Overlay layout not saved ({ex.Message}); it applies until the app closes");
        }
    }

    private static void Check(string element)
    {
        if (element is null || !Elements.Contains(element))
            throw new ArgumentException($"Unknown overlay element \"{element}\"", nameof(element));
    }
}
