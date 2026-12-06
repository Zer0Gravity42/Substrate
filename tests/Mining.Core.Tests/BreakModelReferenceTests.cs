using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class BreakModelReferenceTests
{
    /// <summary>
    /// A rock of 95,129 kg at 86 % resistance against three Helix II heads (2x Rieger-C3 + XTR-XL, 2x Rieger-C3 + Focus III,
    /// Rieger-C3 + XTR-XL + Focus III) was checked against another mining companion on 2026-12-04: it needs 19,025 power and
    /// the heads give 9,578, with 538 %, 567 % and 708 % of the drain asked of each head alone. Skips quietly without the gear tables.
    /// </summary>
    [Fact]
    public void The_break_model_gives_the_figures_another_companion_showed_for_the_same_rig()
    {
        var gear = GearCatalog.Default;
        if (gear.IsEmpty) return; // the gear tables are local data, not in git
        MiningModule M(string n) => gear.FindModule(n + " Module")!;
        var helix = gear.FindHead("Helix II Mining Laser")!;
        var rig = new List<HeadSetup>
        {
            new(helix, [M("Rieger-C3"), M("Rieger-C3"), M("XTR-XL")]),
            new(helix, [M("Rieger-C3"), M("Rieger-C3"), M("Focus III")]),
            new(helix, [M("Rieger-C3"), M("XTR-XL"), M("Focus III")]),
        };

        var r = BreakCalc.Evaluate(95129, 86, rig)!;
        Assert.InRange(r.Drain, 19025, 19027);
        Assert.InRange(r.Through, 9577, 9580);
        Assert.Equal([538, 567, 708], r.Heads.Select(h => (int)Math.Round(r.Drain / h.PowerThrough * 100)));
        Assert.Equal(BreakVerdict.No, r.Verdict);
    }
}
