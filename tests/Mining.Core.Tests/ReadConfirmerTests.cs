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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_read_that_misses_the_tag_for_up_to_the_grace_keeps_the_pending_pair(int misses)
    {
        Assert.Equal(3, ReadConfirmer.MissGraceReads); // 0.6 s at 5 reads a second
        var c = new ReadConfirmer();
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));
        for (var i = 0; i < misses; i++)
            Assert.Empty(c.Pings([], null));
        Assert.True(Confirmed(c.Pings([Number(3200)], null))); // still two agreeing reads
    }

    [Fact]
    public void A_tag_missed_for_longer_than_the_grace_starts_a_new_pair()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null);
        for (var i = 0; i < ReadConfirmer.MissGraceReads + 1; i++)
            c.Pings([], null);
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));
    }

    [Fact]
    public void A_different_read_at_the_tag_still_resets_the_pair()
    {
        var c = new ReadConfirmer();
        c.Pings([Number(3200)], null);
        c.Pings([Unclear()], null); // something was read there, and it did not agree
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));

        c = new ReadConfirmer();
        c.Pings([Number(3200)], null);
        c.Pings([Number(3600)], null);
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));
    }

    [Fact]
    public void A_single_read_is_never_confirmed_by_the_grace()
    {
        var c = new ReadConfirmer();
        Assert.False(Confirmed(c.Pings([Number(3200)], null)));
        Assert.Empty(c.Pings([], null));
        Assert.Empty(c.Pings([], null));
        // A different tag elsewhere does not confirm anything either.
        Assert.False(Confirmed(c.Pings([Number(3200, new PixelRect(200, 200, 40, 20))], null)));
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
