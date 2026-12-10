using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// Where the overlay's single far-scan tag pop-up is drawn: on the ping it is for (<see cref="Pick"/>), this read. A move
/// under <see cref="PanelGeometry.DriftDeadband"/> pixels on every side keeps the last place (the reader's own jitter); a
/// larger one, or another frame size, takes the new place at once. Nothing is saved. UI thread only.
/// </summary>
public sealed class FarTagPlacer
{
    private PixelRect? _last;
    private (int Width, int Height) _frame;

    /// <summary>
    /// The ping the pop-up is drawn for: the first with a drawn tag kind and a real rectangle, or null. A SHIP
    /// group never is: its numbers are ignored and it draws no tag (user, 2026-12-04: other HUD text read as a ship popped a
    /// SHIP tag over the number).
    /// </summary>
    public static PingView? Pick(OverlayState? state) =>
        (state?.Pings ?? []).FirstOrDefault(p => p?.Tag is not null && p.Result is not null && p.Tag.Kind != TagKind.Ship
            && FarTagStyle.For(p.Tag) is not null && p.Result.Bounds is { Width: > 0, Height: > 0 });

    /// <summary>A read ore number (Resource, Target, Complex, ComplexTarget, NoMatch) with its number; never a Salvage marker.</summary>
    public static bool IsNumberRead(PingView ping) =>
        ping?.Result?.Number is not null && ping.Tag?.Kind is TagKind.Resource or TagKind.Target or TagKind.Complex
            or TagKind.ComplexTarget or TagKind.NoMatch;

    /// <summary>The pop-up's rectangle for <paramref name="ping"/> on this frame, or null without a ping.</summary>
    public PixelRect? Place(PingView? ping, int frameWidth, int frameHeight)
    {
        if (ping?.Result is not { Bounds: { Width: > 0, Height: > 0 } bounds })
            return null;
        const int d = PanelGeometry.DriftDeadband;
        if (_last is { } last && _frame == (frameWidth, frameHeight)
            && Math.Abs(bounds.X - last.X) < d && Math.Abs(bounds.Y - last.Y) < d
            && Math.Abs(bounds.Width - last.Width) < d && Math.Abs(bounds.Height - last.Height) < d)
            return last;
        _last = bounds;
        _frame = (frameWidth, frameHeight);
        return bounds;
    }

    /// <summary>Forgets the last place (the overlay hid, or debug replay moved to another screenshot).</summary>
    public void Reset() => _last = null;
}
