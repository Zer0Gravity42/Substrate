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
    /// <summary>Reads in a row a smaller box takes before the pop-up shrinks to it.</summary>
    public const int ShrinkAfter = 5;

    private PixelRect? _last;
    private (int Width, int Height) _frame;
    private int _smaller; // reads in a row whose box came back smaller than the one drawn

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

    /// <summary>
    /// The pop-up's rectangle for <paramref name="ping"/> on this frame, or null without a ping. Its size (which sets the
    /// pop-up's) grows with the ping's box at once, but shrinks only when the box has come back smaller for
    /// <see cref="ShrinkAfter"/> reads in a row: the reader's box for one ping varies in height from read to read. The held size
    /// is centred on the box, so it still follows the ping. A ping far from the last one takes its own box at once.
    /// </summary>
    public PixelRect? Place(PingView? ping, int frameWidth, int frameHeight)
    {
        if (ping?.Result is not { Bounds: { Width: > 0, Height: > 0 } bounds })
            return null;
        if (_last is not { } last || _frame != (frameWidth, frameHeight) || !ReadConfirmer.Near(last, bounds))
            return Take(bounds, frameWidth, frameHeight);

        const int d = PanelGeometry.DriftDeadband;
        int width, height;
        if (bounds.Height >= last.Height + d)
            (width, height, _smaller) = (bounds.Width, bounds.Height, 0);
        else if (bounds.Height <= last.Height - d && ++_smaller < ShrinkAfter)
            (width, height) = (last.Width, last.Height);
        else
        {
            // About the same height, or the ShrinkAfter-th smaller read in a row, which is taken.
            var shrink = bounds.Height <= last.Height - d;
            _smaller = 0;
            height = shrink ? bounds.Height : last.Height;
            width = shrink || Math.Abs(bounds.Width - last.Width) >= d ? bounds.Width : last.Width;
        }

        var placed = new PixelRect(bounds.X + bounds.Width / 2 - width / 2, bounds.Y + bounds.Height / 2 - height / 2, width, height);
        if (placed.Width == last.Width && placed.Height == last.Height && Math.Abs(placed.X - last.X) < d && Math.Abs(placed.Y - last.Y) < d)
            return last;
        _last = placed;
        return placed;
    }

    private PixelRect Take(PixelRect bounds, int frameWidth, int frameHeight)
    {
        _smaller = 0;
        _last = bounds;
        _frame = (frameWidth, frameHeight);
        return bounds;
    }

    /// <summary>Forgets the last place (the overlay hid, or debug replay moved to another screenshot).</summary>
    public void Reset()
    {
        _last = null;
        _smaller = 0;
    }
}
