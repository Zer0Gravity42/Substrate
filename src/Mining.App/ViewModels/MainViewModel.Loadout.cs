using System.Collections.ObjectModel;
using System.Globalization;
using Mining.Core.Loadout;

namespace Mining.App.ViewModels;

/// <summary>One module slot of a head: the choices (the first is "None") and the pick.</summary>
public sealed class ModuleSlotVm(IReadOnlyList<string> options, string selected, Action changed) : ObservableObject
{
    private string _selected = options.Contains(selected) ? selected : options[0];

    public IReadOnlyList<string> Options { get; } = options;

    public string Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected) return;
            _selected = value;
            Raise();
            changed();
        }
    }
}

/// <summary>One head seat of the ship: which head, and the modules in it.</summary>
public sealed class HeadSlotVm : ObservableObject
{
    private readonly Action<HeadSlotVm> _changed;
    private string _head;

    public HeadSlotVm(string seat, IReadOnlyList<string> headOptions, string head, Action<HeadSlotVm> changed)
    {
        Seat = seat;
        HeadOptions = headOptions;
        _head = headOptions.Contains(head) ? head : headOptions.FirstOrDefault() ?? "";
        _changed = changed;
    }

    public string Seat { get; }
    public IReadOnlyList<string> HeadOptions { get; }

    /// <summary>The crafted laser-power bonus in percent (0 = none). Kept with the head; a new head clears it.</summary>
    public double BonusPct { get; set; }

    /// <summary>Set by the view-model: rebuilt when the head (and so the slot count) changes.</summary>
    public ObservableCollection<ModuleSlotVm> ModuleSlots { get; } = [];

    public string Head
    {
        get => _head;
        set
        {
            if (value is null || value == _head) return;
            _head = value;
            Raise();
            _changed(this);
        }
    }
}

/// <summary>The Loadout page: the ship's heads and modules, the rock (from the scanner or typed), and the break verdict.</summary>
public sealed partial class MainViewModel
{
    private const string NoneChoice = "None";

    private GearCatalog _gear = GearCatalog.Default;
    private string _rockMassText = "";
    private string _rockResistanceText = "";
    private bool _followScan = true;
    private bool _loadingLoadout;

    /// <summary>The gear tables; the app's own by default.</summary>
    public GearCatalog Gear
    {
        get => _gear;
        set { _gear = value ?? GearCatalog.Empty; _headSlots = null; EnsureFleet(); RaiseLoadout(); Raise(FleetProperties); }
    }

    public bool HasGear => !_gear.IsEmpty;

    public string GearNote => HasGear ? (_gear.Source ?? "") : "The mining gear tables are not in this build yet.";

    public IReadOnlyList<string> LoadoutShips => _gear.Ships.Select(s => s.Name).ToList();

