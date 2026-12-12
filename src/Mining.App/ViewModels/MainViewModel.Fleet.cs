using System.Windows.Input;
using Mining.Core.Config;
using Mining.Core.Loadout;

namespace Mining.App.ViewModels;

/// <summary>One owned ship in the fleet lists: "The banana (MOLE)" or just the type.</summary>
public sealed record FleetShipVm(string Id, string DisplayName, string ShipType, bool IsActive)
{
    /// <summary>The drop-downs show the name (the selected item is drawn from its text).</summary>
    public override string ToString() => DisplayName;
}

/// <summary>The fleet: any number of owned ships, including several of one type, each with its own rig and an optional nickname.</summary>
public sealed partial class MainViewModel
{
    private string _newShipType = "";
    private string _newShipName = "";
    private bool _addingShip;
    private ICommand? _showAddShipCommand, _confirmAddShipCommand, _cancelAddShipCommand, _removeActiveShipCommand, _selectShipCommand;

    private static readonly string[] FleetProperties =
    [
        nameof(FleetShips), nameof(ActiveShipId), nameof(HasFleet), nameof(ActiveShipName), nameof(ActiveShipTitle), nameof(ActiveShipType),
        nameof(NewShipType), nameof(NewShipName), nameof(AddingShip), nameof(NotAddingShip),
    ];

    /// <summary>
    /// Makes sure there is a fleet: the saved Loadout (or the first ship in the gear tables) becomes the first ship, and saved ship
    /// types take the gear table's spelling. Only the settings in memory change; it is saved with the next real change, and found
    /// the same way again if that never comes.
    /// </summary>
    private void EnsureFleet()
    {
        Fleet.MatchTypes(_get(), t => _gear.FindShip(t)?.Name);
        Fleet.Migrate(_get(), _gear.Ships.FirstOrDefault()?.Name);
    }

    public IReadOnlyList<FleetShipVm> FleetShips =>
        (_get().Fleet ?? []).Select(f => new FleetShipVm(f.Id, Fleet.DisplayName(f), f.ShipType, f.Id == _get().ActiveShipId)).ToList();

    public bool HasFleet => (_get().Fleet?.Count ?? 0) > 0;

    /// <summary>The active ship's id; setting it makes that ship the active one (its rig becomes the Loadout).</summary>
    public string ActiveShipId
    {
        get => _get().ActiveShipId ?? "";
        set
        {
            if (string.IsNullOrEmpty(value) || value == _get().ActiveShipId) return;
            Change(s => Fleet.Select(s, value));
            AfterFleetChange();
        }
    }

    /// <summary>The active ship's nickname, editable.</summary>
    public string ActiveShipName
    {
        get => Fleet.Active(_get())?.Name ?? "";
        set
        {
            if (Fleet.Active(_get()) is not { } ship || value == ship.Name) return;
            Change(s => Fleet.Rename(s, s.ActiveShipId, value));
            Raise(nameof(ActiveShipName), nameof(ActiveShipTitle), nameof(FleetShips));
        }
    }

    /// <summary>"The banana (MOLE)", or the type alone for an unnamed ship; empty with no ship.</summary>
    public string ActiveShipTitle => Fleet.Active(_get()) is { } ship ? Fleet.DisplayName(ship) : "";

    public string ActiveShipType => Fleet.Active(_get())?.ShipType ?? "";

    /// <summary>The type chosen in the add-ship row (the first gear ship until one is picked).</summary>
    public string NewShipType
    {
        get => LoadoutShips.Contains(_newShipType) ? _newShipType : LoadoutShips.FirstOrDefault() ?? "";
        set { _newShipType = value ?? ""; Raise(); }
    }

    public string NewShipName
    {
        get => _newShipName;
        set { _newShipName = value ?? ""; Raise(); }
    }

    public bool AddingShip => _addingShip;

    public bool NotAddingShip => !_addingShip;

    public ICommand ShowAddShipCommand => _showAddShipCommand ??= new RelayCommand(() =>
    {
        _addingShip = true;
        _newShipName = "";
        Raise(nameof(AddingShip), nameof(NotAddingShip), nameof(NewShipName), nameof(NewShipType));
    });

    public ICommand CancelAddShipCommand => _cancelAddShipCommand ??= new RelayCommand(() =>
    {
        _addingShip = false;
        Raise(nameof(AddingShip), nameof(NotAddingShip));
    });

    public ICommand ConfirmAddShipCommand => _confirmAddShipCommand ??= new RelayCommand(AddShip);

    /// <summary>Adds a ship of the chosen type with the typed nickname and makes it the active one.</summary>
    public void AddShip()
    {
        var type = NewShipType;
        if (string.IsNullOrWhiteSpace(type)) return;
        var name = _newShipName;
        Change(s => Fleet.Add(s, type, name));
        _addingShip = false;
        _newShipName = "";
        AfterFleetChange();
    }

    public ICommand SelectShipCommand => _selectShipCommand ??= new RelayCommand<string>(id => ActiveShipId = id ?? "");

    public ICommand RemoveActiveShipCommand => _removeActiveShipCommand ??= new RelayCommand(RemoveActiveShip);

    /// <summary>Takes the active ship out of the fleet; the first remaining one takes over.</summary>
    public void RemoveActiveShip()
    {
        if (Fleet.Active(_get()) is not { } ship) return;
        Change(s => Fleet.Remove(s, ship.Id));
        AfterFleetChange();
    }

    private string? _logShipType;

    /// <summary>
    /// The ship Game.log says the player is in (its class, "GAMA_Hyun", or the crew channel's name for it): the first time the log
    /// names a ship of a type, a saved ship of that type becomes the active one, or one with stock gear is added. Only a change of
    /// ship type in the log does this, so a ship picked by hand stands until the log names another. A ship with no mining gear in
    /// the table changes nothing, but counts as a change. UI thread.
    /// </summary>
    public void ShipFromLog(string? logClass)
    {
        if (string.IsNullOrWhiteSpace(logClass)) return;
        var type = Fleet.TypeOfLogClass(logClass, _gear.Ships.Select(s => s.Name));
        if (type is null ? _logShipType is null : GearCatalog.SameName(type, _logShipType)) return;
        _logShipType = type;
        if (type is null) return;
        if (GearCatalog.SameName(Fleet.Active(_get())?.ShipType ?? _get().LoadoutShip, type)) return;
        Change(s => Fleet.SelectForType(s, type));
        AfterFleetChange();
        if (Fleet.Active(_get()) is { } now)
            Notify($"Loadout switched to {Fleet.DisplayName(now)}: the game says you are in it.");
    }

    private void AfterFleetChange()
    {
        _editSeat = 0;
        _editSegment = -1;
        _partSearch = "";
        _headSlots = null;
        RaiseLoadout();
        Raise(FleetProperties);
    }
}
