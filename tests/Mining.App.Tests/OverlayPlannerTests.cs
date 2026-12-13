using System.Windows.Media;
using Mining.App.Overlay;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class OverlayPlannerTests
{
    private const int W = 3840, H = 2160;

    private static PingView Ping(TagKind kind, string text, PixelRect? bounds = null, string? raw = "3200") =>
        new(new PingResult(PingState.Match, bounds ?? new PixelRect(1000, 400, 40, 12), 3200, [], raw), new TagView(kind, text));

    private static PanelView Panel(bool valid, Badge badge = Badge.Unknown, params string?[] values)
    {
        var rows = new List<CompositionRow>
        {
            new(20, "BEXALITE (RAW)", 850, new PixelRect(2400, 1100, 180, 10)),
            new(30, "IRON (ORE)", 300, new PixelRect(2400, 1120, 170, 10)),
            new(50, "INERT MATERIALS", 0, new PixelRect(2400, 1140, 182, 10)),
        };
        var reading = new PanelReading(new PixelRect(2380, 900, 400, 300), 20000, 10, 1, badge, new PixelRect(2400, 1000, 80, 14),
            valid ? 10 : null, valid ? rows : [], 0.9);
        PanelSummary? summary = valid
            ? new PanelSummary(
                [
                    new ScuRow("Bexalite", false, 20, 850, 2.0, rows[0].Bounds),
                    new ScuRow("Iron", false, 30, 300, 3.0, rows[1].Bounds),
                    new ScuRow("Inert", true, 50, 0, 5.0, rows[2].Bounds),
                ],
                new ScuRow("Iron", false, 30, 300, 3.0, rows[1].Bounds))
            : null;
        var rowValues = values.Length > 0 ? values : new string?[] { "163k", "1k", null };
        return new PanelView(reading, new PanelValidation(valid, valid ? null : "unclear"), summary, valid ? rowValues : []);
    }

    internal static OverlayState State(EngineStatus status = EngineStatus.Active, IReadOnlyList<PingView>? pings = null, PanelView? panel = null) =>
        Make.State(status, pings: pings, panel: panel);

    [Theory]
    [InlineData(EngineStatus.GameNotFocused)]
    [InlineData(EngineStatus.CannotCapture)]
    [InlineData(EngineStatus.ReaderError)]
    [InlineData(EngineStatus.ResolutionTooLow)]
    public void Nothing_is_drawn_unless_the_status_is_active(EngineStatus status)
    {
        var plan = OverlayPlanner.Plan(State(status, [Ping(TagKind.Resource, "Iron")], Panel(true)), new Settings(), W, H);

        Assert.Empty(plan);
    }

    [Fact]
    public void None_tags_draw_nothing_and_other_tags_draw_a_far_tag_on_their_bounds()
    {
        var plan = OverlayPlanner.Plan(State(pings: [Ping(TagKind.None, ""), Ping(TagKind.Resource, "Iron")]), new Settings(), W, H);

        var tag = Assert.IsType<FarTagItem>(Assert.Single(plan));
        Assert.Equal(new PixelRect(1000, 400, 40, 12), tag.Anchor);
        Assert.Equal("Iron", tag.Style.Text);
    }

    [Fact]
    public void An_ore_tag_has_the_ore_icon_and_takes_the_ores_rarity_colour_unless_that_is_off()
    {
        var plain = FarTagStyle.For(new TagView(TagKind.Resource, "Quantainium"))!;
        Assert.True(plain.OreIcon);
        Assert.Equal(FarTagStyle.For(new TagView(TagKind.Resource, "Iron"))!.Icon, plain.Icon); // off: the HUD's own icon colour

        var legendary = FarTagStyle.For(new TagView(TagKind.Resource, "Quantainium"), null, rarityColour: true)!;
        var common = FarTagStyle.For(new TagView(TagKind.Target, "Iron"), null, rarityColour: true)!;
        Assert.Equal(OverlayPalette.Rarity(Mining.Core.Ores.Rarity.Legendary), legendary.Icon);
        Assert.Equal(OverlayPalette.Rarity(Mining.Core.Ores.Rarity.Common), common.Icon);
        Assert.NotEqual(legendary.Icon, common.Icon);

        // A complex tag names no ore: it keeps its plain icon colour. Grey tags keep the pentagon.
        Assert.Equal(FarTagStyle.For(new TagView(TagKind.Complex, "Complex"))!.Icon, FarTagStyle.For(new TagView(TagKind.Complex, "Complex"), null, true)!.Icon);
        Assert.False(FarTagStyle.For(new TagView(TagKind.Ship, "Ship"), null, true)!.OreIcon);
        Assert.True(new Settings().ShowRarityColour);
    }

    [Fact]
    public void The_planner_colours_the_tag_by_rarity_only_when_the_setting_is_on()
    {
        var on = Assert.IsType<FarTagItem>(Assert.Single(OverlayPlanner.Plan(State(pings: [Ping(TagKind.Resource, "Quantainium")]), new Settings(), W, H)));
        Assert.Equal(OverlayPalette.Rarity(Mining.Core.Ores.Rarity.Legendary), on.Style.Icon);
        var off = Assert.IsType<FarTagItem>(Assert.Single(OverlayPlanner.Plan(State(pings: [Ping(TagKind.Resource, "Quantainium")]), new Settings { ShowRarityColour = false }, W, H)));
        Assert.NotEqual(on.Style.Icon, off.Style.Icon);
    }

    [Fact]
    public void Tag_styles_follow_the_mapping()
    {
        Assert.Null(FarTagStyle.For(new TagView(TagKind.None, "")));

        // No sampled colour: the default HUD colour (the measured Argo orange) at 50 %.
        var argo = Mining.Reader.Hud.KnownShipColours.Default;
        var hud = Color.FromArgb(128, argo.R, argo.G, argo.B);
        var red = Color.FromArgb(163, 215, 38, 61);
        var grey = Color.FromArgb(128, 128, 134, 146);
        Assert.Equal(hud, FarTagStyle.For(new TagView(TagKind.Resource, "Iron"))!.Box);
        Assert.Equal(hud, FarTagStyle.For(new TagView(TagKind.Complex, "Complex"))!.Box);
        Assert.Equal(red, FarTagStyle.For(new TagView(TagKind.Target, "Iron"))!.Box);
        Assert.Equal(red, FarTagStyle.For(new TagView(TagKind.ComplexTarget, "Complex"))!.Box);
        Assert.Equal(grey, FarTagStyle.For(new TagView(TagKind.Unsure, "Reading…"))!.Box);
        Assert.Equal(grey, FarTagStyle.For(new TagView(TagKind.NoMatch, "No match"))!.Box);
        Assert.Equal(grey, FarTagStyle.For(new TagView(TagKind.Salvage, "Salvage"))!.Box);
        Assert.Equal(grey, FarTagStyle.For(new TagView(TagKind.Ship, "Ship"))!.Box);

        Assert.Equal("SALVAGE", FarTagStyle.For(new TagView(TagKind.Salvage, "Salvage"))!.Text);
        Assert.Equal("ROC / HAND / SALVAGE", FarTagStyle.For(new TagView(TagKind.Salvage, "ROC / Hand / Salvage"))!.Text); // a ground number names the kinds it fits
        Assert.Equal("HAND ×1", FarTagStyle.For(new TagView(TagKind.Salvage, "Hand ×1"))!.Text);
        Assert.Equal("SHIP", FarTagStyle.For(new TagView(TagKind.Ship, "Ship"))!.Text);
        Assert.Equal("Reading…", FarTagStyle.For(new TagView(TagKind.Unsure, "Reading…"))!.Text);
        Assert.Equal("No match", FarTagStyle.For(new TagView(TagKind.NoMatch, "No match"))!.Text);
    }

    [Fact]
    public void Only_resource_tags_take_the_sampled_hud_colour()
    {
        var indigo = Color.FromRgb(92, 92, 220);
        var red = Color.FromArgb(163, 215, 38, 61);
        var grey = Color.FromArgb(128, 128, 134, 146);
        Assert.Equal(Color.FromArgb(128, 92, 92, 220), FarTagStyle.For(new TagView(TagKind.Resource, "Iron"), indigo)!.Box);
        Assert.Equal(Color.FromArgb(128, 92, 92, 220), FarTagStyle.For(new TagView(TagKind.Complex, "Complex"), indigo)!.Box);
        Assert.Equal(red, FarTagStyle.For(new TagView(TagKind.Target, "Iron"), indigo)!.Box);
        Assert.Equal(red, FarTagStyle.For(new TagView(TagKind.ComplexTarget, "Complex"), indigo)!.Box);
        foreach (var kind in new[] { TagKind.Unsure, TagKind.NoMatch, TagKind.Salvage, TagKind.Ship })
            Assert.Equal(grey, FarTagStyle.For(new TagView(kind, "x"), indigo)!.Box);

        // The icon is a solid, lighter shade of the same colour (no gradient).
        var icon = FarTagStyle.For(new TagView(TagKind.Resource, "Iron"), indigo)!.Icon;
        Assert.Equal(255, icon.A);
        Assert.True(icon.R > 92 && icon.G > 92 && icon.B > 220);
    }

    [Fact]
    public void An_unclear_ping_draws_a_grey_reading_tag()
    {
        var unclear = new PingView(new PingResult(PingState.Unclear, new PixelRect(1000, 400, 40, 12), null, [], "1?,800"),
            new TagView(TagKind.Unsure, "Reading…"));

        var tag = Assert.IsType<FarTagItem>(Assert.Single(OverlayPlanner.Plan(State(pings: [unclear]), new Settings(), W, H)));

        Assert.Equal(("Reading…", new PixelRect(1000, 400, 40, 12)), (tag.Style.Text, tag.Anchor));
    }

    [Fact]
    public void Each_kind_keeps_its_look()
    {
        var at = new PixelRect(1000, 400, 40, 12);
        FarTagItem? Drawn(params PingView[] pings) =>
            OverlayPlanner.Plan(State(pings: pings), new Settings(), W, H).OfType<FarTagItem>().SingleOrDefault();

        Assert.Equal("Reading…", Drawn(Ping(TagKind.Unsure, "Reading…", at))!.Style.Text);
        var iron = Drawn(Ping(TagKind.Resource, "Iron", at))!;
        Assert.Equal(FarTagStyle.For(new TagView(TagKind.Resource, "Iron"), null, true), iron.Style); // a read ore off the list: its own text
        Assert.Equal(at, iron.Anchor);
        Assert.Equal(Color.FromArgb(163, 215, 38, 61), Drawn(Ping(TagKind.Target, "Gold", at))!.Style.Box); // on the target list
        Assert.Equal(Color.FromArgb(128, 128, 134, 146), Drawn(Ping(TagKind.NoMatch, "No match", at))!.Style.Box);
    }

    [Fact]
    public void Only_one_far_tag_is_drawn_the_first_read_one_where_it_was_placed()
    {
        var pin = new PixelRect(1800, 1000, 36, 14);
        var plan = OverlayPlanner.Plan(State(pings:
        [
            Ping(TagKind.Target, "Gold", new PixelRect(1000, 400, 40, 12)),
            Ping(TagKind.Resource, "Iron", new PixelRect(2000, 400, 40, 12)),
        ]), new Settings(), W, H, tagAt: pin);

        var tag = Assert.IsType<FarTagItem>(Assert.Single(plan));
        Assert.Equal(("Gold", pin), (tag.Style.Text, tag.Anchor));
    }

    [Fact]
    public void The_planner_passes_the_hud_colour_to_resource_tags()
    {
        var orange = Color.FromRgb(200, 110, 40);
        var tag = Assert.IsType<FarTagItem>(Assert.Single(
            OverlayPlanner.Plan(State(pings: [Ping(TagKind.Resource, "Iron")]), new Settings(), W, H, orange)));
        Assert.Equal(Color.FromArgb(128, 200, 110, 40), tag.Style.Box);
    }

    [Fact]
    public void Hud_colour_is_sampled_from_resource_and_complex_tags_only()
    {
        var rock = new PixelRect(10, 10, 40, 12);
        var complex = new PixelRect(60, 10, 40, 12);
        var other = new PixelRect(500, 500, 40, 12);
        var tags = Mining.App.Services.AppHost.GameTags(State(pings:
        [
            Ping(TagKind.Ship, "Ship", new PixelRect(100, 100, 300, 20)), Ping(TagKind.Resource, "Iron", rock),
            Ping(TagKind.None, "", other), Ping(TagKind.Unsure, "Reading…", other), Ping(TagKind.NoMatch, "No match", other),
            Ping(TagKind.Salvage, "Salvage", other), Ping(TagKind.Target, "Iron", other), Ping(TagKind.ComplexTarget, "Complex", other),
            Ping(TagKind.Complex, "Complex", complex),
        ])).ToList();
        Assert.Equal([rock, complex], tags);
    }

    /// <summary>
    /// Unsure, Target, Salvage and NoMatch pings whose rects sit over a saturated blue box (what a false
    /// positive over a bright sky looks like to the sampler) never set the HUD colour through the app's path.
    /// </summary>
    [Fact]
    public void Non_resource_tags_over_saturated_blue_never_set_the_colour()
    {
        // A dark frame with a box that samples as a saturated blue at the game alpha.
        const int w = 200, h = 60;
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) { px[i * 4] = 24; px[i * 4 + 1] = 12; px[i * 4 + 2] = 8; px[i * 4 + 3] = 255; }
        var a = Mining.Reader.Hud.HudColourSampler.GameAlpha;
        for (var y = 24; y < 36; y++)
            for (var x = 100; x < 140; x++)
            {
                var o = (y * w + x) * 4;
                px[o] = (byte)Math.Round(250 * a + 24 * (1 - a));
                px[o + 1] = (byte)Math.Round(140 * a + 12 * (1 - a));
                px[o + 2] = (byte)Math.Round(20 * a + 8 * (1 - a));
            }
        var frame = new Frame(w, h, px);
        var rect = new PixelRect(105, 25, 32, 10);
        Assert.NotNull(Mining.Reader.Hud.HudColourSampler.Sample(frame, rect)); // the box itself would sample

        var tracker = new Mining.Reader.Hud.HudColourTracker(new Mining.Reader.Hud.ShipChangeDetector(Mining.Reader.Hud.ShipChangeDetector.DefaultRegion));
        foreach (var kind in new[] { TagKind.Unsure, TagKind.Target, TagKind.Salvage, TagKind.NoMatch })
        {
            for (var n = 0; n < 3; n++)
                tracker.Observe(frame, Mining.App.Services.AppHost.GameTags(State(pings: [Ping(kind, "x", rect)])));
            Assert.Null(tracker.Sampled);
            Assert.Equal(Mining.Reader.Hud.KnownShipColours.Default, tracker.Current);
        }
    }

    [Fact]
    public void Raw_read_text_is_shown_only_when_asked_and_never_for_a_ship()
    {
        FarTagItem Drawn(PingView ping, bool raw) =>
            Assert.Single(OverlayPlanner.Plan(State(pings: [ping]), new Settings { ShowRawRead = raw }, W, H).OfType<FarTagItem>());

        Assert.Null(Drawn(Ping(TagKind.Resource, "Iron"), false).Raw);
        Assert.Equal("3200", Drawn(Ping(TagKind.Resource, "Iron"), true).Raw);
    }

    [Fact]
    public void A_ship_group_is_never_drawn()
    {
        var group = new PixelRect(1500, 600, 120, 14);

        Assert.Empty(OverlayPlanner.Plan(State(pings: [Ping(TagKind.Ship, "Ship", group, raw: "4500")]), new Settings { ShowRawRead = true }, W, H));
    }

    [Fact]
    public void Rectangles_past_the_frame_edge_are_clamped()
    {
        var plan = OverlayPlanner.Plan(State(pings: [Ping(TagKind.Resource, "Iron", new PixelRect(3830, 2150, 11, 11))]), new Settings(), W, H);

        Assert.Equal(new PixelRect(3830, 2150, 10, 10), Assert.IsType<FarTagItem>(Assert.Single(plan)).Anchor);
    }

    [Fact]
    public void An_unclear_panel_draws_one_cant_read_clearly_pill_on_the_panel_and_nothing_else()
    {
        var plan = OverlayPlanner.Plan(State(panel: Panel(false, Badge.Impossible)), new Settings(), W, H);

        var pill = Assert.IsType<PanelNoteItem>(Assert.Single(plan));
        Assert.Equal("Can't read clearly", pill.Text);
        Assert.Equal(new PixelRect(2380, 900, 400, 300), pill.Anchor); // PanelReading.Bounds
    }

    [Fact]
    public void A_pending_panel_draws_one_reading_pill()
    {
        var valid = Panel(true);
        var pending = new PanelView(valid.Reading, PanelView.PendingValidation, null, [null, null, null], null, Pending: true);

        var plan = OverlayPlanner.Plan(State(panel: pending), new Settings(), W, H);

        var pill = Assert.IsType<PanelNoteItem>(Assert.Single(plan));
        Assert.Equal("Reading…", pill.Text);
    }

    [Fact]
    public void A_valid_panel_draws_no_panel_note()
    {
        Assert.Empty(OverlayPlanner.Plan(State(panel: Panel(true)), new Settings(), W, H).OfType<PanelNoteItem>());
    }

    [Fact]
    public void A_panel_note_off_the_frame_is_not_drawn()
    {
        var off = Panel(false) with { Reading = Panel(false).Reading with { Bounds = new PixelRect(5000, 3000, 100, 100) } };

        Assert.Empty(OverlayPlanner.Plan(State(panel: off), new Settings(), W, H));
    }

    [Fact]
    public void A_valid_panel_draws_a_note_per_row_beside_the_number_column_and_the_top_line()
    {
        var plan = OverlayPlanner.Plan(State(panel: Panel(true)), new Settings { QualityThreshold = 800 }, W, H);

        var notes = plan.OfType<NoteItem>().ToList();
        Assert.Equal(3, notes.Count);
        Assert.All(notes, n => Assert.Equal(2582, n.Anchor.X + n.Anchor.Width)); // the right-most row edge
        Assert.Equal(("2.00", "≈ 163K AUEC", false, true), (notes[0].Scu, notes[0].Value, notes[0].Inert, notes[0].Hit));
        Assert.Equal(("3.00", "≈ 1K AUEC", false, false), (notes[1].Scu, notes[1].Value, notes[1].Inert, notes[1].Hit));
        Assert.Equal(("5.00", null, true, false), (notes[2].Scu, notes[2].Value, notes[2].Inert, notes[2].Hit));

        var top = Assert.Single(plan.OfType<TopLineItem>());
        Assert.Equal(("IRON", "3.00 SCU", "QUALITY 300"), (top.Ore, top.Scu, top.Quality));
        Assert.Equal(new PixelRect(2400, 1100, 182, 50), top.Anchor);
        Assert.Empty(plan.OfType<BreakPillItem>());
    }

    [Fact]
    public void Top_line_rule_takes_the_sampled_hud_colour_like_the_far_tags()
    {
        var sampled = Color.FromRgb(0x5C, 0x5C, 0xDC);

        var withSample = Assert.Single(OverlayPlanner.Plan(State(panel: Panel(true)), new Settings(), W, H, sampled).OfType<TopLineItem>());
        var withoutSample = Assert.Single(OverlayPlanner.Plan(State(panel: Panel(true)), new Settings(), W, H).OfType<TopLineItem>());

        Assert.Equal(sampled, withSample.Hud);
        Assert.Equal(OverlayPalette.DefaultHud, withoutSample.Hud);
    }

    [Fact]
    public void A_market_figure_follows_the_in_game_value_or_replaces_it_in_market_only()
    {
        var listing = new Mining.Core.Pricing.MarketListing("Bexalite", 850, 1_000_000m, true);
        var beside = new MarketFigure(1_000_000m, 2_100_000m, "2.1M", [listing, listing, listing], false);
        var replacing = beside with { ReplacesInGame = true };

        var withMarket = Panel(true) with { RowMarkets = [beside, null, null] };
        var notes = OverlayPlanner.Plan(State(panel: withMarket), new Settings(), W, H).OfType<NoteItem>().ToList();
        Assert.Equal("≈ 163K · ≈ MARKET 2.1M AUEC", notes[0].Value);
        Assert.Equal("≈ 1K AUEC", notes[1].Value);

        var marketOnly = Panel(true, Badge.Unknown, "2.1M", "1k", null) with { RowMarkets = [replacing, null, null] };
        notes = OverlayPlanner.Plan(State(panel: marketOnly), new Settings(), W, H).OfType<NoteItem>().ToList();
        Assert.Equal("≈ MARKET 2.1M AUEC", notes[0].Value);

        notes = OverlayPlanner.Plan(State(panel: withMarket), new Settings { ShowSellValue = false }, W, H).OfType<NoteItem>().ToList();
        Assert.All(notes, n => Assert.Null(n.Value));
    }

    [Fact]
    public void Per_ore_threshold_overrides_win_and_inert_is_never_a_hit()
    {
        var settings = new Settings { QualityThreshold = 0 };
        settings.QualityOverrides["bexalite"] = 900;

        var notes = OverlayPlanner.Plan(State(panel: Panel(true)), settings, W, H).OfType<NoteItem>().ToList();

        Assert.Equal([false, true, false], notes.Select(n => n.Hit));
    }

    [Fact]
    public void Sell_values_are_hidden_when_switched_off()
    {
        var notes = OverlayPlanner.Plan(State(panel: Panel(true)), new Settings { ShowSellValue = false }, W, H).OfType<NoteItem>();

        Assert.All(notes, n => Assert.Null(n.Value));
    }

    [Fact]
    public void The_games_badge_alone_draws_no_break_pill_whatever_it_says()
    {
        var impossible = OverlayPlanner.Plan(State(panel: Panel(true, Badge.Impossible)), new Settings(), W, H);
        var easy = OverlayPlanner.Plan(State(panel: Panel(true, Badge.Easy)), new Settings(), W, H);

        Assert.Empty(impossible.OfType<BreakPillItem>());
        Assert.Empty(easy.OfType<BreakPillItem>());
    }

    [Fact]
    public void PanelItemsCarryTheRowTextHeight()
    {
        var plan = OverlayPlanner.Plan(State(panel: Panel(true, Badge.Easy)), new Settings(), W, H);

        Assert.All(plan.OfType<NoteItem>(), n => Assert.Equal(10, n.TextHeight));
        Assert.Equal(10, Assert.Single(plan.OfType<TopLineItem>()).TextHeight);
    }

    [Fact]
    public void FarTagCarriesTheTagHeight()
    {
        var tag = Assert.Single(OverlayPlanner.Plan(State(pings: [Ping(TagKind.Resource, "Iron", new PixelRect(1000, 400, 72, 36))]), new Settings(), W, H)
            .OfType<FarTagItem>());

        Assert.Equal(36, tag.TextHeight);
    }

    [Fact]
    public void OneFarTagThroughReadingAndMove()
    {
        var now = new DateTime(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);
        var stabilizer = new AnchorStabilizer(() => now);
        var placer = new FarTagPlacer();
        var a = new PixelRect(1800, 1000, 72, 36);
        PingView Read(PixelRect at, int? number) => number is { } n
            ? new(new PingResult(PingState.Match, at, n, [], n.ToString(System.Globalization.CultureInfo.InvariantCulture)), new TagView(TagKind.Resource, "Iron"))
            : new(new PingResult(PingState.Unclear, at, null, [], null), new TagView(TagKind.Unsure, "Reading…"));
        List<FarTagItem> Tick(PingView ping)
        {
            now = now.AddMilliseconds(700);
            var state = State(pings: [ping]);
            return OverlayPlanner.Plan(state, new Settings(), W, H, stabilizer: stabilizer, tagAt: placer.Place(FarTagPlacer.Pick(state), W, H))
                .OfType<FarTagItem>().ToList();
        }

        Assert.Single(Tick(Read(a, 4500)));
        Assert.Single(Tick(Read(a with { X = a.X + 1 }, null)));
        var moved = Assert.Single(Tick(Read(a with { X = a.X + 300 }, 6200)));
        Assert.Equal(a.X + 300, moved.Anchor.X);
    }

    [Fact]
    public void A_held_value_follows_its_ping_while_it_reads_as_Reading()
    {
        // Final review, 2026-12-08: the held value stayed at its old place for up to 3 s while the ping, still "Reading…",
        // had moved 20 px; with live placement it must sit on the ping.
        var now = new DateTime(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);
        var stabilizer = new AnchorStabilizer(() => now);
        var placer = new FarTagPlacer();
        var a = new PixelRect(1800, 1000, 72, 36);
        List<FarTagItem> Tick(PingView ping)
        {
            now = now.AddMilliseconds(200);
            var state = State(pings: [ping]);
            return OverlayPlanner.Plan(state, new Settings(), W, H, stabilizer: stabilizer, tagAt: placer.Place(FarTagPlacer.Pick(state), W, H))
                .OfType<FarTagItem>().ToList();
        }

        var value = Assert.Single(Tick(new(new PingResult(PingState.Match, a, 4500, [], "4500"), new TagView(TagKind.Resource, "Iron"))));
        var held = Assert.Single(Tick(new(new PingResult(PingState.Unclear, a with { X = a.X + 20 }, null, [], null), new TagView(TagKind.Unsure, "Reading…"))));
        Assert.Equal(value.Style, held.Style);
        Assert.Equal(a.X + 20, held.Anchor.X);
        var missed = Assert.Single(Tick(new(null, null)));
        Assert.Equal(a.X + 20, missed.Anchor.X);
    }

    [Fact]
    public void ShipAndUnclearDrawNoTag()
    {
        var at = new PixelRect(1800, 1000, 72, 36);
        var ship = new PingView(new PingResult(PingState.Ship, new PixelRect(476, 938, 291, 31), null, [], null), new TagView(TagKind.Ship, "Ship"));
        var unclear = new PingView(new PingResult(PingState.Unclear, at, null, [], null), new TagView(TagKind.None, ""));

        Assert.Empty(OverlayPlanner.Plan(State(pings: [ship]), new Settings(), W, H, tagAt: at).OfType<FarTagItem>());
        Assert.Empty(OverlayPlanner.Plan(State(pings: [unclear]), new Settings(), W, H, tagAt: at).OfType<FarTagItem>());
    }
}

