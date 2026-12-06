using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel.Shape;

/// <summary>How far the panel has moved since the frame a tracker was cut from, in frame pixels, and how sure the match is.</summary>
public readonly record struct TrackShift(double Dx, double Dy, double Score);

/// <summary>
/// Follows the scan panel between reads, every frame. A full read takes a few tenths of a second, so on its own the
/// overlay's panel group could follow the HUD's sway only a few times a second (owner, 2026-12-04: "it needs to move like on
/// frame, at least 60 FPS"). After each read that found the panel by its label column (<see cref="PanelReading.Anchored"/>),
/// the label column itself - MASS:, RESISTANCE:, INSTABILITY:, which do not change from rock to rock or while mining - is
/// cut out of that read's frame. Each display frame then only a small piece of the screen round it is captured and the cut
/// is matched in it (normalised cross-correlation): a few milliseconds, where a read is hundreds.
/// </summary>
public sealed class PanelTracker
{
    /// <summary>The first pass looks at the piece at 1/Coarse of its size; the second at full size, round the first's find.</summary>
    private const int Coarse = 2;

    /// <summary>A match weaker than this is no match (the panel is gone, or covered).</summary>
    public const double MinScore = 0.6;

    /// <summary>How far (pixels at 2160 lines) the panel may move between two frames and still be found.</summary>
    public const double ReachAt2160 = 36;

    // The label column, in units of the panel (see ShapePanelReader's Box(-6, -32, 245, 305)): from the labels' left edge
    // to before the values, from just above MASS to just under INSTABILITY.
    private const double BoxLeft = -6, BoxTop = -32, BoxWidth = 251;
    private const double CutLeft = -2, CutTop = -3, CutWidth = 100, CutHeight = 66;

    private readonly GreyPlane _template;
    private readonly GreyPlane _coarse; // the cut at half size, for the first pass
    private readonly int _frameWidth, _frameHeight, _reach;

    private PanelTracker(GreyPlane template, PixelRect cut, int frameWidth, int frameHeight, int reach)
    {
        _template = template;
        _coarse = template.Shrink(Coarse);
        Cut = cut;
        _frameWidth = frameWidth;
        _frameHeight = frameHeight;
        _reach = reach;
    }

    /// <summary>Where the cut was taken, in the frame's pixels.</summary>
    public PixelRect Cut { get; }

    /// <summary>The panel's ink: the brightest channel follows the labels on any HUD colour and any backdrop.</summary>
    public static PanelInk Ink => PanelInk.Brightest;

    /// <summary>A tracker for the panel whose bounds a reading gave on <paramref name="frame"/>, or null when it does not fit.</summary>
    public static PanelTracker? From(Frame frame, PixelRect panelBounds)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (panelBounds.Width <= 0 || panelBounds.Height <= 0) return null;
        var unit = panelBounds.Width / BoxWidth;
        var ax = panelBounds.X - BoxLeft * unit;
        var ay = panelBounds.Y - BoxTop * unit;
        var cut = new PixelRect((int)Math.Round(ax + CutLeft * unit), (int)Math.Round(ay + CutTop * unit),
            (int)Math.Round(CutWidth * unit), (int)Math.Round(CutHeight * unit));
        if (cut.Width < 16 || cut.Height < 16 || cut.X < 0 || cut.Y < 0 || cut.X + cut.Width > frame.Width || cut.Y + cut.Height > frame.Height)
            return null;
        var template = GreyPlane.FromFrame(frame, Ink, cut.X, cut.Y, cut.Width, cut.Height);
        var reach = Math.Max(8, (int)Math.Round(ReachAt2160 * frame.Height / 2160.0));
        return new PanelTracker(template, cut, frame.Width, frame.Height, reach);
    }

    /// <summary>
    /// The piece of the screen (frame pixels) to capture next: the cut where it was last found, with room round it to move,
    /// kept inside the frame.
    /// </summary>
    public PixelRect SearchRect(TrackShift? last = null)
    {
        var dx = (int)Math.Round(last?.Dx ?? 0);
        var dy = (int)Math.Round(last?.Dy ?? 0);
        var x0 = Math.Clamp(Cut.X + dx - _reach, 0, _frameWidth);
        var y0 = Math.Clamp(Cut.Y + dy - _reach, 0, _frameHeight);
        var x1 = Math.Clamp(Cut.X + dx + Cut.Width + _reach, 0, _frameWidth);
        var y1 = Math.Clamp(Cut.Y + dy + Cut.Height + _reach, 0, _frameHeight);
        return new PixelRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>
    /// Finds the cut in <paramref name="piece"/>, a capture of <paramref name="at"/> (frame pixels): how far it has moved
    /// since the read, or null when nothing there matches well enough.
    /// </summary>
    public TrackShift? Track(Frame piece, PixelRect at)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (piece.Width < _template.Width || piece.Height < _template.Height) return null;
        var plane = GreyPlane.FromFrame(piece, Ink, 0, 0, piece.Width, piece.Height);
        // Coarse to fine: the half-size cut over the half-size piece (a quarter of the places, each a quarter of the work),
        // then the full-size cut within a pixel or two of that find.
        if (Ncc.Peak(plane.Shrink(Coarse), _coarse, 0, 0, piece.Width / Coarse, piece.Height / Coarse) is not { } rough) return null;
        var fx = Math.Max(0, (int)Math.Round(rough.X * Coarse) - Coarse - 1);
        var fy = Math.Max(0, (int)Math.Round(rough.Y * Coarse) - Coarse - 1);
        var span = 2 * (Coarse + 1) + 1;
        var fw = Math.Min(piece.Width - fx, _template.Width + span);
        var fh = Math.Min(piece.Height - fy, _template.Height + span);
        if (Ncc.Peak(plane, _template, fx, fy, fw, fh) is not { } peak || peak.Score < MinScore) return null;
        return new TrackShift(at.X + peak.X - Cut.X, at.Y + peak.Y - Cut.Y, peak.Score);
    }
}
