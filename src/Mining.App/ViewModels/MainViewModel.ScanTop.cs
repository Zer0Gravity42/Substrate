using System.Windows.Input;
using Mining.Core.Loadout;
using Mining.Core.Logging;
using Mining.Core.Pipeline;

namespace Mining.App.ViewModels;

/// <summary>A laser head seat as one line: where it is, the head with its modules, and how much of the break it would have to do alone.</summary>
public sealed record HeadSummaryRow(string Seat, string Text, string RequiresText);

/// <summary>One step of the Loadout page's reach strip: a resistance, the heaviest rock that breaks at it, and whether it is the rock's.</summary>
public sealed record ReachCell(string ResistanceText, string MassText, bool IsCurrent);

/// <summary>A gadget button: its name and whether it is the one applied to the rock.</summary>
public sealed record GadgetRow(string Name, bool IsApplied, IReadOnlyList<GadgetEffect> Ups, IReadOnlyList<GadgetEffect> Downs);

/// <summary>One ore of the scanned deposit.</summary>
public sealed record DepositRow(string Ore, string QualityText, string PercentText, string ScuText, string ValueText, bool IsInert, bool IsTarget)
{
    /// <summary>Volume and value on one line, with nothing between them when one is missing.</summary>
    public string DetailText => string.Join("  ·  ", new[] { ScuText, ValueText }.Where(s => s.Length > 0));
}

/// <summary>The top of the Scan page: where you are, your ship, your target ores, and (up close to a rock) the deposit, the break verdict, your heads and the gadget.</summary>
public sealed partial class MainViewModel
{
    /// <summary>How long the rock section stays after the last rock panel was seen, so one missed read does not make it blink.</summary>
    public static readonly TimeSpan RockInfoHold = TimeSpan.FromSeconds(10);

    private const string NotSet = "Not set";

    private string? _locationNote;
    private ICommand? _removeTargetCommand, _editShipCommand, _applyGadgetCommand;

    /// <summary>Set by the window: shows the page with this id (e.g. "loadout").</summary>
    public Action<string>? OpenPage { get; set; }

    // ---------------------------------------------------------------- location

    public IReadOnlyList<string> Systems { get; } = [NotSet, "Stanton", "Pyro", "Nyx"];

    /// <summary>True once a system is set, by you or from the game log.</summary>
    public bool HasLocation => _get().Location is { Length: > 0 } l && Systems.Contains(l);

