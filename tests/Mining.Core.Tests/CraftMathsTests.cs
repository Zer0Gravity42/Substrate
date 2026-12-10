using Mining.Core.Crafting;

namespace Mining.Core.Tests;

public class CraftMathsTests
{
    private static BlueprintBook Book(params BlueprintProperty[] props) =>
        BlueprintBook.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{ \"properties\": [" + string.Join(",", props.Select(p => $"{{\"key\":\"{p.Key}\",\"name\":\"{p.Name}\",\"lowerIsBetter\":{(p.LowerIsBetter ? "true" : "false")}}}")) + "], \"blueprints\": [] }")));

    private static QualityEffect Curve(string prop, params QualityBand[] bands) => new(prop, bands, false);

    private static Blueprint Bp(params BlueprintSlot[] slots) => new("id", "Test", "Armour", null, null, 0, false, false, slots);

    private static BlueprintSlot Slot(params QualityEffect[] effects) => new("Slot", "Laranite", true, 0.03, 0, effects);

    [Fact]
    public void Value_runs_linearly_across_a_band_and_clamps_outside_it()
    {
        var e = Curve("dm", new QualityBand(0, 1000, 0.9, 1.1));
        Assert.Equal(0.9, CraftMaths.ValueAt(e, 0), 6);
        Assert.Equal(1.0, CraftMaths.ValueAt(e, 500), 6);
        Assert.Equal(1.1, CraftMaths.ValueAt(e, 1000), 6);
        Assert.Equal(1.1, CraftMaths.ValueAt(e, 2000), 6); // clamped
        Assert.Equal(0.9, CraftMaths.ValueAt(e, -5), 6);
    }

    [Fact]
    public void A_quality_on_a_band_edge_picks_the_band_that_holds_it_else_the_last()
    {
        var e = Curve("dm",
            new QualityBand(0, 500, 0.8, 1.0),
            new QualityBand(501, 1000, 1.2, 1.4));
        Assert.Equal(1.0, CraftMaths.ValueAt(e, 500), 6); // first band holds 500
        Assert.Equal(1.2, CraftMaths.ValueAt(e, 501), 6); // second band holds 501
        var gap = Curve("dm", new QualityBand(0, 400, 0.8, 0.9));
        Assert.Equal(0.9, CraftMaths.ValueAt(gap, 700), 6); // no band holds 700: the last one, clamped
    }

    [Fact]
    public void Neutral_quality_is_500()
    {
        Assert.Equal(500, CraftMaths.NeutralQuality);
    }

    [Fact]
    public void Aves_style_arms_at_0_500_and_1000_give_0_9_1_0_and_1_1()
    {
        var curve = Curve("armour_damage_mitigation", new QualityBand(0, 1000, 0.9, 1.1));
        var bp = Bp(Slot(curve));
        var book = Book(new BlueprintProperty("armour_damage_mitigation", "Damage Mitigation", false));

        Assert.Equal(0.9, Only(CraftMaths.Combine(bp, [0], book)).Multiplier, 6);
        Assert.Equal(1.0, Only(CraftMaths.Combine(bp, [500], book)).Multiplier, 6);
        Assert.Equal(1.1, Only(CraftMaths.Combine(bp, [1000], book)).Multiplier, 6);
    }

    [Fact]
    public void Two_slots_that_change_the_same_property_add_their_changes()
    {
        // (1.1 - 1) + (1.15 - 1) = 0.25 extra: 1 + 0.1 + 0.15
        var bp = Bp(
            Slot(Curve("dm", new QualityBand(0, 1000, 1.1, 1.1))),
            Slot(Curve("dm", new QualityBand(0, 1000, 1.15, 1.15))));
        var book = Book(new BlueprintProperty("dm", "Damage Mitigation", false));
        Assert.Equal(1.25, Only(CraftMaths.Combine(bp, [500, 500], book)).Multiplier, 6);
    }

    [Fact]
    public void Pip_effects_are_rounded_and_summed()
    {
        var pips = new QualityEffect("power_pips", [new QualityBand(0, 1000, -1.4, 1.6)], Additive: true);
        var bp = Bp(Slot(pips), Slot(pips));
        var book = Book(new BlueprintProperty("power_pips", "Power", false));
        var r = Only(CraftMaths.Combine(bp, [1000, 0], book));
        // 1.6 -> 2 and -1.4 -> -1: total +1 pip
        Assert.Equal(1, r.Pips);
        Assert.Equal(1.0, r.Multiplier, 6);
    }

    [Fact]
    public void A_lower_recoil_multiplier_is_good_and_a_higher_one_is_not()
    {
        var recoil = new BlueprintProperty("recoil", "Recoil", true);
        var book = Book(recoil);
        var eighty = Bp(Slot(Curve("recoil", new QualityBand(0, 1000, 0.8, 0.8))));
        var high = Bp(Slot(Curve("recoil", new QualityBand(0, 1000, 1.15, 1.15))));
        Assert.True(Only(CraftMaths.Combine(eighty, [500], book)).IsGood);
        Assert.False(Only(CraftMaths.Combine(high, [500], book)).IsGood);
    }

    [Fact]
    public void A_higher_multiplier_on_a_higher_is_better_property_is_good()
    {
        var book = Book(new BlueprintProperty("dm", "Damage Mitigation", false));
        var bp = Bp(Slot(Curve("dm", new QualityBand(0, 1000, 1.15, 1.15))));
        Assert.True(Only(CraftMaths.Combine(bp, [1000], book)).IsGood);
    }

    [Fact]
    public void An_ingredient_below_its_minimum_quality_still_gives_a_value_for_the_page_to_flag()
    {
        var slot = new BlueprintSlot("Slot", "Laranite", true, 0.03, 800, [Curve("dm", new QualityBand(0, 1000, 0.9, 1.1))]);
        var book = Book(new BlueprintProperty("dm", "Damage Mitigation", false));
        Assert.Equal(0.92, Only(CraftMaths.Combine(Bp(slot), [100], book)).Multiplier, 6); // 100 is 10% up the 0..1000 curve
    }

    [Fact]
    public void A_blueprint_with_no_effects_gives_no_results()
    {
        var bp = Bp(new BlueprintSlot("Slot", "Laranite", true, 0.03, 0, []));
        Assert.Empty(CraftMaths.Combine(bp, [500], Book()));
    }

    private static CraftResult Only(IReadOnlyList<CraftResult> results)
    {
        Assert.Single(results);
        return results[0];
    }
}
