using Mining.Core.Analysis;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

/// <summary>The rock's panel stays on view while its labels are seen and for eight empty looks (the reference method).</summary>
public class RockViewHoldTests
{
    private static PanelView Settled() =>
        new(new PanelReading(new PixelRect(100, 100, 400, 500), 21832, 0, 0, Badge.Other, new PixelRect(400, 120, 80, 20), 57.65,
            [new CompositionRow(50, "GOLD (ORE)", 553, new PixelRect(110, 300, 380, 24))], 0.95),
            new PanelValidation(true, null), new PanelSummary([], null), [null]);

    private static PanelView Pending() =>
        Settled() with { Validation = PanelView.PendingValidation, Summary = null, Pending = true };

    [Fact]
    public void A_look_with_the_labels_but_no_figures_is_not_a_miss_however_many_there_are()
    {
        var hold = new RockViewHold();
        var view = Settled();
        Assert.Same(view, hold.Apply(view, labelsSeen: true, signatureRead: false));
        for (var i = 0; i < 100; i++)
            Assert.Same(view, hold.Apply(null, labelsSeen: true, signatureRead: false));
        // ...and the empty looks that follow still get all eight
        for (var i = 0; i < RockViewHold.Misses; i++)
            Assert.Same(view, hold.Apply(null, labelsSeen: false, signatureRead: false));
        Assert.Null(hold.Apply(null, labelsSeen: false, signatureRead: false));
    }

    [Fact]
    public void A_signature_between_looks_drops_the_view_only_when_the_last_look_found_nothing()
    {
        var hold = new RockViewHold();
        var view = Settled();
        hold.Apply(view, true, false);
        Assert.False(hold.SignatureRead()); // the last look read the panel
        hold.Apply(null, false, false);
        hold.Apply(null, true, false);
        Assert.False(hold.SignatureRead()); // nor once a look found its labels again
        hold.Apply(null, false, false);
        Assert.True(hold.SignatureRead());
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Eight_empty_looks_in_a_row_keep_the_view_and_the_ninth_drops_it()
    {
        Assert.Equal(8, RockViewHold.Misses);
        var hold = new RockViewHold();
        var view = Settled();
        hold.Apply(view, true, false);
        for (var i = 0; i < 8; i++)
            Assert.Same(view, hold.Apply(null, false, false));
        Assert.Null(hold.Apply(null, false, false));
        Assert.False(hold.Holding);
    }

    [Fact]
    public void A_read_resets_the_count_of_empty_looks()
    {
        var hold = new RockViewHold();
        hold.Apply(Settled(), true, false);
        for (var i = 0; i < 7; i++) hold.Apply(null, false, false);
        var again = Settled();
        hold.Apply(again, true, false);
        for (var i = 0; i < 8; i++)
            Assert.Same(again, hold.Apply(null, false, false));
    }

    [Fact]
    public void A_signature_read_on_a_look_that_found_nothing_drops_the_view_at_once()
    {
        var hold = new RockViewHold();
        hold.Apply(Settled(), true, false);
        Assert.Null(hold.Apply(null, labelsSeen: false, signatureRead: true));
        Assert.False(hold.Holding);
    }

    [Fact]
    public void A_signature_read_beside_the_panels_labels_does_not_drop_the_view()
    {
        var hold = new RockViewHold();
        var view = Settled();
        hold.Apply(view, true, false);
        Assert.Same(view, hold.Apply(null, labelsSeen: true, signatureRead: true));
    }

    [Fact]
    public void A_pending_panel_is_shown_as_it_is_and_never_held()
    {
        var hold = new RockViewHold();
        var pending = Pending();
        Assert.Same(pending, hold.Apply(pending, true, false));
        Assert.Null(hold.Apply(null, false, false));
    }

    [Fact]
    public void Nothing_held_means_nothing_shown()
    {
        var hold = new RockViewHold();
        Assert.Null(hold.Apply(null, true, false));
        Assert.Null(hold.Apply(null, false, true));
    }

    [Fact]
    public void Reset_forgets_the_view()
    {
        var hold = new RockViewHold();
        hold.Apply(Settled(), true, false);
        hold.Reset();
        Assert.Null(hold.Apply(null, true, false));
    }
}
