using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;

namespace Mining.Reader.Hud;

/// <summary>
/// Notices a ship change by watching the HUD's top-right label region: the region is shrunk to a
/// 16 x 4 greyscale thumbnail each frame. Two thumbnails differ when at least
/// <see cref="MinChangedCells"/> cells are over <see cref="Threshold"/> grey levels apart; a change is
/// reported only when one new picture persists for <see cref="ConfirmFrames"/> frames (see
/// <see cref="Changed"/>), or at once when the frame size changes.
/// <para>
/// The region is given in reference pixels of a 3840 x 2160 screen and kept at the same distance from
/// the frame's right edge (the HUD hugs the corner), scaled by UI height / 2160, so it works at any
/// resolution and aspect ratio.
/// </para>
/// <para>
/// UNVERIFIED: no fixture shows a stable ship-name label. The 4K fixtures (Argo and Gatac Hyun alike)
/// show a party/channel panel ("ARGO MOLE : ZEROGRAV") top right whose height moves with the
/// objective list above it, and the Argo tag fixtures are 2560 x 1440 crops without that corner.
/// <see cref="DefaultRegion"/> covers that corner panel area; a false change only costs a resample.
/// </para>
/// </summary>
public sealed class ShipChangeDetector
{
    public const int ReferenceWidth = 3840;
    public const int ThumbWidth = 16, ThumbHeight = 4;

    /// <summary>Grey-level difference above which a thumbnail cell counts as changed.</summary>
    public const int Threshold = 24;

    /// <summary>Changed cells needed for a ship change (one cell alone may be a flicker).</summary>
    public const int MinChangedCells = 2;

    /// <summary>
    /// Consecutive frames the same new picture must hold before it counts: 10 reads, about 2 s at the
    /// app's 5 reads a second. A ship change leaves a new label in place for as long as the ship is flown;
    /// sky, stars, a beam or a planet crossing the corner while the camera moves differ from frame to
    /// frame, so they never hold one picture for 2 s. A scene that comes to rest in the corner can still
    /// pass; that costs one resample, and the tracker keeps its colour unless two samples agree.
    /// </summary>
    public const int ConfirmFrames = 10;

    /// <summary>Top-right corner panel of the 4K fixtures (x 3200-3760, y 80-500 on a 3840 x 2160 screen). Unverified.</summary>
    public static readonly PixelRect DefaultRegion = new(3200, 80, 560, 420);

    private const int SamplesPerCell = 8; // per axis: a cell is read on an 8 x 8 grid, never pixel by pixel

    private readonly PixelRect _region;
    private readonly Func<Frame, int>? _uiHeight;
    private byte[]? _last;          // the reference: advances only on a confirmed change
    private byte[]? _candidate;     // the new picture being confirmed
    private int _streak;
    private (int W, int H) _lastSize;
    private bool _started;

    /// <param name="shipLabelRegion">In reference pixels of a 3840 x 2160 screen (right-anchored).</param>
    /// <param name="uiHeight">UI height of a frame; null = the frame's own height.</param>
    public ShipChangeDetector(PixelRect shipLabelRegion, Func<Frame, int>? uiHeight = null)
    {
        if (shipLabelRegion.Width <= 0 || shipLabelRegion.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(shipLabelRegion), shipLabelRegion, "must have a positive size");
        _region = shipLabelRegion;
        _uiHeight = uiHeight;
    }

    /// <summary>The region in this frame's pixels (clipped), or null when it lies off the frame.</summary>
    public PixelRect? RegionIn(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var ui = _uiHeight?.Invoke(f) ?? f.Height;
        if (ui <= 0) return null;
        var s = (double)ui / FrameNormalizer.ReferenceHeight;
        var x0 = (int)Math.Round(f.Width - (ReferenceWidth - _region.X) * s);
        var x1 = (int)Math.Round(f.Width - (ReferenceWidth - _region.X - _region.Width) * s);
        var y0 = (int)Math.Round(_region.Y * s);
        var y1 = (int)Math.Round((_region.Y + _region.Height) * s);
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
        x1 = Math.Min(f.Width, x1); y1 = Math.Min(f.Height, y1);
        if (x1 - x0 < ThumbWidth || y1 - y0 < ThumbHeight) return null;
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>
    /// True once per confirmed change: the region has differed from the reference thumbnail for
    /// <see cref="ConfirmFrames"/> frames in a row, and those frames all agree with one another (the same
    /// new picture, not a scene moving through the corner). Only then does the reference advance. A new
    /// frame size is a change at once (another resolution or crop). The first frame sets the reference.
    /// </summary>
    public bool Changed(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var size = (f.Width, f.Height);
        var thumb = RegionIn(f) is { } r ? Thumbnail(f, r) : null;
        if (!_started || size != _lastSize)
        {
            var changed = _started;
            _started = true;
            _lastSize = size;
            _last = thumb;
            _candidate = null;
            _streak = 0;
            return changed;
        }

        if (!Differs(_last, thumb))
        {
            // Back to the reference (or never left it): any pending change was transient.
            _candidate = null;
            _streak = 0;
            return false;
        }

        // Differs from the reference: count it only while it stays the same new picture.
        if (_streak > 0 && !Differs(_candidate, thumb))
        {
            _streak++;
        }
        else
        {
            _candidate = thumb;
            _streak = 1;
        }
        if (_streak < ConfirmFrames)
            return false;

        _last = _candidate;
        _candidate = null;
        _streak = 0;
        return true;
    }

    private static bool Differs(byte[]? a, byte[]? b)
    {
        if (a is null || b is null) return a is not null || b is not null;
        var cells = 0;
        for (var i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > Threshold) cells++;
        return cells >= MinChangedCells;
    }

    private static byte[] Thumbnail(Frame f, PixelRect r)
    {
        var thumb = new byte[ThumbWidth * ThumbHeight];
        for (var cy = 0; cy < ThumbHeight; cy++)
            for (var cx = 0; cx < ThumbWidth; cx++)
            {
                var x0 = r.X + r.Width * cx / ThumbWidth;
                var x1 = r.X + r.Width * (cx + 1) / ThumbWidth;
                var y0 = r.Y + r.Height * cy / ThumbHeight;
                var y1 = r.Y + r.Height * (cy + 1) / ThumbHeight;
                var nx = Math.Min(SamplesPerCell, x1 - x0);
                var ny = Math.Min(SamplesPerCell, y1 - y0);
                long sum = 0;
                for (var j = 0; j < ny; j++)
                {
                    var y = y0 + (int)((j + 0.5) * (y1 - y0) / ny);
                    for (var i = 0; i < nx; i++)
                    {
                        var x = x0 + (int)((i + 0.5) * (x1 - x0) / nx);
                        var o = (y * f.Width + x) * 4;
                        sum += (f.Bgra[o] + f.Bgra[o + 1] + f.Bgra[o + 2]) / 3;
                    }
                }
                thumb[cy * ThumbWidth + cx] = (byte)(sum / (nx * ny));
            }
        return thumb;
    }
}
