using System.Globalization;
using System.Windows.Input;
using Mining.App.Views;
using Mining.Core.Loadout;

namespace Mining.App.ViewModels;

/// <summary>A head seat's marker on the ship picture. X and Y are in the picture's 1000 x 560 box (the marker's centre).</summary>
public sealed record SeatMarkerVm(string Number, string Seat, string Head, string Modules, double X, double Y, bool IsSelected, ICommand Select)
{
    public double Left => X - 22;
    public double Top => Y - 22;
}

/// <summary>One stat of the selected head: its own value, and the value with the fitted modules.</summary>
public sealed record StatRowVm(string Label, string Base, string Final, bool Changed);

/// <summary>A button picking what the parts list shows: the head, or one of its module slots.</summary>
public sealed record EditSegmentVm(string Label, string Value, bool IsSelected, ICommand Select);

/// <summary>One choice in the parts list.</summary>
/// <summary>One laser or module in the parts list. Ups and Downs are its arrows, as a gadget's are on its button.</summary>
public sealed record PartRowVm(string Name, string Line, bool IsFitted, ICommand Pick,
    IReadOnlyList<GadgetEffect>? Ups = null, IReadOnlyList<GadgetEffect>? Downs = null)
{
    public IReadOnlyList<GadgetEffect> Ups { get; } = Ups ?? [];
    public IReadOnlyList<GadgetEffect> Downs { get; } = Downs ?? [];
}

/// <summary>The ship editor page: the ship from above with a marker on each head seat, the stats, and the parts list.</summary>
public sealed partial class MainViewModel
{
    private int _editSeat;
    private int _editSegment = -1; // -1 = the head, 0.. = a module slot

    private static readonly string[] EditorProperties =
    [
        nameof(HasOutline), nameof(OutlineShapes), nameof(OutlineDetail), nameof(OutlineAccent), nameof(SeatMarkers), nameof(EditSeatTitle),
        nameof(EditHeadName), nameof(EditHeadLine), nameof(EditStats), nameof(EditSegments), nameof(EditParts), nameof(HasSeats),
        nameof(EditHeadBonus), nameof(EditHeadBonusInvalid), nameof(PartSearch), nameof(PartSearchHint), nameof(PartSearchNoMatch),
    ];

    private string _partSearch = "";

    /// <summary>What was typed in the parts list's search box. Every word has to be in the part's name; it starts empty for each seat and slot.</summary>
    public string PartSearch
    {
        get => _partSearch;
        set
        {
            var text = value ?? "";
            if (_partSearch == text) return;
            _partSearch = text;
            Raise(nameof(PartSearch), nameof(EditParts), nameof(PartSearchNoMatch));
        }
    }

    /// <summary>What the search box is for: the lasers of the seat, or the modules of the slot.</summary>
    public string PartSearchHint
    {
        get
        {
            _ = EditSlot; // keeps the selected slot inside the seat's slots
            return _editSegment == -1 ? "Search lasers" : "Search modules";
        }
    }

    /// <summary>Something was typed and no part matches it.</summary>
    public bool PartSearchNoMatch => _partSearch.Trim().Length > 0 && EditParts.Count == 0;

