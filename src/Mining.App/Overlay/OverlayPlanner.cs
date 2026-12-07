using System.Globalization;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>One thing to draw; every rectangle is in frame pixels, already clamped to the frame.</summary>
public abstract record OverlayItem;

/// <summary>A far-scan tag above <paramref name="Anchor"/> (the game's tag, or a ship group's bounds). Raw is the read text when asked for.</summary>
public sealed record FarTagItem(PixelRect Anchor, FarTagStyle Style, string? Raw) : OverlayItem;

/// <summary>
/// The SCU note of one composition row. Anchor spans the row's height and ends at the game's number
/// column, so the note goes just right of it. Value is null for Inert, when prices are off, or unknown.
/// </summary>
public sealed record NoteItem(PixelRect Anchor, string Scu, string? Value, bool Inert, bool Hit) : OverlayItem;

/// <summary>The gold wash around a row's quality figure (at or over its threshold).</summary>
public sealed record QualityHighlightItem(PixelRect Rect) : OverlayItem;

/// <summary>
/// "TOP: ORE  n SCU  QUALITY q" under the composition rows (Anchor = the rows' union). Hud is the opaque ship
/// HUD colour of its rule: the sampled colour the far tags use, or the default.
/// </summary>
public sealed record TopLineItem(PixelRect Anchor, string Ore, string Scu, string Quality, System.Windows.Media.Color Hud) : OverlayItem;

/// <summary>
/// The pill under the game's badge: CANNOT MINE, or the CAN / NEEDS MULTIPLE LASER / CANNOT / UNSURE BREAK verdict from the saved rig
/// against this rock (Text and Level as the verdict says them; Level "Multi" is the orange NEEDS MULTIPLE LASER).
/// Hold, when the rig can break the rock, is the throttle that holds the break, e.g. "STABLE AT 63 % (EST.)".
/// </summary>
public sealed record BreakPillItem(PixelRect Anchor, string Text, string Level, string? Hold = null) : OverlayItem;

/// <summary>
/// One grey pill beside a panel the overlay does not annotate (Anchor = <see cref="PanelReading.Bounds"/>):
/// <see cref="OverlayPlanner.CantReadText"/> for an unclear panel, <see cref="OverlayPlanner.ReadingText"/>
/// while a valid read waits for a second, agreeing one.
/// </summary>
public sealed record PanelNoteItem(PixelRect Anchor, string Text) : OverlayItem;

/// <summary>
/// Decides what the overlay draws for one reading: nothing unless the status is Active; one far-tag pop-up,
/// for the first ping with a tag (<see cref="FarTagPinner.Pick"/>: nearest the centre; none for
/// <see cref="Mining.Core.Overlay.TagKind.None"/>; a grey "Reading…" for a tag found but not read yet), drawn
/// at its pin once a read number set one (<see cref="FarTagPinner"/>), never where the game's tag is this read;
/// panel notes, the quality highlight, the top line and the badge pill only for a valid panel
/// (<see cref="PanelView.Summary"/> set); and for a panel that is unclear or pending, one grey
/// <see cref="PanelNoteItem"/> instead, so the overlay is never silent when a panel is on screen. The panel
/// group is placed from a <see cref="PanelPin"/> (see <see cref="PanelPinner"/>), never from where this read
/// measured it. Only text and colour come from the read. With an <see cref="AnchorStabilizer"/> a read far-tag
/// value is held steady while its number stays on screen (it does not alternate with "Reading…" or nothing),
/// and a tag or panel group a read missed is drawn as before for a moment. Pure apart from that stabiliser's
/// memory, so it is tested without a window.
/// </summary>
public static class OverlayPlanner
{
    public const string CantReadText = "Can't read clearly";
    public const string ReadingText = "Reading…";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // The quality highlight is drawn round the row's last figures (the right-aligned quality column).
    // The game's digits advance about 0.75 cap heights; the wash reaches half a cap height past them.
    private const double DigitAdvance = 0.75;
    private const double HighlightPad = 0.55;
    private const double HighlightHeight = 1.9;

