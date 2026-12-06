namespace Mining.Core.Config;

/// <summary>
/// One ship the player owns: a type from the gear tables, an optional nickname, and its own rig (the same text rows the
/// Loadout settings use: per head seat "head|module|module", then the gadget). Two ships may share a type.
/// </summary>
public sealed class FleetShip
{
    /// <summary>A short random id, unique in the fleet.</summary>
    public string Id { get; set; } = "";

    /// <summary>The nickname, or blank to show the type alone.</summary>
    public string Name { get; set; } = "";

    /// <summary>The gear table's ship name, for example "Argo MOLE".</summary>
    public string ShipType { get; set; } = "";

    /// <summary>One entry per head seat: the head, then its modules, separated by "|" (a blank module is an empty slot).</summary>
    public List<string> Heads { get; set; } = [];

    /// <summary>The gadget on the rock (blank = none).</summary>
    public string Gadget { get; set; } = "";

    public FleetShip Copy() => new() { Id = Id, Name = Name, ShipType = ShipType, Heads = [.. Heads ?? []], Gadget = Gadget };
}
