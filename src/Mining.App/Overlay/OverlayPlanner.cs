using System.Globalization;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>One thing to draw; every rectangle is in frame pixels, already clamped to the frame.</summary>
public abstract record OverlayItem;

/// <summary>A far-scan tag above <paramref name="Anchor"/> (the game's tag, or a ship group's bounds). Raw is the read text when asked for.</summary>
public sealed record FarTagItem(PixelRect Anchor, FarTagStyle Style, string? Raw, double TextHeight = 0) : OverlayItem;

/// <summary>
/// The SCU note of one composition row. Anchor spans the row's height and ends at the game's number
/// column, so the note goes just right of it. Value is null for Inert, when prices are off, or unknown.
/// </summary>
public sealed record NoteItem(PixelRect Anchor, string Scu, string? Value, bool Inert, bool Hit, double TextHeight = 0) : OverlayItem;

/// <summary>
/// "TOP: ORE  n SCU  QUALITY q" under the composition rows (Anchor = the rows' union). Hud is the opaque ship
/// HUD colour of its rule: the sampled colour the far tags use, or the default.
/// </summary>
public sealed record TopLineItem(PixelRect Anchor, string Ore, string Scu, string Quality, System.Windows.Media.Color Hud, double TextHeight = 0) : OverlayItem;

/// <summary>
/// The pill under the game's badge: CANNOT MINE, or the CAN / NEEDS MULTIPLE LASER / CANNOT / UNSURE BREAK verdict from the saved rig
/// against this rock (Text and Level as the verdict says them; Level "Multi" is the orange NEEDS MULTIPLE LASER).
/// Hold, when the rig can break the rock, is the throttle that holds the break, e.g. "STABLE AT 63 % (EST.)".
/// </summary>
public sealed record BreakPillItem(PixelRect Anchor, string Text, string Level, string? Hold = null, double TextHeight = 0) : OverlayItem;

/// <summary>
/// One grey pill beside a panel the overlay does not annotate (Anchor = <see cref="PanelReading.Bounds"/>):
/// <see cref="OverlayPlanner.CantReadText"/> for an unclear panel, <see cref="OverlayPlanner.ReadingText"/>
/// while a valid read waits for a second, agreeing one.
/// </summary>
public sealed record PanelNoteItem(PixelRect Anchor, string Text, double TextHeight = 0) : OverlayItem;

/// <summary>
/// Decides what the overlay draws for one reading: nothing unless the status is Active; one far-tag pop-up,
/// for the first ping with a tag (<see cref="FarTagPlacer.Pick"/>: nearest the centre; none for
/// <see cref="Mining.Core.Overlay.TagKind.None"/>; a grey "Reading…" for a tag found but not read yet), drawn
/// on that ping (<see cref="FarTagPlacer"/>);
/// panel notes, the top line and the badge pill only for a valid panel
/// (<see cref="PanelView.Summary"/> set); and for a panel that is unclear or pending, one grey
/// <see cref="PanelNoteItem"/> instead, so the overlay is never silent when a panel is on screen. The panel
/// group is placed on this read's panel (<see cref="PanelGeometry"/>), in any ship and seat. With an <see cref="AnchorStabilizer"/> a read far-tag
/// value is held steady while its number stays on screen (it does not alternate with "Reading…" or nothing),
/// and a tag or panel group a read missed is drawn as before for a moment. Pure apart from that stabiliser's
/// memory, so it is tested without a window.
/// </summary>
public static class OverlayPlanner
{
    public const string CantReadText = "Can't read clearly";
    public const string ReadingText = "Reading…";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="hud">The ship HUD colour (opaque) for resource tags and the top line's rule; null = the default.</param>
    /// <param name="stabilizer">
    /// When given (the overlay window keeps one), a read far-tag value is held steady and the far tag or panel
    /// group a read missed is drawn as before for a moment (see <see cref="AnchorStabilizer"/>); an inactive
    /// state resets it. Null = drawn as read, nothing held (tests).
    /// </param>
    /// <param name="geometry">
    /// Where the panel group goes this read (<see cref="PanelGeometry.Update"/>); null = measured from this read alone
    /// (<see cref="PanelGeometry.Measure"/>).
    /// </param>
    /// <param name="tagAt">Where the far-tag pop-up goes (<see cref="FarTagPlacer.Place"/>); null = the ping's own rectangle.</param>
    public static IReadOnlyList<OverlayItem> Plan(OverlayState state, Settings settings, int frameWidth, int frameHeight,
        System.Windows.Media.Color? hud = null, AnchorStabilizer? stabilizer = null, PanelPin? geometry = null, PixelRect? tagAt = null)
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
        stabilizer?.NoteTags(state.Pings.Where(p => p?.Result is not null).Select(p => p.Result.Bounds).ToList());
        PixelRect? Clamp(PixelRect r) => OverlayMath.ClampToFrame(r, frameWidth, frameHeight);