    private bool MatchesSearch(string fullName, string shortName) =>
        _partSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => fullName.Contains(word, StringComparison.OrdinalIgnoreCase) || shortName.Contains(word, StringComparison.OrdinalIgnoreCase));

    private ShipOutline? Outline => ShipArt.For(ActiveShipType);

    public bool HasOutline => Outline is not null;

    /// <summary>The hull's shapes, back to front.</summary>
    public IReadOnlyList<string> OutlineShapes => Outline?.BodyShapes ?? [];

    public string OutlineDetail => Outline?.Detail ?? "M 0 0";

    public string OutlineAccent => Outline?.Accent ?? "M 0 0";

    public bool HasSeats => HeadSlots.Count > 0;

    private HeadSlotVm? EditSlot
    {
        get
        {
            var slots = HeadSlots;
            if (slots.Count == 0) return null;
            _editSeat = Math.Clamp(_editSeat, 0, slots.Count - 1);
            _editSegment = Math.Clamp(_editSegment, -1, slots[_editSeat].ModuleSlots.Count - 1);
            return slots[_editSeat];
        }
    }

    private static string ShortHead(string head) =>
        head.EndsWith(" Mining Laser", StringComparison.OrdinalIgnoreCase) ? head[..^" Mining Laser".Length] : head;

    private static string ShortModule(string module) =>
        module.EndsWith(" Module", StringComparison.OrdinalIgnoreCase) ? module[..^" Module".Length] : module;

    /// <summary>One marker per head seat, on the outline's place for it (spread down the picture when the ship has no outline).</summary>
    public IReadOnlyList<SeatMarkerVm> SeatMarkers
    {
        get
        {
            var slots = HeadSlots;
            _ = EditSlot;
            var seats = Outline?.Seats;
            return slots.Select((slot, i) =>
            {
                var (x, y) = seats is not null && i < seats.Count ? seats[i] : (100.0, 280.0 + (i - (slots.Count - 1) / 2.0) * 90);
                var used = slot.ModuleSlots.Count(m => m.Selected != NoneChoice);
                var index = i;
                return new SeatMarkerVm((i + 1).ToString(Inv), slot.Seat, ShortHead(slot.Head), $"{used} of {slot.ModuleSlots.Count} modules", x, y,
                    i == _editSeat, new RelayCommand(() => SelectSeat(index)));
            }).ToList();
        }
    }

    public string EditSeatTitle => EditSlot is { } slot ? $"{_editSeat + 1} · {slot.Seat}".ToUpperInvariant() : "";

    public string EditHeadName => EditSlot is { } slot ? ShortHead(slot.Head) : "";

    public string EditHeadLine
    {
        get
        {
            if (EditSlot is not { } slot || _gear.FindHead(slot.Head) is not { } head) return "";
            return $"{head.MaxPower.ToString("N0", Inv)} power · {Signed(head.ResistancePct)} % resistance · {head.ModuleSlots.ToString(Inv)} module " + (head.ModuleSlots == 1 ? "slot" : "slots");
        }
    }

    /// <summary>The crafted laser-power bonus of the selected seat, as typed: "+21.72", or blank when there is none.</summary>
    public string EditHeadBonus
    {
        get => EditSlot is { BonusPct: not 0 } slot ? slot.BonusPct.ToString("+0.##;-0.##", Inv) : "";
        set => SetEditHeadBonus(value);
    }

    /// <summary>True after a typed bonus was refused (not a number, or outside the range); the box shows it in red.</summary>
    public bool EditHeadBonusInvalid { get; private set; }

    /// <summary>The bonus the game allows is about −36 to +44 %; the wider bound only catches typos.</summary>
    public const double MaxBonusPct = 50;

    /// <summary>
    /// Takes the bonus typed into the seat's box (on leaving the box). Blank is no bonus; a trailing % and a decimal comma are
    /// accepted. A value outside ±<see cref="MaxBonusPct"/>, or text that is not a number, is refused and nothing is saved.
    /// </summary>
    public void SetEditHeadBonus(string? text)
    {
        if (EditSlot is not { } slot) return;
        var t = (text ?? "").Trim().TrimEnd('%').Trim().Replace(',', '.');
        var ok = true;
        double value = 0;
        if (t.Length > 0)
            ok = double.TryParse(t, NumberStyles.Float, Inv, out value) && double.IsFinite(value) && Math.Abs(value) <= MaxBonusPct;
        EditHeadBonusInvalid = !ok;
        if (ok)
        {
            slot.BonusPct = value;
            OnLoadoutChanged();
            // Only an accepted value refreshes the box, so a refused entry stays on screen for correcting.
            Raise(nameof(EditHeadBonus), nameof(EditStats));
        }
        Raise(nameof(EditHeadBonusInvalid));
    }

    /// <summary>The selected head's power, resistance and ranges: its own, and with the fitted modules.</summary>
    public IReadOnlyList<StatRowVm> EditStats
    {
        get
        {
            if (EditSlot is not { } slot || _gear.FindHead(slot.Head) is not { } head) return [];
            var modules = slot.ModuleSlots.Select(m => _gear.FindModule(m.Selected)).OfType<MiningModule>().ToList();
            var setup = new HeadSetup(head, modules, slot.BonusPct);
            var finalResistance = (setup.ResistanceFactor - 1) * 100;
            return
            [
                new("POWER", head.MaxPower.ToString("N0", Inv), setup.Power.ToString("N0", Inv), Math.Abs(setup.Power - head.MaxPower) > 0.5),
                new("RESISTANCE", Signed(head.ResistancePct) + " %", Signed(Math.Round(finalResistance, 1)) + " %", Math.Abs(finalResistance - head.ResistancePct) > 0.05),
                new("OPTIMAL RANGE", head.OptimalRange.ToString("0.#", Inv) + " m", head.OptimalRange.ToString("0.#", Inv) + " m", false),
                new("MAX RANGE", head.MaxRange.ToString("0.#", Inv) + " m", head.MaxRange.ToString("0.#", Inv) + " m", false),
            ];
        }
    }

    /// <summary>The buttons above the parts list: the head, then each module slot of it.</summary>
    public IReadOnlyList<EditSegmentVm> EditSegments
    {
        get
        {
            if (EditSlot is not { } slot) return [];
            var list = new List<EditSegmentVm>
            {
                new("HEAD", ShortHead(slot.Head), _editSegment == -1, new RelayCommand(() => SelectSegment(-1))),
            };
            for (var k = 0; k < slot.ModuleSlots.Count; k++)
            {
                var slotIndex = k;
                var chosen = slot.ModuleSlots[k].Selected;
                list.Add(new EditSegmentVm("MODULE " + (k + 1).ToString(Inv), chosen == NoneChoice ? "Empty" : ShortModule(chosen), _editSegment == k,
                    new RelayCommand(() => SelectSegment(slotIndex))));
            }
            return list;
        }
    }

    /// <summary>The choices for the selected part: the heads the seat takes, or the modules.</summary>
    public IReadOnlyList<PartRowVm> EditParts
    {
        get
        {
            if (EditSlot is not { } slot) return [];
            if (_editSegment == -1)
            {
                return slot.HeadOptions.Where(name => MatchesSearch(name, ShortHead(name))).Select(name =>
                {
                    var head = _gear.FindHead(name);
                    var line = head is null ? "" : $"{head.MaxPower.ToString("N0", Inv)} power · {Signed(head.ResistancePct)} % resistance · {head.ModuleSlots.ToString(Inv)} module " + (head.ModuleSlots == 1 ? "slot" : "slots");
                    var arrows = head is null ? [] : GadgetEffects.ForHead(head);
                    return new PartRowVm(ShortHead(name), line, name == slot.Head, new RelayCommand(() => ChoosePart(name)),
                        arrows.Where(e => e.Up).ToList(), arrows.Where(e => !e.Up).ToList());
                }).ToList();
            }
            var current = slot.ModuleSlots[_editSegment].Selected;
            // Empty first, then the modules A to Z; the search narrows them.
            return slot.ModuleSlots[_editSegment].Options
                .OrderBy(name => name == NoneChoice ? 0 : 1).ThenBy(name => ShortModule(name), StringComparer.OrdinalIgnoreCase)
                .Where(name => MatchesSearch(name, name == NoneChoice ? "Empty" : ShortModule(name))).Select(name =>
            {
                var module = _gear.FindModule(name);
                var line = module is null ? "Leave the slot empty" : ModuleLine(module);
                var arrows = module is null ? [] : GadgetEffects.ForModule(module);
                return new PartRowVm(name == NoneChoice ? "Empty" : ShortModule(name), line, name == current, new RelayCommand(() => ChoosePart(name)),
                    arrows.Where(e => e.Up).ToList(), arrows.Where(e => !e.Up).ToList());
            }).ToList();
        }
    }

    private static string ModuleLine(MiningModule m)
    {
        var bits = new List<string>();
        if (Math.Abs(m.PowerMultiplier - 1) > 0.0001) bits.Add($"×{m.PowerMultiplier.ToString("0.##", Inv)} power");
        if (Math.Abs(m.ResistancePct) > 0.0001) bits.Add($"{Signed(m.ResistancePct)} % resistance");
        if (m.Uses is { } uses) bits.Add($"{uses.ToString(Inv)} uses");
        var kind = string.IsNullOrWhiteSpace(m.Kind) ? "" : char.ToUpperInvariant(m.Kind[0]) + m.Kind[1..];
        return bits.Count == 0 ? kind : (kind.Length > 0 ? kind + " · " : "") + string.Join(" · ", bits);
    }

    /// <summary>Selects a head seat (its marker was clicked); the parts list shows its head.</summary>
    public void SelectSeat(int index)
    {
        _editSeat = index;
        _editSegment = -1;
        _partSearch = "";
        EditHeadBonusInvalid = false;
        Raise(EditorProperties);
    }

    /// <summary>Picks what the parts list shows: -1 for the head, 0.. for a module slot.</summary>
    public void SelectSegment(int segment)
    {
        _editSegment = segment;
        _partSearch = "";
        Raise(nameof(EditSegments), nameof(EditParts), nameof(PartSearch), nameof(PartSearchHint), nameof(PartSearchNoMatch));
    }

    private void ChoosePart(string name)
    {
        if (EditSlot is not { } slot) return;
        _partSearch = "";
        if (_editSegment == -1) slot.Head = name;
        else slot.ModuleSlots[_editSegment].Selected = name;
        Raise(EditorProperties);
    }
}
