using Mining.Core.Config;

namespace Mining.Core.Loadout;

/// <summary>
/// The player's ships. The saved <see cref="Settings.LoadoutShip"/>, <see cref="Settings.LoadoutHeads"/> and
/// <see cref="Settings.LoadoutGadget"/> always hold the ACTIVE ship's rig, so everything that already reads them (the break
/// verdict, the overlay, the reader's choice of HUD) keeps working; the fleet is where each ship's own rig is kept while another is
/// active. Pure functions on a <see cref="Settings"/>; the caller saves.
/// </summary>
public static class Fleet
{
    /// <summary>The longest nickname kept.</summary>
    public const int MaxNameLength = 40;

    /// <summary>The ship type without its maker: "Argo MOLE" becomes "MOLE". A single word stays as it is.</summary>
    public static string ShortType(string? shipType)
    {
        var t = (shipType ?? "").Trim();
        var space = t.IndexOf(' ');
        return space > 0 && space < t.Length - 1 ? t[(space + 1)..].Trim() : t;
    }

    /// <summary>"The banana (MOLE)" style: the nickname first, the type after it in brackets; the full type name when there is no nickname.</summary>
    public static string DisplayName(FleetShip ship)
    {
        ArgumentNullException.ThrowIfNull(ship);
        var name = (ship.Name ?? "").Trim();
        return name.Length == 0 ? ship.ShipType ?? "" : $"{name} ({ShortType(ship.ShipType)})";
    }

    /// <summary>The active ship, or null when the fleet is empty.</summary>
    public static FleetShip? Active(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Fleet?.FirstOrDefault(f => f.Id == s.ActiveShipId);
    }