        // One pop-up: the first ping with a drawn tag (nearest the centre), on it; its look comes from this read
        // (or, with a stabiliser, from the read value it holds steady while its number stays on screen).
        var ping = FarTagPlacer.Pick(state);
        FarTagItem? tag = null;
        if (ping is not null && FarTagStyle.For(ping.Tag, hud, settings.ShowRarityColour) is { } style && Clamp(tagAt ?? ping.Result.Bounds) is { } anchor)
        {
            var raw = settings.ShowRawRead && ping.Tag.Kind != Core.Overlay.TagKind.Ship ? ping.Result.Raw : null;
            tag = new FarTagItem(anchor, style, string.IsNullOrWhiteSpace(raw) ? null : raw, anchor.Height);
        }
        if (stabilizer is not null)
            items.AddRange(stabilizer.HoldTag(ping, tag));
        else if (tag is not null)
            items.Add(tag);

        var panelItems = new List<OverlayItem>();
        if (state.Panel is { } view && (geometry ?? PanelGeometry.Measure(view)) is { } at)
        {
            if (view.Summary is { } summary)
                PlanPanel(view, summary, at, settings, Clamp, panelItems, hud ?? OverlayPalette.DefaultHud);
            else if (Clamp(at.Bounds) is { } bounds)
                panelItems.Add(new PanelNoteItem(bounds, view.Pending ? ReadingText : CantReadText, TextHeight(at)));
        }
        items.AddRange(stabilizer?.HoldPanel(panelItems) ?? panelItems);
        return items;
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
                items.Add(new NoteItem(new PixelRect(b.X, b.Y, right - b.X, b.Height), Scu(row.Scu), value, row.IsInert, hit, TextHeight(at)));
            }

            if (settings.ShowTopLine && summary.Top is { } best)
            {
                items.Add(new TopLineItem(new PixelRect(left, top, right - left, bottom - top), best.OreName.ToUpperInvariant(),
                    $"{Scu(best.Scu)} SCU", $"QUALITY {best.Quality.ToString(Inv)}", hud, TextHeight(at)));
            }
        }

        // One pill under the game's badge: the break verdict from the saved rig against this rock's mass and resistance (valid
        // panels only). The game's own badge is never consulted: whether a rock breaks is the maths, not the badge.
        if (settings.ShowBreakPill && at.Badge is { } breakBadge && clamp(breakBadge) is { } breakAnchor)
        {
            if (panel.Summary is not null && RockRig.Plan(panel.Reading, settings, GearCatalog.Default) is { } plan)
                items.Add(PillFor(breakAnchor, plan, RockRig.AdviseGadget(panel.Reading, settings, GearCatalog.Default),
                    RockRig.SeatLabels(settings, GearCatalog.Default)) with { TextHeight = TextHeight(at) });
        }
    }

    /// <summary>
    /// Where row <paramref name="index"/>'s note goes, where the group is drawn: its slot on the group's grid (rows an even step apart),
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

    /// <summary>The height of the game's row text the panel group is drawn from (frame pixels), 0 when no row is known.</summary>
    private static double TextHeight(PanelPin at) => at.FirstRow?.Height ?? 0;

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
        if (advice is { Need: GadgetNeed.Recommended or GadgetNeed.Settles } && GadgetWording.Pill(advice) is { } advised)
            hold = hold is null ? advised : $"{advised} · {hold}";
        return new BreakPillItem(anchor, BreakWording.Pill(plan, labels), BreakLevel(plan), hold);
    }

    private static string Scu(double scu) => scu.ToString("0.00", Inv);

    /// <summary>
    /// "STABLE AT 63 % (EST.)": the laser intensity that holds the break, when the rig can break the rock and holding it is possible.
    /// It goes on with how far off the break still holds at full power ("· HOLDS TO 26 M"). A rock that needs less than the laser's
    /// lowest throttle says where to back off to instead. When only the active modules make the break, the line says so first.
    /// </summary>
    private static string? HoldText(BreakPlan plan)
    {
        if (plan.Result.Verdict != BreakVerdict.Yes || plan.Result.HoldPercent is not { } hold)
            return null;
        var text = plan.BackOff switch
        {
            { Metres: { } m } b => $"BACK OFF TO {Math.Round(m).ToString("0", Inv)} M · STABLE AT {b.ThrottlePct.ToString("0", Inv)} %",
            { } b => $"TOO STRONG EVEN AT ITS {Math.Round(b.FloorPct).ToString("0", Inv)} % MINIMUM",
            _ => $"STABLE AT {Math.Min(100, Math.Ceiling(hold)).ToString("0", Inv)} %"
                + (plan.HoldsTo is { } to ? $" · HOLDS TO {Math.Floor(to).ToString("0", Inv)} M" : ""),
        };
        return (plan.NeedsActive ? "NEEDS ACTIVE MODULE · " : "") + text + " (EST.)";
    }

    private static string BreakLevel(BreakPlan plan) => BreakWording.NeedsMultiple(plan) || BreakWording.NeedsGadget(plan) ? "Multi" : plan.Result.Verdict switch
    {
        BreakVerdict.Yes => "Good",
        BreakVerdict.No => "Bad",
        _ => "Unsure",
    };
}
