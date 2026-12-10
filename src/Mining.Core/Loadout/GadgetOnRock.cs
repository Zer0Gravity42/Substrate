namespace Mining.Core.Loadout;

/// <summary>
/// Whether a scanned rock's figures already carry the gadget applied in the app. Once a gadget sits on a rock the game's scanner
/// shows the rock with it, so counting it again would lower the resistance twice. Pure.
/// </summary>
public static class GadgetOnRock
{
    /// <summary>The same rock: masses within this share of each other (or 1 kg).</summary>
    public const double MassShare = 0.005;

    /// <summary>How far (resistance points) a read may stand from the expected lowered figure, the panel rounding it.</summary>
    public const double ResistanceSlack = 1.0;

    /// <summary>
    /// True when the rock read (<paramref name="massKg"/>, <paramref name="resistancePct"/> as the panel shows them) is the one the
    /// gadget was applied to (<paramref name="rememberedMassKg"/>, <paramref name="rememberedResistancePct"/>), with its resistance
    /// now lowered by the gadget: the gadget is on it and in the figures. A gadget that does not change resistance cannot be told.
    /// </summary>
    public static bool InFigures(Gadget? gadget, double massKg, double resistancePct, double? rememberedMassKg, double? rememberedResistancePct)
    {
        if (gadget is not { ResistancePct: not 0 } || rememberedMassKg is not { } m || rememberedResistancePct is not { } r)
            return false;
        if (Math.Abs(massKg - m) > Math.Max(1, MassShare * m))
            return false;
        var lowered = r * (1 + gadget.ResistancePct / 100);
        return Math.Abs(resistancePct - lowered) <= ResistanceSlack && Math.Abs(resistancePct - r) > ResistanceSlack;
    }
}