    public string LoadoutShip
    {
        get => _get().LoadoutShip is { Length: > 0 } s && _gear.FindShip(s) is not null ? s : LoadoutShips.FirstOrDefault() ?? "";
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == LoadoutShip) return;
            Change(s => { if (!Fleet.ChangeType(s, value)) { s.LoadoutShip = value; s.LoadoutHeads = []; } });
            _headSlots = null;
            RaiseLoadout();
            Raise(FleetProperties);
        }
    }

    private IReadOnlyList<HeadSlotVm>? _headSlots;

    public IReadOnlyList<HeadSlotVm> HeadSlots
    {
        get
        {
            if (_headSlots is null) BuildHeadSlots();
            return _headSlots!;
        }
    }

    public IReadOnlyList<string> GadgetOptions => [NoneChoice, .. _gear.Gadgets.Select(g => g.Name)];

    public string LoadoutGadget
    {
        get => _get().LoadoutGadget is { Length: > 0 } g && _gear.FindGadget(g) is not null ? g : NoneChoice;
        set
        {
            var v = value == NoneChoice || string.IsNullOrWhiteSpace(value) ? "" : value;
            if (v == _get().LoadoutGadget) return;
            // The rock as the panel shows it now, before the gadget goes on: read later with its resistance lowered by the gadget,
            // the panel already counts it (GadgetOnRock).
            var rock = v.Length > 0 ? _lastPanel?.Reading : null;
            Change(s =>
            {
                s.LoadoutGadget = v;
                s.LoadoutGadgetRockMassKg = rock?.MassKg;
                s.LoadoutGadgetRockResistancePct = rock?.ResistancePct;
                Fleet.StoreActive(s);
            });
            Raise(nameof(LoadoutGadget));
            RaiseLoadout();
        }
    }

    public string RockMassText
    {
        get => _rockMassText;
        set { _rockMassText = value ?? ""; _followScan = false; Raise(); Raise(nameof(FollowScan)); RaiseLoadout(); }
    }

    public string RockResistanceText
    {
        get => _rockResistanceText;
        set { _rockResistanceText = value ?? ""; _followScan = false; Raise(); Raise(nameof(FollowScan)); RaiseLoadout(); }
    }

    /// <summary>The rock boxes follow the scanner's last valid rock panel; typing in a box turns it off.</summary>
    public bool FollowScan
    {
        get => _followScan;
        set
        {
            if (_followScan == value) return;
            _followScan = value;
            if (value) TakeRockFromScan();
            Raise();
            RaiseLoadout();
        }
    }

    /// <summary>The resistance on the scanner already includes my head's factor, so it is divided back out (the scanner colours it green or red then).</summary>
    public bool ScanIncludesHead
    {
        get => _get().ScanIncludesHead;
        set { Change(s => s.ScanIncludesHead = value); Raise(); RaiseLoadout(); }
    }

    /// <summary>The break verdict looks at the best single head (solo). The radio pair on the Settings page binds to these two.</summary>
    public bool BreakSolo
    {
        get => _get().BreakMode == BreakMode.Solo;
        set { if (value) SetBreakMode(BreakMode.Solo); }
    }

    /// <summary>The break verdict looks at the heads needed together (the whole crew).</summary>
    public bool BreakCrew
    {
        get => _get().BreakMode == BreakMode.Crew;
        set { if (value) SetBreakMode(BreakMode.Crew); }
    }

    /// <summary>Counts active modules (Surge and the like) as fired in the break verdict.</summary>
    public bool CountActiveModules
    {
        get => _get().CountActiveModules;
        set { Change(s => s.CountActiveModules = value); Raise(); RaiseLoadout(); }
    }

    private void SetBreakMode(BreakMode mode)
    {
        Change(s => s.BreakMode = mode);
        Raise(nameof(BreakSolo), nameof(BreakCrew));
        RaiseLoadout();
    }

    private void TakeRockFromScan()
    {
        if (_lastPanel is not { } p || !p.Validation.IsValid) return;
        if (p.Reading.MassKg is { } m) _rockMassText = m.ToString("0.#", Inv);
        if (p.Reading.ResistancePct is { } r) _rockResistanceText = r.ToString("0.#", Inv);
        Raise(nameof(RockMassText), nameof(RockResistanceText));
    }

    private IReadOnlyList<HeadSetup> CurrentSetups()
    {
        var list = new List<HeadSetup>();
        foreach (var slot in HeadSlots)
        {
            if (_gear.FindHead(slot.Head) is not { } head) continue;
            var modules = slot.ModuleSlots.Select(m => _gear.FindModule(m.Selected)).OfType<MiningModule>().ToList();
            list.Add(new HeadSetup(head, modules, slot.BonusPct));
        }
        return list;
    }

    private BreakPlan? _plan;

    /// <summary>The verdict of the last computation, or null when there is none.</summary>
    private BreakResult? _break => _plan?.Result;

    /// <summary>Works out the verdict for the rock in the boxes and the rig on the page.</summary>
    private BreakPlan? Compute() => Compute(_gear.FindGadget(LoadoutGadget));

    private BreakPlan? Compute(Gadget? gadget)
    {
        var mass = TryNumber(_rockMassText);
        var res = TryNumber(_rockResistanceText);
        var setups = CurrentSetups();
        if (mass is null || res is null || setups.Count == 0) return null;
        var s = _get();
        if (GadgetOnRock.InFigures(gadget, mass.Value, res.Value, s.LoadoutGadgetRockMassKg, s.LoadoutGadgetRockResistancePct))
            gadget = null; // the rock in the boxes already carries it
        if (s.ScanIncludesHead && setups[0].ResistanceFactor > 0)
            res /= setups[0].ResistanceFactor;
        return BreakPlanner.Plan(mass.Value, res.Value, setups, gadget, s.BreakMode, s.CountActiveModules);
    }

    /// <summary>The gadget advice for the rock in the boxes, with the rock's own resistance it was worked out on; null without one.</summary>
    private (GadgetAdvice Advice, double Resistance)? AdviseGadget()
    {
        var mass = TryNumber(_rockMassText);
        var res = TryNumber(_rockResistanceText);
        var setups = CurrentSetups();
        if (mass is null || res is null || setups.Count == 0) return null;
        var s = _get();
        if (s.ScanIncludesHead && setups[0].ResistanceFactor > 0)
            res /= setups[0].ResistanceFactor;
        return GadgetAdvisor.Advise(mass.Value, res.Value, _lastPanel?.Reading.Instability, setups, _gear.Gadgets, s.BreakMode, s.CountActiveModules) is { } advice
            ? (advice, res.Value)
            : null;
    }

    private static double? TryNumber(string text) =>
        double.TryParse(text.Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    public string VerdictText => _break?.Verdict switch
    {
        BreakVerdict.Yes => "CAN BREAK",
        BreakVerdict.No => "CANNOT BREAK",
        BreakVerdict.Unsure => "UNSURE",
        _ => "—",
    };

    /// <summary>For the verdict's colour: Good, Bad, Unsure or None.</summary>
    public string VerdictLevel => _break?.Verdict switch
    {
        BreakVerdict.Yes => "Good",
        BreakVerdict.No => "Bad",
        BreakVerdict.Unsure => "Unsure",
        _ => "None",
    };

    public string VerdictHint => _break is not null ? "" : !HasGear ? "" : HeadSlots.Count == 0 ? "Pick a ship." : "Enter the rock's mass and resistance, or point the scanner at one.";

    /// <summary>The throttle a head holds to break the rock, as the card's own line (empty when the rock cannot be broken).</summary>
    public string StableLaserText => _break is { CanBreak: true, HoldPercent: { } h }
        ? $"Estimated stable laser power: {Math.Min(100, h).ToString("0", Inv)} %."
        : "";

    public IReadOnlyList<string> VerdictLines
    {
        get
        {
            if (_break is not { } b) return [];
            var who = b.Heads.Count == 1 ? (HeadSlots.Count > 1 ? "one head gets" : "your head gets") : "your heads get";
            var lines = new List<string>
            {
                b.Through <= 0
                    ? $"The rock drains {b.Drain.ToString("N0", Inv)} power a second, and its resistance stops every head: no power gets through."
                    : $"The rock drains {b.Drain.ToString("N0", Inv)} power a second; {who} {b.Through.ToString("N0", Inv)} through.",
            };
            if (b.Heads.Count > 1 && b.Through > 0)
                lines.Add(string.Join(" + ", b.Heads.Select(h => h.PowerThrough.ToString("N0", Inv))) + " through, head by head.");
            if (b.CanBreak || b.Through >= b.Drain)
                lines.Add(b.HoldPercent is { } h ? HoldLine(h) : "");
            else if (b.HeadsNeeded is not { } n)
                lines.Add("No head of yours gets through this rock's resistance.");
            else if (_plan?.Mode == BreakMode.Solo && n > 1 && n <= HeadSlots.Count)
                lines.Add($"One head is not enough: {n.ToString(Inv)} like your best one would break it (switch to Whole crew).");
            else
                lines.Add($"It would take {n.ToString(Inv)} heads like your best one.");
            if (b.LinearCanBreak != (b.Through >= b.Drain))
                lines.Add(BreakWording.UnsureExplanation);
            if (_plan?.WithoutActive is { } without)
                lines.Add(without.CanBreak && without.HoldPercent is { } wh
                    ? $"Without active modules: hold near {Math.Min(100, wh).ToString("0", Inv)} %."
                    : "Without active modules it cannot break this rock.");
            return lines.Where(l => l.Length > 0).ToList();
        }
    }

    /// <summary>
    /// Where to hold the throttle, and what distance does to it: the hold stands inside the picked heads' optimal range and rises
    /// to full power at <see cref="BreakPlan.HoldsTo"/>. A rock under the laser's lowest throttle says where to back off to instead.
    /// </summary>
    private const string FalloffEstimate = "How power falls off with distance is an estimate.";

    private string HoldLine(double hold)
    {
        var pct = Math.Min(100, hold).ToString("0", Inv);
        if (_plan is not { } plan)
            return $"Hold the throttle near {pct} %.";
        if (plan.BackOff is { } back)
        {
            var under = $"At full power it needs only {pct} %, under this laser's {Math.Round(back.FloorPct).ToString("0", Inv)} % minimum, "
                + "so up close the charge climbs on its own";
            return back.Metres is { } m
                ? $"{under}. Back off to about {Math.Round(m).ToString("0", Inv)} m and hold near {back.ThrottlePct.ToString("0", Inv)} %. {FalloffEstimate}"
                : $"{under}, and only the last metres of its reach would bring it down. {FalloffEstimate}";
        }
        var setups = CurrentSetups();
        if (plan.HoldsTo is not { } to || plan.Seats.Any(i => i >= setups.Count))
            return $"Hold the throttle near {pct} %.";
        var inside = plan.Seats.Min(i => setups[i].Head.OptimalRange);
        return $"Hold the throttle near {pct} % inside {inside.ToString("0", Inv)} m; further off it needs more, "
            + $"up to full power at about {Math.Floor(to).ToString("0", Inv)} m. {FalloffEstimate}";
    }

    /// <summary>A ship with two or three numbered head seats names them by where they are: Left and Right, or Left, Right and Middle.</summary>
    internal static string SeatLabel(string name, int seatCount, int index) => SeatNames.Label(name, seatCount, index);


    private void BuildHeadSlots()
    {
        _loadingLoadout = true;
        try
        {
            var slots = new List<HeadSlotVm>();
            if (_gear.FindShip(LoadoutShip) is { } ship)
            {
                var saved = _get().LoadoutShip == ship.Name ? _get().LoadoutHeads ?? [] : [];
                for (var i = 0; i < ship.Seats.Count; i++)
                {
                    var seat = ship.Seats[i];
                    var entry = RigEntry.Parse(i < saved.Count ? saved[i] : null);
                    var options = _gear.HeadsFor(seat).Select(h => h.Name).ToList();
                    var slot = new HeadSlotVm(SeatLabel(seat.Name, ship.Seats.Count, i), options, entry.Head.Length > 0 ? entry.Head : seat.DefaultHead ?? "", OnHeadChosen)
                    {
                        BonusPct = entry.BonusPct,
                    };
                    FillModuleSlots(slot, entry.Modules);
                    slots.Add(slot);
                }
            }
            _headSlots = slots;
        }
        finally
        {
            _loadingLoadout = false;
        }
        _plan = Compute();
    }

    private void FillModuleSlots(HeadSlotVm slot, IReadOnlyList<string> chosen)
    {
        slot.ModuleSlots.Clear();
        var options = new List<string> { NoneChoice };
        options.AddRange(_gear.Modules.Select(m => m.Name));
        var count = _gear.FindHead(slot.Head)?.ModuleSlots ?? 0;
        for (var i = 0; i < count; i++)
            slot.ModuleSlots.Add(new ModuleSlotVm(options, i < chosen.Count && chosen[i].Length > 0 ? chosen[i] : NoneChoice, OnLoadoutChanged));
    }

    private void OnHeadChosen(HeadSlotVm slot)
    {
        if (_loadingLoadout) return;
        FillModuleSlots(slot, []); // a different head has a different number of slots
        slot.BonusPct = 0; // the crafted bonus belongs to the item it was crafted for
        OnLoadoutChanged();
    }

    private void OnLoadoutChanged()
    {
        if (_loadingLoadout) return;
        var rows = HeadSlots.Select(h => new RigEntry(h.Head, h.ModuleSlots.Select(m => m.Selected == NoneChoice ? "" : m.Selected).ToList(), h.BonusPct).Format()).ToList();
        var ship = LoadoutShip;
        Change(s => { s.LoadoutShip = ship; s.LoadoutHeads = rows; Fleet.StoreActive(s); });
        RaiseLoadout();
    }

    // ---------------------------------------------------------------- reach

    private static readonly double[] ReachSteps = [0, 20, 40, 60, 80];

    /// <summary>The resistance the reach headline speaks of: the rock's when one is in the boxes, else 40 %.</summary>
    private double ReachResistance => TryNumber(_rockResistanceText) is { } r and >= 0 and <= 100 ? r : 40;

    private double Reach(double resistance) =>
        BreakReach.MaxMass(CurrentSetups(), resistance, _get().BreakMode, _gear.FindGadget(LoadoutGadget), _get().CountActiveModules);

    /// <summary>The heaviest rock the loadout breaks at 0, 20, 40, 60 and 80 % resistance; the step nearest the rock's is marked.</summary>
    public IReadOnlyList<ReachCell> ReachCells
    {
        get
        {
            if (CurrentSetups().Count == 0) return [];
            var near = ReachSteps.OrderBy(s => Math.Abs(s - ReachResistance)).First();
            return ReachSteps.Select(s => new ReachCell(s.ToString("0", Inv) + " %", ReachText(Reach(s)), s == near)).ToList();
        }
    }

    public string ReachHeadline
    {
        get
        {
            if (CurrentSetups().Count == 0) return "";
            var r = ReachResistance;
            var max = Reach(r);
            var who = _get().BreakMode == BreakMode.Solo && HeadSlots.Count > 1 ? " with one head" : "";
            return max <= 0
                ? $"Nothing breaks at {r.ToString("0.#", Inv)} % resistance{who}"
                : $"Breaks up to {ReachText(max)} at {r.ToString("0.#", Inv)} % resistance{who}";
        }
    }

    private static string ReachText(double kg) => kg <= 0 ? "—" : (Math.Floor(kg / 100) * 100).ToString("N0", Inv) + " kg";

    private void RaiseLoadout()
    {
        _plan = Compute();
        Raise(nameof(ReachCells), nameof(ReachHeadline));
        Raise(nameof(HasGear), nameof(GearNote), nameof(LoadoutShips), nameof(LoadoutShip), nameof(HeadSlots), nameof(GadgetOptions), nameof(LoadoutGadget),
            nameof(VerdictText), nameof(VerdictLevel), nameof(VerdictHint), nameof(VerdictLines), nameof(StableLaserText),
            nameof(TrainingManufacturerNote), nameof(TrainingNameText),
            nameof(HeadSummaries), nameof(GadgetSummary), nameof(BreakSummary), nameof(VerdictDetails),
            nameof(BreakHeadline), nameof(HeadsFootnote), nameof(BreakReason), nameof(GadgetRows), nameof(GadgetHint));
        Raise(EditorProperties);
    }
}