    /// <summary>
    /// Makes sure the fleet exists. A fleet that is empty gets one ship from the saved Loadout (the way it was before ships could be
    /// added), or from <paramref name="fallbackType"/> when nothing was saved; a stale active id points at the first ship. Returns
    /// whether anything changed.
    /// </summary>
    public static bool Migrate(Settings s, string? fallbackType)
    {
        ArgumentNullException.ThrowIfNull(s);
        s.Fleet ??= [];
        var changed = false;
        if (s.Fleet.Count == 0)
        {
            var type = !string.IsNullOrWhiteSpace(s.LoadoutShip) ? s.LoadoutShip : fallbackType;
            if (string.IsNullOrWhiteSpace(type)) return false;
            s.Fleet.Add(new FleetShip { Id = NewId(s), ShipType = type, Heads = [.. s.LoadoutHeads ?? []], Gadget = s.LoadoutGadget ?? "" });
            s.ActiveShipId = s.Fleet[0].Id;
            Load(s, s.Fleet[0]);
            return true;
        }
        if (s.Fleet.All(f => f.Id != s.ActiveShipId))
        {
            s.ActiveShipId = s.Fleet[0].Id;
            Load(s, s.Fleet[0]);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Gives every saved ship type the gear table's own spelling (<paramref name="tableName"/> returns it, or null for a type the
    /// table lacks, which is left alone). Returns whether anything changed.
    /// </summary>
    public static bool MatchTypes(Settings s, Func<string?, string?> tableName)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(tableName);
        var changed = false;
        if (tableName(s.LoadoutShip) is { } loadout && loadout != s.LoadoutShip)
        {
            s.LoadoutShip = loadout;
            changed = true;
        }
        foreach (var ship in s.Fleet ?? [])
        {
            if (tableName(ship.ShipType) is { } type && type != ship.ShipType)
            {
                ship.ShipType = type;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Adds a ship of the given type with the given nickname, makes it the active one, and returns it.</summary>
    public static FleetShip Add(Settings s, string shipType, string? name)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (string.IsNullOrWhiteSpace(shipType)) throw new ArgumentException("A ship needs a type.", nameof(shipType));
        s.Fleet ??= [];
        StoreActive(s);
        var ship = new FleetShip { Id = NewId(s), Name = Clean(name), ShipType = shipType.Trim() };
        s.Fleet.Add(ship);
        s.ActiveShipId = ship.Id;
        Load(s, ship);
        return ship;
    }

    /// <summary>Makes a ship the active one: the one being left keeps its rig first. False when the id is unknown.</summary>
    public static bool Select(Settings s, string? id)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ship = s.Fleet?.FirstOrDefault(f => f.Id == id);
        if (ship is null) return false;
        if (ship.Id != s.ActiveShipId) StoreActive(s);
        s.ActiveShipId = ship.Id;
        Load(s, ship);
        return true;
    }

    /// <summary>
    /// The gear table's ship type that a ship from Game.log names, as a class ("GAMA_Hyun") or as the crew channel's name ("Gatac
    /// Hyun"), both "Gatac Hyūn": the type whose name without its
    /// maker is one or more whole parts of the class, accents ignored. Null for a ship the table does not have (a scout, a hauler).
    /// </summary>
    public static string? TypeOfLogClass(string? logClass, IEnumerable<string> shipTypes)
    {
        ArgumentNullException.ThrowIfNull(shipTypes);
        if (string.IsNullOrWhiteSpace(logClass)) return null;
        var parts = "_" + GearCatalog.Plain(logClass).Replace(' ', '_') + "_";
        return shipTypes.FirstOrDefault(t => GearCatalog.Plain(ShortType(t)).Replace(' ', '_') is { Length: > 0 } model
            && parts.Contains("_" + model + "_", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Makes a ship of <paramref name="shipType"/> the active one, for the ship the game says the player is in: nothing when the
    /// active ship is already of that type, else the first saved ship of it, else a new one with the type's stock gear. The ship
    /// being left keeps its rig. Returns whether the active ship changed.
    /// </summary>
    public static bool SelectForType(Settings s, string? shipType)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (string.IsNullOrWhiteSpace(shipType)) return false;
        if (GearCatalog.SameName(Active(s)?.ShipType ?? s.LoadoutShip, shipType)) return false;
        if (s.Fleet?.FirstOrDefault(f => GearCatalog.SameName(f.ShipType, shipType)) is { } saved)
            return Select(s, saved.Id);
        Add(s, shipType, null);
        return true;
    }

    /// <summary>Takes a ship out. When it was the active one the first remaining ship takes over; with none left the Loadout is cleared.</summary>
    public static bool Remove(Settings s, string? id)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ship = s.Fleet?.FirstOrDefault(f => f.Id == id);
        if (ship is null) return false;
        var wasActive = ship.Id == s.ActiveShipId;
        s.Fleet!.Remove(ship);
        if (!wasActive) return true;
        if (s.Fleet.Count > 0)
        {
            s.ActiveShipId = s.Fleet[0].Id;
            Load(s, s.Fleet[0]);
        }
        else
        {
            s.ActiveShipId = "";
            s.LoadoutShip = "";
            s.LoadoutHeads = [];
            s.LoadoutGadget = "";
        }
        return true;
    }

    /// <summary>Sets a ship's nickname (blank clears it). False when the id is unknown.</summary>
    public static bool Rename(Settings s, string? id, string? name)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ship = s.Fleet?.FirstOrDefault(f => f.Id == id);
        if (ship is null) return false;
        ship.Name = Clean(name);
        return true;
    }

    /// <summary>Gives the active ship another type: its heads go back to the type's defaults.</summary>
    public static bool ChangeType(Settings s, string shipType)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (Active(s) is not { } ship || string.IsNullOrWhiteSpace(shipType)) return false;
        ship.ShipType = shipType.Trim();
        ship.Heads = [];
        Load(s, ship);
        return true;
    }

    /// <summary>Copies the Loadout settings (the active ship's live rig) into the active fleet ship.</summary>
    public static void StoreActive(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (Active(s) is not { } ship) return;
        ship.ShipType = string.IsNullOrWhiteSpace(s.LoadoutShip) ? ship.ShipType : s.LoadoutShip;
        ship.Heads = [.. s.LoadoutHeads ?? []];
        ship.Gadget = s.LoadoutGadget ?? "";
    }

    private static void Load(Settings s, FleetShip ship)
    {
        s.LoadoutShip = ship.ShipType;
        s.LoadoutHeads = [.. ship.Heads ?? []];
        s.LoadoutGadget = ship.Gadget ?? "";
    }

    private static string Clean(string? name)
    {
        var t = (name ?? "").Trim();
        return t.Length > MaxNameLength ? t[..MaxNameLength].TrimEnd() : t;
    }

    private static string NewId(Settings s)
    {
        string id;
        do { id = Guid.NewGuid().ToString("N")[..8]; } while (s.Fleet!.Any(f => f.Id == id));
        return id;
    }
}
