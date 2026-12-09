using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>
/// A gadget's effects, split into what it raises and what it lowers, each as an arrow and a plain name. Only the sign is shown
/// as up or down (raising resistance and lowering instability are both just arrows), and a change of 50 % or more gets two.
/// The name says the way the stat moves, in brackets. The inert-materials line is the one exception to the arrow: its arrow
/// is up when the gadget leaves more ore after a break (the good way), and the name then says "less" inert material.
/// </summary>
public class GadgetEffectsTests
{
    [Fact]
    public void Okunis_raises_charge_window_and_charge_rate_and_lowers_inner_material()
    {
        var g = new Gadget("Okunis", 0, 0, 50, 100, -20);
        Assert.Equal(["↑↑ Charge window (more)", "↑↑ Charge rate (more)"], GadgetEffects.Ups(g).Select(e => e.Arrow + " " + e.Label));
        Assert.Equal(["↓ Inert materials (more)"], GadgetEffects.Downs(g).Select(e => e.Arrow + " " + e.Label));
    }

    [Fact]
    public void Sabir_lowers_resistance_by_half_and_raises_instability_and_charge_window()
    {
        var g = new Gadget("Sabir", -50, 15, 50, 0, 0);
        Assert.Equal(["↑ Instability (more)", "↑↑ Charge window (more)"], GadgetEffects.Ups(g).Select(e => e.Arrow + " " + e.Label));
        Assert.Equal(["↓↓ Resistance (less)"], GadgetEffects.Downs(g).Select(e => e.Arrow + " " + e.Label));
    }

    [Fact]
    public void A_zero_effect_is_not_shown()
    {
        var g = new Gadget("Waveshift", 0, -35, 100, -30, 0);
        Assert.Equal(["↑↑ Charge window (more)"], GadgetEffects.Ups(g).Select(e => e.Arrow + " " + e.Label));
        Assert.Equal(["↓ Instability (less)", "↓ Charge rate (less)"], GadgetEffects.Downs(g).Select(e => e.Arrow + " " + e.Label));
    }

    [Fact]
    public void A_change_under_fifty_percent_gets_one_arrow_and_fifty_gets_two()
    {
        var g = new Gadget("BoreMax", 10, -70, 0, 0, 30);
        Assert.Equal(["↑ Resistance (more)", "↑ Inert materials (less)"], GadgetEffects.Ups(g).Select(e => e.Arrow + " " + e.Label));
        Assert.Equal(["↓↓ Instability (less)"], GadgetEffects.Downs(g).Select(e => e.Arrow + " " + e.Label));
    }
}

public class GadgetEffectGoodnessTests
{
    [Fact]
    public void Lowering_resistance_or_instability_is_good_and_raising_them_is_bad()
    {
        var sabir = new Gadget("Sabir", -50, 15, 0, 0, 0);
        Assert.Equal([true], GadgetEffects.Downs(sabir).Select(e => e.Good));    // ↓↓ Resistance
        Assert.Equal([false], GadgetEffects.Ups(sabir).Select(e => e.Good));     // ↑ Instability

        var waveshift = new Gadget("Waveshift", 0, -35, 0, 0, 0);
        Assert.Equal([true], GadgetEffects.Downs(waveshift).Select(e => e.Good)); // ↓ Instability
    }

    [Fact]
    public void Raising_charge_window_or_charge_rate_is_good_and_lowering_it_is_bad()
    {
        var okunis = new Gadget("Okunis", 0, 0, 50, 100, 0);
        Assert.Equal([true, true], GadgetEffects.Ups(okunis).Select(e => e.Good));   // ↑↑ Charge window, ↑↑ Charge rate

        var waveshift = new Gadget("Waveshift", 0, 0, 100, -30, 0);
        Assert.Equal([false], GadgetEffects.Downs(waveshift).Select(e => e.Good));  // ↓ Charge rate
    }
}
