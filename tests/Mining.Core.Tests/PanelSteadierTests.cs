using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class PanelSteadierTests
{
    private static readonly PixelRect Box = new(0, 0, 10, 10);

    /// <summary>A numeral's likeness: <paramref name="digit"/> at 0.80, every other at 0.80 - lead (the runner-up) or lower.</summary>
    private static float[] Like(int digit, float lead)
    {
        var a = new float[10];
        for (var d = 0; d < 10; d++) a[d] = 0.5f;
        a[(digit + 1) % 10] = 0.80f - lead;
        a[digit] = 0.80f;
        return a;
    }

    private static PanelFigureLook Fig(string text, float lead, bool placed = true) =>
        new(text, text.Where(char.IsDigit).Select(c => Like(c - '0', lead)).ToList(), placed);

    private static PanelReading Look(string mass, string res, string inst, float lead, double scale = 1.47, bool pinned = false, char seat = 'Q') =>
        new PanelReading(Box, null, null, null, Badge.Easy, Box, 17.85, [new CompositionRow(50, "GOLD (ORE)", 500, Box)], 0.9)
        {
            Anchored = true, Seat = seat, LabelScale = scale, Pinned = pinned,
            Figures = [Fig(mass, lead), Fig(res + "%", lead), Fig(inst, lead)],
        };

    [Fact]
    public void A_weak_lead_settles_on_the_fourth_look()
    {
        var s = new PanelSteadier();
        for (var n = 1; n <= 3; n++) Assert.Null(s.Add(Look("7148", "36", "302.71", 0.004f)));
        var r = s.Add(Look("7148", "36", "302.71", 0.004f));
        Assert.NotNull(r);
        Assert.Equal(7148, r!.MassKg);
        Assert.Equal(36, r.ResistancePct);
        Assert.Equal(302.71, r.Instability!.Value, 6);
    }

    [Fact]
    public void A_new_rock_while_settling_starts_again_and_never_blends()
    {
        var s = new PanelSteadier();
        Assert.Null(s.Add(Look("7148", "36", "302.71", 0.004f)));
        Assert.Null(s.Add(Look("7148", "36", "302.71", 0.004f)));
        Assert.Null(s.Add(Look("12345", "20", "11.50", 0.2f)));
        var r = s.Add(Look("12345", "20", "11.50", 0.2f));
        Assert.Equal(12345, r!.MassKg);
        Assert.Equal(20, r.ResistancePct);
    }

    [Fact]
    public void An_off_size_look_that_is_not_pinned_needs_five_in_a_row()
    {
        var s = new PanelSteadier();
        s.Add(Look("7148", "36", "302.71", 0.2f));
        Assert.NotNull(s.Add(Look("7148", "36", "302.71", 0.2f)));
        for (var n = 1; n <= 4; n++) Assert.Null(s.Add(Look("9999", "10", "10.00", 0.2f, scale: 1.60)));
        Assert.Equal(1.47, s.Scale, 6);
        s.Add(Look("9999", "10", "10.00", 0.2f, scale: 1.60));
        Assert.Equal(1.60, s.Scale, 6);
    }


    private static PanelReading Line(double mass, string ore = "RICCITE (ORE)") =>
        new(Box, mass, 50, 10.0, Badge.Easy, Box, 5.0, [new CompositionRow(100, ore, 500, Box)], 1.0) { Anchored = true, Seat = 'A' };

    [Fact]
    public void A_line_look_stands_at_once_and_a_misread_is_outvoted_by_the_rocks_other_looks()
    {
        var s = new PanelSteadier();
        Assert.Equal(2614, s.Add(Line(2614))!.MassKg);
        Assert.Equal(2614, s.Add(Line(2614))!.MassKg);
        Assert.Equal(2614, s.Add(Line(1614))!.MassKg);
    }

    [Fact]
    public void Another_rock_by_mass_and_another_figure_starts_the_line_looks_again()
    {
        var s = new PanelSteadier();
        for (var n = 0; n < 4; n++) s.Add(Line(2614));
        var other = Line(5100) with { Instability = 22.5 };
        Assert.Equal(5100, s.Add(other)!.MassKg);
        Assert.Equal(22.5, s.Add(other)!.Instability);
    }

    [Theory]
    [InlineData(2614, 1614, 0, true)]
    [InlineData(2614, 2615, 0, true)]
    [InlineData(2614, 614, 0, false)]
    [InlineData(12.53, 12.58, 2, true)]
    [InlineData(12.53, 13.58, 2, false)]
    public void One_numeral_apart_is_the_same_length_with_one_character_changed(double a, double b, int places, bool apart) =>
        Assert.Equal(apart, PanelSteadier.OneNumeralApart(a, b, places));

    [Fact]
    public void A_new_hyun_rock_never_shows_the_last_rocks_figures_with_its_rows()
    {
        var s = new PanelSteadier();
        for (var n = 0; n < 5; n++) s.Add(Line(2614));
        var first = s.Add(Line(2900, "IRON (ORE)"));
        Assert.True(first is null || (first.MassKg == 2900 && first.Rows[0].OreText == "IRON (ORE)"));
        var second = s.Add(Line(2900, "IRON (ORE)"));
        Assert.Equal(2900, second!.MassKg);
        Assert.Equal("IRON (ORE)", second.Rows[0].OreText);
    }

    [Fact]
    public void Rows_of_other_ores_start_a_new_rock_on_the_shape_path_too()
    {
        var s = new PanelSteadier();
        Assert.Null(s.Add(Look("7148", "36", "302.71", 0.2f)));
        Assert.NotNull(s.Add(Look("7148", "36", "302.71", 0.2f)));
        var other = Look("7148", "36", "302.71", 0.004f) with { Rows = [new CompositionRow(50, "IRON (ORE)", 500, Box)] };
        Assert.Null(s.Add(other));
    }

    [Fact]
    public void An_unplaced_figure_is_left_out_and_the_others_settle()
    {
        var s = new PanelSteadier();
        PanelReading NoRes() => Look("7148", "36", "302.71", 0.2f) is var l ? l with { Figures = [l.Figures![0], l.Figures[1] with { Placed = false }, l.Figures[2]] } : null!;
        Assert.Null(s.Add(NoRes()));
        var r = s.Add(NoRes());
        Assert.Equal(7148, r!.MassKg);
        Assert.Null(r.ResistancePct);
        Assert.Equal(302.71, r.Instability!.Value, 6);
    }
    private static IReadOnlyList<CompositionRow> List(string ore, int quality, double share = 62.80) =>
        [new CompositionRow(share, ore, quality, Box), new CompositionRow(100 - share, "INERT MATERIALS", 0, Box)];

    [Fact]
    public void A_rock_list_misread_in_one_look_is_outvoted_by_the_rocks_other_looks()
    {
        var s = new PanelSteadier();
        s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 262) });
        s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 262) });
        var r = s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 202) });
        Assert.Equal(262, r!.Rows[0].Quality);
    }

    [Fact]
    public void A_name_read_once_without_its_ore_tag_is_the_same_rock_and_is_outvoted()
    {
        var s = new PanelSteadier();
        s.Add(Look("9203", "24", "312.28", 0.004f) with { Rows = List("TORITE (ORE)", 262) });
        s.Add(Look("9203", "24", "312.28", 0.004f) with { Rows = List("TORITE (ORE)", 262) });
        s.Add(Look("9203", "24", "312.28", 0.004f) with { Rows = List("TORITE", 262) });
        var r = s.Add(Look("9203", "24", "312.28", 0.004f) with { Rows = List("TORITE (ORE)", 262) });
        Assert.NotNull(r); // the tagless look did not start the rock again: the weak leads settle on the fourth look
        Assert.Equal("TORITE (ORE)", r!.Rows[0].OreText);
    }

    [Fact]
    public void A_rock_list_that_changes_for_good_is_shown_once_it_leads()
    {
        var s = new PanelSteadier();
        s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 262) });
        s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 262, 60.00) });
        var r = s.Add(Look("9203", "24", "312.28", 0.2f) with { Rows = List("TORITE (ORE)", 262, 60.00) });
        Assert.Equal(60.00, r!.Rows[0].Percent, 6);
    }
}