public class BreakPillTests
{
    private static readonly int W = 3840, H = 2160;

    internal static PanelView Impossible() => Rock(95129, 86) with { Reading = Rock(95129, 86).Reading with { Badge = Badge.Impossible } };

    internal static PanelView Rock(double mass, double resistance)
    {
        var rect = new PixelRect(2380, 900, 400, 300);
        var reading = new PanelReading(rect, mass, resistance, 970, Badge.Easy, new PixelRect(2400, 1000, 80, 14), 38.34,
            [new CompositionRow(74, "SAVRILIUM (ORE)", 322, new PixelRect(2400, 1100, 180, 10))], 0.92);
        var summary = new Mining.Core.Analysis.PanelSummary([new Mining.Core.Analysis.ScuRow("Savrilium", false, 74, 322, 28.48, rect)], null);
        return new PanelView(reading, new PanelValidation(true, null), summary, ["465k"]);
    }

    internal static Settings Rig(bool on = true) => new()
    {
        LoadoutShip = "Argo MOLE",
        LoadoutHeads = ["Helix II Mining Laser|Rieger-C3 Module|Rieger-C3 Module|XTR-XL Module", "Helix II Mining Laser|Rieger-C3 Module|Rieger-C3 Module|Focus III Module", "Helix II Mining Laser|Rieger-C3 Module|XTR-XL Module|Focus III Module"],
        ShowBreakPill = on,
    };