    /// <param name="hud">The ship HUD colour (opaque) for resource tags and the top line's rule; null = the default.</param>
    /// <param name="stabilizer">
    /// When given (the overlay window keeps one), a read far-tag value is held steady and the far tag or panel
    /// group a read missed is drawn as before for a moment (see <see cref="AnchorStabilizer"/>); an inactive
    /// state resets it. Null = drawn as read, nothing held (tests, the edit-mode sample).
    /// </param>
    /// <param name="pin">
    /// Where the panel group goes, already mapped to this frame size (<see cref="PanelPinner"/>). A part it
    /// lacks (no pin, a session pin without rows, no badge yet) is taken from this read.
    /// </param>
    /// <param name="tagPin">
    /// Where the far-tag pop-up goes, already mapped to this frame size (<see cref="FarTagPinner"/>); null =
    /// the game tag's own rectangle (tests, an edit-mode sample before any pin).
    /// </param>
    public static IReadOnlyList<OverlayItem> Plan(OverlayState state, Settings settings, int frameWidth, int frameHeight,
        System.Windows.Media.Color? hud = null, AnchorStabilizer? stabilizer = null, PanelPin? pin = null, PixelRect? tagPin = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        var items = new List<OverlayItem>();
        if (state.Status != EngineStatus.Active || frameWidth <= 0 || frameHeight <= 0)
        {
            stabilizer?.Reset(); // nothing is held over an inactive overlay
            return items;
        }

        stabilizer?.BeginTick(frameWidth, frameHeight);
        PixelRect? Clamp(PixelRect r) => OverlayMath.ClampToFrame(r, frameWidth, frameHeight);

        // One pop-up: the first ping with a drawn tag (nearest the centre), at the pin; its look comes from this read
        // (or, with a stabiliser, from the read value it holds steady while its number stays on screen).
        var ping = FarTagPinner.Pick(state);
        FarTagItem? tag = null;
        if (ping is not null && FarTagStyle.For(ping.Tag, hud, settings.ShowRarityColour) is { } style && Clamp(tagPin ?? ping.Result.Bounds) is { } anchor)
        {
            var raw = settings.ShowRawRead && ping.Tag.Kind != Core.Overlay.TagKind.Ship ? ping.Result.Raw : null;
            tag = new FarTagItem(anchor, style, string.IsNullOrWhiteSpace(raw) ? null : raw);
        }
        if (stabilizer is not null)
            items.AddRange(stabilizer.HoldTag(ping, tag));
        else if (tag is not null)
            items.Add(tag);

        var panelItems = new List<OverlayItem>();
        if (state.Panel is { } view && Geometry(view, pin) is { } at)
        {
            if (view.Summary is { } summary)
                PlanPanel(view, summary, at, settings, Clamp, panelItems, hud ?? OverlayPalette.DefaultHud);
            else if (Clamp(at.Bounds) is { } bounds)
                panelItems.Add(new PanelNoteItem(bounds, view.Pending ? ReadingText : CantReadText));
        }
        items.AddRange(stabilizer?.HoldPanel(panelItems) ?? panelItems);
        return items;
    }

    /// <summary>The pin, with any part it lacks taken from this read; null when neither has the panel bounds.</summary>
    private static PanelPin? Geometry(PanelView view, PanelPin? pin)
    {
        if (pin is { FirstRow: not null, Badge: not null })
            return pin;
        var read = PanelPinner.From(view);
        if (pin is null || read is null)
            return pin ?? read;
        return pin.FirstRow is null
            ? pin with { FirstRow = read.FirstRow, RowPitch = read.RowPitch, Badge = pin.Badge ?? read.Badge }
            : pin with { Badge = read.Badge };
    }

    private static void PlanPanel(PanelView panel, Core.Analysis.PanelSummary summary, PanelPin at, Settings settings,
        Func<PixelRect, PixelRect?> clamp, List<OverlayItem> items, System.Windows.Media.Color hud)
    {
        var rows = new List<(Core.Analysis.ScuRow Row, PixelRect Bounds, int Index)>();
        for (var i = 0; i < summary.Rows.Count; i++)
        {
            if (RowAt(panel, summary.Rows[i], i, at) is { } r && clamp(r) is { } b)
                rows.Add((summary.Rows[i], b, i));
        }

        if (rows.Count > 0)
        {
            var left = rows.Min(r => r.Bounds.X);
            var top = rows.Min(r => r.Bounds.Y);
            var right = rows.Max(r => r.Bounds.X + r.Bounds.Width);
            var bottom = rows.Max(r => r.Bounds.Y + r.Bounds.Height);

            foreach (var (row, b, i) in rows)
            {
                var hit = !row.IsInert && row.Quality >= settings.QualityThresholdFor(row.OreName);
                string? value = null;
                // "≈ 163K AUEC", or with a player-market figure "≈ 163K · ≈ MARKET 2.1M AUEC" (MarketOnly: "≈ MARKET 2.1M AUEC").
                if (!row.IsInert && settings.ShowSellValue && panel.ValueText(i) is { Length: > 0 } v)
                    value = $"{v.ToUpperInvariant()} AUEC";
                items.Add(new NoteItem(new PixelRect(b.X, b.Y, right - b.X, b.Height), Scu(row.Scu), value, row.IsInert, hit));
                if (hit && settings.ShowQualityRing && clamp(HighlightRect(b, row.Quality)) is { } h)
                    items.Add(new QualityHighlightItem(h));
            }

            if (settings.ShowTopLine && summary.Top is { } best)
            {
                items.Add(new TopLineItem(new PixelRect(left, top, right - left, bottom - top), best.OreName.ToUpperInvariant(),
                    $"{Scu(best.Scu)} SCU", $"QUALITY {best.Quality.ToString(Inv)}", hud));
            }
        }

        // One pill under the game's badge: CANNOT MINE where the game reads the rock Impossible; else the break verdict from the
        // saved rig against this rock's mass and resistance (valid panels only).
        if (settings.ShowBreakPill && at.Badge is { } breakBadge && clamp(breakBadge) is { } breakAnchor)
        {
            if (panel.Reading.Badge == Badge.Impossible)
                items.Add(new BreakPillItem(breakAnchor, BreakWording.CannotMine, "Bad"));
            else if (panel.Summary is not null && RockRig.Plan(panel.Reading, settings, GearCatalog.Default) is { } plan)
                items.Add(PillFor(breakAnchor, plan, RockRig.AdviseGadget(panel.Reading, settings, GearCatalog.Default),
                    RockRig.SeatLabels(settings, GearCatalog.Default)));
        }
    }

