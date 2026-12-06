using Mining.Core.Analysis;
using Mining.Core.Health;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>
/// A made-up Active reading that makes the planner draw every element (a far tag, close-up notes,
/// the top line and the CANNOT MINE pill), for edit mode. The far tag and the scan panel sit where the game
/// last drew them this session (<see cref="HudAnchorMemory"/>, mapped to this frame size), so the player
/// places the overlay against the real HUD; an element not seen yet sits where the game usually draws it
/// (fractions of the frame measured on 4K captures; sizes are reference pixels x <c>uiScale</c>).
/// </summary>
public static class SampleOverlayState
{
    // Fallback anchors, as fractions of the frame. The close-up SCAN RESULTS panel (fixtures/screens, ReaderEval
    // panel-dump on the 3840x2160 Hyun captures 044605..045110: panel (2386, 911, 219, 417), difficulty bar at y 1045,
    // ore rows at x 2399, y 1132 and 1150) spans about x 0.62-0.68, y 0.42-0.61 with its centre at (0.65, 0.52); its
    // composition rows start near (0.625, 0.524). The far tag sits just up-left of the crosshair.
    public const double TagX = 0.45;
    public const double TagY = 0.44;
    public const double RowsX = 0.625;
    public const double RowsY = 0.524;

    // The sample's rows, top to bottom; the last row shown is always the inert one.
    private static readonly (string Name, string Text, double Percent, int Quality, double Scu, double Width)[] Ores =
    [
        ("Bexalite", "BEXALITE (RAW)", 20, 850, 2.0, 180),
        ("Iron", "IRON (ORE)", 30, 300, 3.0, 170),
        ("Gold", "GOLD (ORE)", 10, 400, 1.0, 172),
        ("Copper", "COPPER (ORE)", 10, 200, 1.0, 176),
    ];
    private static readonly string?[] Values = ["163k", "1k", "42k", "3k"];
    private const int SampleRows = 3;

    public static OverlayState Create(int frameWidth, int frameHeight, double uiScale, HudAnchorMemory? remembered = null)
    {
        var ui = double.IsFinite(uiScale) && uiScale > 0 ? uiScale : 1.0;
        int Px(double reference) => Math.Max(1, (int)Math.Round(reference * ui));

        var tag = remembered is not null && remembered.TryGetTag(frameWidth, frameHeight, out var seenTag)
            ? seenTag
            : new PixelRect((int)(frameWidth * TagX), (int)(frameHeight * TagY), Px(40), Px(12));
        var ping = new PingView(new PingResult(PingState.Match, tag, 3200, [], "3200"), new TagView(TagKind.Target, "Bexalite"));

        RememberedPanel? seen = remembered is not null && remembered.TryGetPanel(frameWidth, frameHeight, out var p) ? p : null;
        var rects = RowRects(seen?.Rows, frameWidth, frameHeight, ui, Px);
        var (left, top) = (rects[0].X, rects[0].Y);

        var rows = new List<CompositionRow>();
        var scu = new List<ScuRow>();
        var values = new List<string?>();
        for (var i = 0; i < rects.Count; i++)
        {
            var inert = i == rects.Count - 1;
            var ore = Ores[i % Ores.Length];
            rows.Add(inert ? new(50, "INERT MATERIALS", 0, rects[i]) : new(ore.Percent, ore.Text, ore.Quality, rects[i]));
            scu.Add(inert ? new("Inert", true, 50, 0, 5.0, rects[i]) : new(ore.Name, false, ore.Percent, ore.Quality, ore.Scu, rects[i]));
            values.Add(inert ? null : Values[i % Values.Length]);
        }

        var badge = seen?.Badge ?? new PixelRect(left, top - Px(87), Px(80), Px(14));
        var bounds = seen is { Bounds: { Width: > 0, Height: > 0 } b } ? b : new PixelRect(left - Px(13), top - Px(221), Px(220), Px(417));
        var reading = new PanelReading(bounds, 20000, 10, 1, Badge.Impossible, badge, 10, rows, 0.9);
        var summary = new PanelSummary(scu, scu[1]);
        var panel = new PanelView(reading, new PanelValidation(true, null), summary, values);

        return new OverlayState(EngineStatus.Active, "edit mode sample", [ping], panel,
            new HealthSnapshot(1, 0, 1, 1, 0, HealthLevel.Green), []);
    }

    /// <summary>
    /// The remembered rows (at least <see cref="SampleRows"/>, continued downwards at the read pitch), or the
    /// fallback rows right of the crosshair.
    /// </summary>
    private static List<PixelRect> RowRects(IReadOnlyList<PixelRect>? seen, int frameWidth, int frameHeight, double ui, Func<double, int> px)
    {
        if (seen is not { Count: > 0 })
        {
            var left = (int)(frameWidth * RowsX);
            var top = (int)(frameHeight * RowsY);
            return Enumerable.Range(0, SampleRows)
                .Select(i => new PixelRect(left, top + (int)Math.Round(i * 18.5 * ui), px(Ores[i % Ores.Length].Width), px(10)))
                .ToList();
        }

        var rects = seen.ToList();
        var last = rects[^1];
        var pitch = rects.Count >= 2 ? rects[^1].Y - rects[^2].Y : 0;
        if (pitch < 1)
            pitch = Math.Max(last.Height + 1, (int)Math.Round(18.5 * ui));
        while (rects.Count < SampleRows)
        {
            var prev = rects[^1];
            rects.Add(new PixelRect(prev.X, prev.Y + pitch, prev.Width, prev.Height));
        }
        return rects;
    }
}