    [Fact]
    public void A_read_rock_shows_the_rigs_verdict_under_the_badge()
    {
        var pill = Assert.Single(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: Rock(95129, 86)), Rig(), W, H).OfType<BreakPillItem>());
        Assert.Equal("CANNOT BREAK", pill.Text);
        Assert.Equal("Bad", pill.Level);
    }

    [Fact]
    public void The_pill_can_be_switched_off_and_is_absent_without_a_rig()
    {
        Assert.Empty(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: Rock(95129, 86)), Rig(on: false), W, H).OfType<BreakPillItem>());
        Assert.Empty(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: Rock(95129, 86)), new Settings(), W, H).OfType<BreakPillItem>());
    }

    [Fact]
    public void A_rock_the_rig_can_break_also_says_where_to_hold_the_laser()
    {
        var pill = Assert.Single(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: Rock(11053, 6)), Rig(), W, H).OfType<BreakPillItem>());
        Assert.Equal("CAN BREAK · MIDDLE", pill.Text); // solo: the middle head breaks it alone
        Assert.Matches(@"^(NEEDS ACTIVE MODULE · )?STABLE AT \d{1,3} % · HOLDS TO \d+ M \(EST\.\)$", pill.Hold);

        // A rock it cannot break has nothing to hold.
        Assert.Null(Assert.Single(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: Rock(95129, 86)), Rig(), W, H).OfType<BreakPillItem>()).Hold);
    }
}