    /// <summary>The star system you are in: picked by you, or filled in from the game log; "Not set" until one of those happens.</summary>
    public string LocationSystem
    {
        get => HasLocation ? _get().Location : NotSet;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == LocationSystem) return;
            Change(s => s.Location = value == NotSet ? "" : value);
            _locationNote = null;
            Raise(nameof(LocationSystem), nameof(LocationNote), nameof(HasLocation));
        }
    }

    public string LocationNote => _locationNote ?? "";

    /// <summary>"Game 4.10.201.48085 LIVE": the last game version the log named, kept after the game closes; blank before any.</summary>
    public string GameVersionText => _get().LastGameVersion is { Length: > 0 } v ? $"Game {v}" : "";

    /// <summary>The game log named its version: remember it.</summary>
    public void GameSeen(GameLogInfo info)
    {
        if (info.Text == _get().LastGameVersion) return;
        Change(s => s.LastGameVersion = info.Text);
        Raise(nameof(GameVersionText));
    }

    /// <summary>The game logged a place (a station, gateway or outpost) or an "Entered X Jurisdiction" notice that names a system: take it as where you are.</summary>
    public void LocationFromLog(LocationEvent e)
    {
        var at = e.At is { } t ? $" at {t.ToString("HH:mm", Inv)}" : "";
        Change(s => s.Location = e.System);
        _locationNote = e.Place is { Length: > 0 } place
            ? $"From the game log: {e.System}, at {place}{at}."
            : $"From the game log: entered {e.Jurisdiction} space{at}.";
        Raise(nameof(LocationSystem), nameof(LocationNote), nameof(HasLocation));
    }

    // ---------------------------------------------------------------- ship and targets

    public ICommand EditShipCommand => _editShipCommand ??= new RelayCommand(() => OpenPage?.Invoke("ships"));

    /// <summary>The chip's cross: drops that ore from the targets.</summary>
    public ICommand RemoveTargetCommand => _removeTargetCommand ??= new RelayCommand<string>(name =>
    {
        if (Ores.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } ore)
            ore.IsTarget = false;
    });

    // ---------------------------------------------------------------- up close to a rock

    /// <summary>True while a rock panel is being read (or was, a few seconds ago): the deposit and the break verdict only mean something then.</summary>
    public bool HasRockInfo => _lastPanel is not null && Clock() - _lastPanelAt < RockInfoHold;

    /// <summary>The far scan (signature, matches, chart) is for when no rock panel is up.</summary>
    public bool ShowFarScan => !HasRockInfo;

    public string DepositMassText => _lastPanel?.Reading.MassKg is { } m ? m.ToString("N0", Inv) : "—";
    public string DepositResistanceText => _lastPanel?.Reading.ResistancePct is { } r ? r.ToString("0.##", Inv) + " %" : "—";
    public string DepositInstabilityText => _lastPanel?.Reading.Instability is { } i ? i.ToString("0.##", Inv) : "—";
    public string DepositScuText => _lastPanel?.Reading.TotalScu is { } s ? s.ToString("0.##", Inv) : "—";

    /// <summary>Why the deposit may be wrong: waiting for a second read, or not clear enough; empty when it is fine.</summary>
    public string DepositNote => _lastPanel is not { } p ? "" : p.Pending ? "Reading… waiting for a second, agreeing read" : !p.Validation.IsValid ? $"Can't read clearly: {p.Validation.Reason}" : "";

    public IReadOnlyList<DepositRow> DepositRows
    {
        get
        {
            if (_lastPanel is not { } p) return [];
            var targets = new HashSet<string>(_get().TargetOres ?? [], StringComparer.OrdinalIgnoreCase);
            if (p.Summary is { } summary)
            {
                return summary.Rows.Select((row, i) => new DepositRow(
                    row.OreName, row.IsInert ? "" : "Q" + row.Quality.ToString(Inv), row.Percent.ToString("0.##", Inv) + " %",
                    row.Scu.ToString("0.##", Inv) + " SCU",
                    i < p.RowValues.Count && p.RowValues[i] is { } v ? v + " aUEC" : "",
                    row.IsInert, targets.Contains(row.OreName))).ToList();
            }
            return (p.Reading.Rows ?? []).Select(row => new DepositRow(
                row.OreText, "Q" + row.Quality.ToString(Inv), row.Percent.ToString("0.##", Inv) + " %", "", "", false, false)).ToList();
        }
    }

    public string BreakHeadline => BreakWording.Headline(_plan, RockRig.SeatLabels(_get(), _gear));

    public string BreakSummary => _break is { } b
        ? $"Required power: {b.Drain.ToString("N0", Inv)}  |  " + (b.Through > 0 ? $"Available power: {b.Through.ToString("N0", Inv)}" : "No power gets through")
        : "";

    /// <summary>The verdict's detail lines without the first, which the summary already says.</summary>
    public IReadOnlyList<string> VerdictDetails => VerdictLines.Skip(1).ToList();

    public IReadOnlyList<HeadSummaryRow> HeadSummaries
    {
        get
        {
            var slots = HeadSlots;
            var plan = _plan;
            var setups = CurrentSetups();
            return slots.Select((h, i) =>
            {
                var parts = new List<string> { h.Head };
                parts.AddRange(h.ModuleSlots.Select(m => m.Selected).Where(m => m != NoneChoice)
                    .GroupBy(m => m).Select(g => g.Count() > 1 ? $"{g.Count().ToString(Inv)}× {g.Key}" : g.Key));
                // Each head's own figure, whether or not it is picked; in crew mode the heads the crew does not need say so.
                var requires = "";
                if (plan is { } p && p.Alone.Count == slots.Count)
                {
                    var share = p.Alone[i].PowerThrough > 0 ? p.Result.Drain / p.Alone[i].PowerThrough : double.PositiveInfinity;
                    requires = double.IsFinite(share) ? $"Requires {(share * 100).ToString("N0", Inv)} %" : "Cannot get through";
                    // ...and how far off it still holds on its own, from where its power falls off.
                    if (share <= 1 && i < setups.Count)
                        requires += $" · to {Math.Floor(RangeFalloff.MetresFor(setups[i].Head, share)).ToString("0", Inv)} m";
                    if (p.Mode == BreakMode.Crew && !p.Seats.Contains(i))
                        requires = "Not needed";
                }
                return new HeadSummaryRow(h.Seat.ToUpperInvariant(), string.Join("  ·  ", parts), requires);
            }).ToList();
        }
    }

    /// <summary>"Resistance 74 % (52 % with your heads)" and "takes 45 % of their power" (or "stops all their power") for the rock in the boxes.</summary>
    private (string Resistance, string Effect) ResistanceClause(BreakResult b)
    {
        var power = b.Heads.Sum(h => h.Power);
        var lost = power > 0 ? (1 - b.Through / power) * 100 : 0;
        // What the heads make of the rock's resistance: the strongest factor (an Arbor's +25 % turns 86 % into 107 %).
        var factor = b.Heads.Count > 0 ? b.Heads.Max(h => h.ResistanceFactor) : 1;
        var rock = TryNumber(RockResistanceText) ?? 0;
        var felt = rock * factor;
        var resistance = Math.Abs(factor - 1) > 0.005
            ? $"Resistance {rock.ToString("0.##", Inv)} % ({felt.ToString("0", Inv)} % with your heads)"
            : $"Resistance {rock.ToString("0.##", Inv)} %";
        var effect = b.Through <= 0 ? "stops all their power" : $"takes {lost.ToString("0", Inv)} % of their power";
        return (resistance, effect);
    }

    public string HeadsFootnote
    {
        get
        {
            if (_break is not { } b) return "";
            var (resistance, effect) = ResistanceClause(b);
            return $"Drain is {b.Drain.ToString("N0", Inv)}  ·  Laser power is {b.Through.ToString("N0", Inv)}  ·  {resistance} {effect}";
        }
    }

    /// <summary>
    /// The reason under the break card's figures: what the rock's resistance does to the heads' power, then how far short they are
    /// or how much is to spare. When the two calculations disagree, why that is.
    /// </summary>
    public string BreakReason
    {
        get
        {
            if (_break is not { } b) return "";
            var (resistance, effect) = ResistanceClause(b);
            var gap = b.Through - b.Drain;
            var reason = b.Through <= 0 ? $"{resistance} {effect}."
                : b.Verdict == BreakVerdict.Unsure ? $"{resistance} {effect}."
                : gap >= 0 ? $"{resistance} {effect}, which leaves {gap.ToString("N0", Inv)} to spare."
                : $"{resistance} {effect}, which leaves them {(-gap).ToString("N0", Inv)} power short.";
            return b.Verdict == BreakVerdict.Unsure ? $"{reason} {BreakWording.UnsureExplanation}" : reason;
        }
    }

    public string GadgetSummary => LoadoutGadget == NoneChoice ? "None" : LoadoutGadget;

    public IReadOnlyList<GadgetRow> GadgetRows => _gear.Gadgets
        .Select(g => new GadgetRow(g.Name, g.Name == LoadoutGadget, GadgetEffects.Ups(g), GadgetEffects.Downs(g)))
        .ToList();

    /// <summary>Click a gadget to put it on the rock, click it again to take it off (one per deposit).</summary>
    public ICommand ApplyGadgetCommand => _applyGadgetCommand ??= new RelayCommand<string>(name => LoadoutGadget = name == LoadoutGadget ? NoneChoice : name);

    /// <summary>
    /// The one gadget to put on this deposit and why (<see cref="GadgetAdvisor"/>): needed to break it, advised to hold it with room
    /// to spare, or optional for a calmer rock or more ore. Worked out without the applied gadget, against the heads on the ship.
    /// </summary>
    public string GadgetHint => AdviseGadget() is { } a ? GadgetWording.Line(a.Advice, a.Resistance, _lastPanel?.Reading.Instability) : "";
}