    /// <summary>
    /// Where row <paramref name="index"/>'s note goes, where the group is drawn: its slot on the pin's grid (rows an even step apart),
    /// moved to the height this read found the row at, relative to the read's panel, when the read found the panel by its label
    /// column and the row stands off its slot by more than a pixel but less than half a step (more is another row). A pixel either
    /// way is the read's own jitter and keeps the slot, so the notes stay still from read to read.
    /// </summary>
    internal static PixelRect? RowAt(PanelView panel, Core.Analysis.ScuRow row, int index, PanelPin at)
    {
        if (at.Row(index) is not { } slot)
            return null;
        var read = panel.Reading.Bounds;
        if (!panel.Reading.Anchored || panel.Pending || read.Width <= 0 || read.Height <= 0 || row.Bounds.Width <= 0 || row.Bounds.Height <= 0)
            return slot;
        var middle = row.Bounds.Y + row.Bounds.Height / 2.0 - read.Y + at.Bounds.Y;
        var off = middle - (slot.Y + slot.Height / 2.0);
        if (Math.Abs(off) <= RowJitter || Math.Abs(off) >= Math.Max(RowJitter + 1, at.RowPitch / 2.0))
            return slot;
        return slot with { Y = (int)Math.Round(middle - slot.Height / 2.0) };
    }

    /// <summary>How far (frame pixels) a read's row may stand off its slot and still be taken as on it.</summary>
    internal const double RowJitter = 1.5;

    /// <summary>
    /// The break pill, with the gadget advice when no gadget is applied: a rock the heads cannot hold but a gadget brings into reach
    /// says which ("NEEDS SABIR", amber, with the hold it gives); one they hold near full power names the gadget that leaves room
    /// ("SABIR ADVISED") over the hold. Optional gadgets stay on the Scan page.
    /// </summary>
    internal static BreakPillItem PillFor(PixelRect anchor, BreakPlan plan, GadgetAdvice? advice, IReadOnlyList<string> labels)
    {
        if (advice is { Need: GadgetNeed.Required, HoldWith: { } with } && GadgetWording.Pill(advice) is { } needs)
            return new BreakPillItem(anchor, needs, "Unsure", $"STABLE AT {Math.Min(100, Math.Ceiling(with)).ToString("0", Inv)} % WITH IT (EST.)");
        var hold = HoldText(plan);
        if (advice is { Need: GadgetNeed.Recommended } && GadgetWording.Pill(advice) is { } advised)
            hold = hold is null ? advised : $"{advised} · {hold}";
        return new BreakPillItem(anchor, BreakWording.Pill(plan, labels), BreakLevel(plan), hold);
    }

    private static string Scu(double scu) => scu.ToString("0.00", Inv);

    /// <summary>
    /// "STABLE AT 63 % (EST.)": the laser intensity that holds the break, when the rig can break the rock and holding it is possible.
    /// When only the active modules make the break, the line says so first.
    /// </summary>
    private static string? HoldText(BreakPlan plan) =>
        plan.Result.Verdict == BreakVerdict.Yes && plan.Result.HoldPercent is { } hold
            ? (plan.NeedsActive ? "NEEDS ACTIVE MODULE · " : "") + $"STABLE AT {Math.Min(100, Math.Ceiling(hold)).ToString("0", Inv)} % (EST.)"
            : null;

    private static string BreakLevel(BreakPlan plan) => BreakWording.NeedsMultiple(plan) ? "Multi" : plan.Result.Verdict switch
    {
        BreakVerdict.Yes => "Good",
        BreakVerdict.No => "Bad",
        _ => "Unsure",
    };

    /// <summary>Round the quality figure at the right end of the row.</summary>
    private static PixelRect HighlightRect(PixelRect row, int quality)
    {
        var cap = Math.Max(1, row.Height);
        var digits = Math.Max(1, quality.ToString(Inv).Length);
        var figure = digits * DigitAdvance * cap;
        var pad = HighlightPad * cap;
        var width = figure + 2 * pad;
        var height = HighlightHeight * cap;
        var right = row.X + row.Width;
        var x = right + pad - width;
        var y = row.Y + cap / 2.0 - height / 2;
        return new PixelRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(width), (int)Math.Round(height));
    }
}