public class BreakPillMergeTests
{
    private static readonly int W = 3840, H = 2160;

    [Fact]
    public void An_impossible_badge_with_a_rig_that_cannot_break_the_rock_is_the_cannot_break_pill_from_the_maths()
    {
        // 95,129 kg at 86 % is far beyond the rig: the pill says so because the maths does, and the badge is not consulted.
        var pill = Assert.Single(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: BreakPillTests.Impossible()), BreakPillTests.Rig(), W, H).OfType<BreakPillItem>());
        Assert.Equal("CANNOT BREAK", pill.Text);
        Assert.Equal("Bad", pill.Level);
        Assert.Null(pill.Hold);
    }

    [Fact]
    public void An_impossible_badge_with_no_rig_draws_no_pill_because_there_is_no_maths_to_do()
    {
        Assert.Empty(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: BreakPillTests.Impossible()), new Settings(), W, H).OfType<BreakPillItem>());
    }

    [Fact]
    public void An_impossible_badge_gives_way_to_the_rigs_verdict_when_the_rig_breaks_the_rock()
    {
        // The 2026-12-09 capture: the game's badge reads Impossible on 12,458 kg at 36 %, and the player is breaking it with one
        // Helix I and two Rieger-C3 modules. The pill follows the app's verdict, not the badge.
        var panel = BreakPillTests.Rock(12_458, 36);
        panel = panel with { Reading = panel.Reading with { Badge = Badge.Impossible } };
        var rig = new Settings
        {
            LoadoutShip = "Argo MOLE",
            LoadoutHeads = ["Helix I Mining Laser|Rieger-C3 Module|Rieger-C3 Module", "", ""],
            BreakMode = Mining.Core.Loadout.BreakMode.Solo,
            ShowBreakPill = true,
        };

        var pill = Assert.Single(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: panel), rig, W, H).OfType<BreakPillItem>());
        Assert.StartsWith("CAN BREAK", pill.Text);
        Assert.Equal("Good", pill.Level);
    }

    [Fact]
    public void The_cannot_mine_pill_follows_the_break_pill_switch()
    {
        Assert.Empty(OverlayPlanner.Plan(OverlayPlannerTests.State(panel: BreakPillTests.Impossible()), new Settings { ShowBreakPill = false }, W, H).OfType<BreakPillItem>());
    }

    [Fact]
    public void A_break_that_needs_several_heads_is_the_orange_needs_lasers_pill()
    {
        var found = false;
        var seen = new SortedSet<string>();
        for (var mass = 5_000; mass <= 60_000 && !found; mass += 250)
        {
            var crew = BreakPillTests.Rig();
            crew.BreakMode = Mining.Core.Loadout.BreakMode.Crew;
            var pills = OverlayPlanner.Plan(OverlayPlannerTests.State(panel: BreakPillTests.Rock(mass, 30)), crew, W, H).OfType<BreakPillItem>().ToList();
            foreach (var p in pills) seen.Add(p.Text);
            if (pills is not [{ Text: var text } pill] || !text.StartsWith("NEEDS ", StringComparison.Ordinal)) continue;
            Assert.Equal("Multi", pill.Level);
            found = true;
        }
        Assert.True(found, "no mass in the sweep needed several heads; saw: " + string.Join(" | ", seen));
    }
}
