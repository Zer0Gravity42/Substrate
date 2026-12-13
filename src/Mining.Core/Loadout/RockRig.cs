using Mining.Core.Config;
using Mining.Core.Reading;

namespace Mining.Core.Loadout;

/// <summary>
/// The rig on the player's ship, as saved in settings, and the break verdict for a scanned rock against it. The Loadout page
/// and the overlay both use this, so they can never disagree about the same ship.
/// </summary>
public static class RockRig
{
    /// <summary>
    /// One <see cref="HeadSetup"/> per head seat of the saved ship, in seat order. A seat with no saved head takes the seat's
    /// default; a module slot with no saved module is empty. Empty when the ship is not known to the gear tables.
    /// </summary>
    public static IReadOnlyList<HeadSetup> Setups(Settings s, GearCatalog gear) => Seats(s, gear).Select(seat => seat.Setup).ToList();

    /// <summary>The seat label for each entry of <see cref="Setups"/>, in the same order (for example "Left" and "Right").</summary>
    public static IReadOnlyList<string> SeatLabels(Settings s, GearCatalog gear) => Seats(s, gear).Select(seat => seat.Label).ToList();

    private static List<(string Label, HeadSetup Setup)> Seats(Settings s, GearCatalog gear)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(gear);
        if (gear.FindShip(s.LoadoutShip) is not { } ship)
            return [];
        var saved = s.LoadoutHeads ?? [];
        var setups = new List<(string Label, HeadSetup Setup)>();
        for (var i = 0; i < ship.Seats.Count; i++)
        {
            var seat = ship.Seats[i];
            var entry = i < saved.Count && string.Equals(s.LoadoutShip, ship.Name, StringComparison.OrdinalIgnoreCase)
                ? RigEntry.Parse(saved[i])
                : RigEntry.Parse(null);
            var headName = entry.Head.Length > 0 ? entry.Head : seat.DefaultHead ?? "";
            if (gear.FindHead(headName) is not { } head)
                continue;
            var modules = new List<MiningModule>();
            for (var m = 0; m < head.ModuleSlots && m < entry.Modules.Count; m++)
            {
                if (gear.FindModule(entry.Modules[m]) is { } module)
                    modules.Add(module);
            }
            setups.Add((SeatNames.Label(seat.Name, ship.Seats.Count, i), new HeadSetup(head, modules, entry.BonusPct)));
        }
        return setups;
    }

    /// <summary>
    /// The verdict for a scanned rock against the saved rig and gadget, or null when the rock has no mass or resistance read or
    /// there is no rig. The scanner's resistance can already include the first head's factor (<see cref="Settings.ScanIncludesHead"/>);
    /// it is divided back out first.
    /// </summary>
    public static BreakResult? Verdict(PanelReading reading, Settings s, GearCatalog gear) => Plan(reading, s, gear)?.Result;

    /// <summary>
    /// The verdict and the heads that make it, under the saved break mode (solo or crew) and active-module setting. Null under
    /// the same conditions as <see cref="Verdict"/>.
    /// </summary>
    public static BreakPlan? Plan(PanelReading reading, Settings s, GearCatalog gear)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var setups = Setups(s, gear);
        if (reading.MassKg is not { } mass || reading.ResistancePct is not { } resistance || setups.Count == 0)
            return null;
        // A gadget the panel already shows the rock with is not counted again.
        var gadget = gear.FindGadget(s.LoadoutGadget);
        if (GadgetOnRock.InFigures(gadget, mass, resistance, s.LoadoutGadgetRockMassKg, s.LoadoutGadgetRockResistancePct))
            gadget = null;
        if (s.ScanIncludesHead && setups[0].ResistanceFactor > 0)
            resistance /= setups[0].ResistanceFactor;
        return BreakPlanner.Plan(mass, resistance, setups, gadget, s.BreakMode, s.CountActiveModules, gear.Gadgets);
    }

    /// <summary>
    /// The gadget to put on a scanned rock (<see cref="GadgetAdvisor"/>) under the saved rig and break mode, or null: no rock, rig or
    /// gadgets, or a gadget is already applied (the verdict counts it then, and the panel's figures may already carry it).
    /// </summary>
    public static GadgetAdvice? AdviseGadget(PanelReading reading, Settings s, GearCatalog gear)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (gear.FindGadget(s.LoadoutGadget) is not null)
            return null;
        var setups = Setups(s, gear);
        if (reading.MassKg is not { } mass || reading.ResistancePct is not { } resistance || setups.Count == 0)
            return null;
        if (s.ScanIncludesHead && setups[0].ResistanceFactor > 0)
            resistance /= setups[0].ResistanceFactor;
        return GadgetAdvisor.Advise(mass, resistance, reading.Instability, setups, gear.Gadgets, s.BreakMode, s.CountActiveModules);
    }
}
