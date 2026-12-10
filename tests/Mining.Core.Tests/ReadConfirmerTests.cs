using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

/// <summary>The two-agreeing-reads rule across a read that missed the tag (the reader saw nothing there).</summary>
public class ReadConfirmerTests
{
    private static readonly PixelRect Tag = new(1900, 1070, 40, 20);

    private static PingView Number(int n, PixelRect? bounds = null) =>
        new(new PingResult(PingState.Match, bounds ?? Tag, n, [], n.ToString()), new TagView(TagKind.Resource, "Savrilium"));

    private static PingView Unclear(PixelRect? bounds = null) =>
        new(new PingResult(PingState.Unclear, bounds ?? Tag, null, [], "3,?00"), new TagView(TagKind.Unsure, "Reading…"));

    private static bool Confirmed(IReadOnlyList<PingView> shown) => Assert.Single(shown).Result.Number is not null;

    private static readonly DateTime T0 = new(2026, 12, 10, 12, 0, 0);

    /// <summary>A number read by the line model alone (no template or OCR agreement): needs three reads.</summary>
    private static PingView LineNumber(int n) =>
        new(new PingResult(PingState.Match, Tag, n, [], n.ToString()) { LineAlone = true }, new TagView(TagKind.Resource, "Savrilium"));

    [Fact]
    public void A_read_missed_within_the_window_keeps_the_pending_read()
    {
        Assert.Equal(20, ReadConfirmer.WindowSeconds);
        var c = new ReadConfirmer();
        Assert.False(Confirmed(c.Pings([Number(3200)], null, T0)));
        for (var i = 1; i <= 3; i++)
            Assert.Empty(c.Pings([], null, T0.AddSeconds(i)));
        Assert.True(Confirmed(c.Pings([Number(3200)], null, T0.AddSeconds(4)))); // still two reads of it in the window
    }

    [Fact]
    public void A_read_older_than_the_window_is_forgotten()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null, T0);
        Assert.False(Confirmed(c.Pings([Number(3200)], null, T0.AddSeconds(ReadConfirmer.WindowSeconds + 1))));
    }

    [Fact]
    public void Reads_of_one_number_need_not_come_in_a_row()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null, T0);
        c.Pings([Number(3600)], null, T0);
        Assert.True(Confirmed(c.Pings([Number(3200)], null, T0)));
    }

    [Fact]
    public void A_read_that_is_not_a_number_does_not_count_towards_the_window()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null, T0);
        c.Pings([Unclear()], null, T0);
        Assert.True(Confirmed(c.Pings([Number(3200)], null, T0)));
    }

    [Fact]
    public void A_number_the_line_model_read_alone_needs_three_reads()
    {
        var c = new ReadConfirmer();
        Assert.False(Confirmed(c.Pings([LineNumber(3200)], null, T0)));
        Assert.False(Confirmed(c.Pings([LineNumber(3200)], null, T0)));
        Assert.True(Confirmed(c.Pings([LineNumber(3200)], null, T0)));
    }

    [Theory]
    [InlineData(17080, 7080)]   // its thin first 1 lost
    [InlineData(63000, 3000)]
    [InlineData(39000, 3900)]   // its last figure lost
    public void A_read_with_a_figure_lost_counts_for_the_whole_number(int whole, int part)
    {
        var c = new ReadConfirmer();
        c.Pings([Number(whole)], null, T0);
        c.Pings([Number(whole)], null, T0);
        var shown = Assert.Single(c.Pings([Number(part)], null, T0));
        Assert.Equal(whole, shown.Result.Number);
    }

    [Fact]
    public void A_fragment_needs_three_reads_of_the_whole_number_and_never_shows_itself()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(17080)], null, T0);
        var shown = Assert.Single(c.Pings([Number(7080)], null, T0));
        Assert.Null(shown.Result.Number);               // two reads of 17,080 with the fragment: not yet
        Assert.Equal(17080, Assert.Single(c.Pings([Number(17080)], null, T0)).Result.Number);
    }

    [Fact]
    public void A_number_the_line_model_read_alone_has_no_fragments()
    {
        var c = new ReadConfirmer();
        c.Pings([LineNumber(17080)], null, T0);
        c.Pings([Number(7080)], null, T0);
        Assert.Equal(7080, Assert.Single(c.Pings([Number(7080)], null, T0)).Result.Number);
    }

    [Fact]
    public void A_single_read_is_never_confirmed()
    {
        var c = new ReadConfirmer();
        Assert.False(Confirmed(c.Pings([Number(3200)], null, T0)));
        Assert.Empty(c.Pings([], null, T0));
        Assert.Empty(c.Pings([], null, T0));
        // A different tag elsewhere does not confirm anything either.
        Assert.False(Confirmed(c.Pings([Number(3200, new PixelRect(200, 200, 40, 20))], null, T0)));
    }

    [Fact]
    public void Reset_still_forgets_everything()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null);
        c.Reset();
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));
    }

    private static PanelView ValidPanel() =>
        new(new PanelReading(new PixelRect(100, 100, 400, 500), 21832, 0, 0, Badge.Other, new PixelRect(400, 120, 80, 20), 57.65,
            [new CompositionRow(50, "GOLD (ORE)", 553, new PixelRect(110, 300, 380, 24))], 0.95),
            new PanelValidation(true, null), null, [null]);

    [Fact]
    public void Looks_that_find_the_labels_but_no_figures_are_not_misses_for_the_pending_pair()
    {
        var c = new ReadConfirmer();
        Assert.True(c.Panel(ValidPanel())!.Pending);
        for (var i = 0; i < ReadConfirmer.PanelMissGraceReads * 3; i++)
            Assert.Null(c.Panel(null, labelsSeen: true));
        Assert.False(c.Panel(ValidPanel())!.Pending);
    }

    [Fact]
    public void A_panel_missed_for_one_read_keeps_its_pending_pair_but_an_invalid_read_resets_it()
    {
        var c = new ReadConfirmer();
        Assert.True(c.Panel(ValidPanel())!.Pending);
        Assert.Null(c.Panel(null));
        Assert.False(c.Panel(ValidPanel())!.Pending);

        c = new ReadConfirmer();
        c.Panel(ValidPanel());
        c.Panel(ValidPanel() with { Validation = new PanelValidation(false, "unclear") });
        Assert.True(c.Panel(ValidPanel())!.Pending);

        c = new ReadConfirmer();
        c.Panel(ValidPanel());
        for (var i = 0; i < ReadConfirmer.PanelMissGraceReads + 1; i++)
            c.Panel(null);
        Assert.True(c.Panel(ValidPanel())!.Pending);
    }

    [Fact]
    public void A_steadied_panel_shows_at_once_and_is_held_for_eight_misses()
    {
        Assert.Equal(8, ReadConfirmer.PanelMissGraceReads);
        var c = new ReadConfirmer();
        Assert.False(c.Panel(ValidPanel(), steadied: true)!.Pending);
        for (var i = 0; i < ReadConfirmer.PanelMissGraceReads; i++) c.Panel(null);
        Assert.False(c.Panel(ValidPanel())!.Pending);
    }
}
