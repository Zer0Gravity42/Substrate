using System.Globalization;
using System.Windows.Input;
using Mining.Core.Pricing;
using Mining.Core.Refining;

namespace Mining.App.ViewModels;

/// <summary>
/// One refinery order on the Refinery page: where, what, time left or DONE, and a button to take it off the book. IsAuto marks
/// one read off the terminal (shown with a small "auto" tag); Detail is what the terminal showed of it (work order number,
/// method, cost), empty for typed ones.
/// </summary>
public sealed record RefineryOrderRow(string Id, string Station, string Contents, string ScuText, string LeftText, string DoneAtText, bool IsDone, ICommand Collect,
    bool IsAuto = false, string Detail = "", double Progress = 0, string StatusText = "", string ActionText = "", string ValueText = "")
{
    /// <summary>Where the order came from, so it is clear whether the reader or the player put it on the list.</summary>
    public string SourceText => IsAuto ? "from terminal" : "typed";
}

/// <summary>The Refinery page's order book: the player notes each work order they start, and the rail shows a badge when one is done.</summary>
public sealed partial class MainViewModel
{
    private RefineryBook _orders = new();
    private RefineryLedger _ledger = new();
    private readonly HashSet<string> _announced = [];
    private string _newOrderStation = "";
    private string _newOrderContents = "";
    private string _newOrderScu = "";
    private string _newOrderTime = "";
    private string _newOrderProblem = "";
    private ICommand? _addOrderCommand;
    private RefineryTracker _tracker = new(new RefineryBook());
    private string _terminalStation = "";
    private DateTimeOffset _terminalStationAt;
    private volatile bool _anyOrderDone;

    /// <summary>How long the station a terminal last named stands in for one whose header was not read.</summary>
    internal static readonly TimeSpan TerminalStationKept = TimeSpan.FromMinutes(10);

    /// <summary>The order book; set once at start-up to the one kept in the app's folder (in memory only by default).</summary>
    public RefineryBook RefineryOrders
    {
        get => _orders;
        set
        {
            _orders = value ?? new RefineryBook();
            _tracker = new RefineryTracker(_orders);
            _announced.Clear();
            var now = Clock();
            foreach (var o in _orders.Orders.Where(o => o.IsDone(now)))
                _announced.Add(o.Id); // done before the app started: badge, but no message
            if (_orders.LoadProblem is { } problem)
                Notify(problem);
            RecordDoneOrders();
            RefreshOrders();
        }
    }

    /// <summary>Every order that finished, kept for good; set once at start-up to the one in the app's folder (memory only by default).</summary>
    public RefineryLedger RefineryLedger
    {
        get => _ledger;
        set
        {
            _ledger = value ?? new RefineryLedger();
            RelearnYields();
            RecordDoneOrders();
        }
    }

    /// <summary>The estimated sale price per SCU of a material for the ledger; the UEX sell prices when not set (tests set it).</summary>
    public Func<string, double?>? PricePerScu { get; set; }

    private double? SellPrice(string material) =>
        BuyerPrice.Best(material, _sell, _prices, DateTimeOffset.UtcNow) is { } buyer ? (double)buyer.PricePerScu : null;

    private LearnedYields _learnedYields = LearnedYields.None;

    /// <summary>What the finished refinery orders in the ledger really returned; the reader prices rocks with it.</summary>
    public LearnedYields LearnedYields => _learnedYields;

    private void RelearnYields() => Volatile.Write(ref _learnedYields, LearnedYields.From(_ledger.Entries));

    /// <summary>Puts a finished order in the ledger (once: the ledger ignores an Id it has) and counts it for the shared stats.</summary>
    private void RecordFinished(RefineryOrder order)
    {
        try
        {
            var added = new List<LedgerEntry>();
            foreach (var entry in RefineryLedger.EntriesFor(order, order.Completed ?? order.DoneAt, m => (PricePerScu ?? SellPrice)(m)))
                if (_ledger.Add(entry)) added.Add(entry);
            if (added.Count > 0)
            {
                RelearnYields();
                _stats?.RefineryFinished(added);
                RefreshCareer();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify($"Refinery ledger not saved: {e.Message}");
        }
    }

    /// <summary>Orders already done when the book or the ledger was set (finished while the app was closed).</summary>
    private void RecordDoneOrders()
    {
        var now = Clock();
        foreach (var o in _orders.Orders.Where(o => o.IsDone(now)))
            RecordFinished(o);
    }

    public IReadOnlyList<RefineryOrderRow> OrderRows { get; private set; } = [];

    public bool HasOrders => OrderRows.Count > 0;

    /// <summary>Orders done and not yet collected: the count on the Refinery button.</summary>
    public int RefineryDoneCount => _orders.DoneCount(Clock());

    public string NewOrderStation
    {
        get => string.IsNullOrWhiteSpace(_newOrderStation) ? SelectedStation : _newOrderStation;
        set { _newOrderStation = value ?? ""; Raise(); }
    }

    public string NewOrderContents
    {
        get => _newOrderContents;
        set { _newOrderContents = value ?? ""; Raise(); }
    }

    public string NewOrderScu
    {
        get => _newOrderScu;
        set { _newOrderScu = value ?? ""; Raise(); }
    }

    /// <summary>The time the terminal shows for the order ("1h 23m", "1:23", or minutes).</summary>
    public string NewOrderTime
    {
        get => _newOrderTime;
        set { _newOrderTime = value ?? ""; Raise(); }
    }

    /// <summary>Why the last Add was refused, or empty.</summary>
    public string NewOrderProblem
    {
        get => _newOrderProblem;
        private set { _newOrderProblem = value; Raise(); }
    }

    public ICommand AddOrderCommand => _addOrderCommand ??= new RelayCommand(AddOrder);

    public void AddOrder()
    {
        var station = NewOrderStation.Trim();
        if (station.Length == 0) { NewOrderProblem = "Pick the refinery."; return; }
        if (NewOrderContents.Trim().Length == 0) { NewOrderProblem = "Say what is in it (the ores)."; return; }
        double scu = 0;
        if (NewOrderScu.Trim().Length > 0 &&
            (!double.TryParse(NewOrderScu.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out scu) || scu < 0 || scu > 100000))
        {
            NewOrderProblem = "SCU should be a number.";
            return;
        }
        if (!RefineryTime.TryParse(NewOrderTime, out var time))
        {
            NewOrderProblem = "Time as the terminal shows it, like 1h 23m.";
            return;
        }
        try
        {
            _orders.Add(station, NewOrderContents, scu, Clock(), time);
            _stats?.RefineryOrderAdded();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify($"Refinery order not saved: {e.Message}");
        }
        NewOrderProblem = "";
        NewOrderContents = "";
        NewOrderScu = "";
        NewOrderTime = "";
        _newOrderOpen = null; // fold the form away now that there is an order
        RefreshOrders();
    }

    public void CollectOrder(string id)
    {
        try
        {
            if (_orders.Find(id) is { } finished && finished.IsDone(Clock()))
                RecordFinished(finished); // collected before the next tick saw it finish
            _orders.Remove(id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify($"Refinery orders not saved: {e.Message}");
        }
        _announced.Remove(id);
        RefreshOrders();
    }

    /// <summary>Once a second from the window: counts down, and says once when an order is done.</summary>
    public void TickOrders()
    {
        var now = Clock();
        foreach (var o in _orders.Orders.Where(o => o.IsDone(now) && _announced.Add(o.Id)))
        {
            Notify($"Refinery order done at {o.Station}: {o.Contents}");
            _stats?.RefineryOrderCompleted();
            RecordFinished(o);
        }
        RefreshOrders();
    }

    private void RefreshOrders()
    {
        var now = Clock();
        // Ready orders first (they want an action), then the rest by when they finish.
        OrderRows = _orders.Orders.OrderBy(o => o.IsDone(now) ? 0 : 1).ThenBy(o => o.DoneAt).Select(o =>
        {
            var done = o.IsDone(now);
            var total = o.Duration.TotalSeconds;
            var progress = done ? 1 : total <= 0 ? 0 : Math.Clamp((now - o.Started).TotalSeconds / total, 0, 1);
            return new RefineryOrderRow(
                o.Id, o.Station, o.Contents,
                o.Scu > 0 ? o.Scu.ToString("0.##", CultureInfo.InvariantCulture) + " SCU" : "",
                done ? "DONE" : RefineryTime.Format(o.Left(now)),
                done ? "finished " + DoneWhen(o.DoneAt, now) : "done " + DoneWhen(o.DoneAt, now),
                done,
                new RelayCommand(() => CollectOrder(o.Id)),
                o.Auto,
                AutoDetail(o),
                progress,
                done ? "READY" : "REFINING",
                done ? "Collect" : "Cancel",
                OrderValue(o) is { } v ? "≈ " + SellValue.FormatExact(v) + " aUEC" : "");
        }).ToList();
        _anyOrderDone = _orders.All.Any(o => o.Auto && o.IsDone(now));
        Raise(nameof(OrderRows), nameof(HasOrders), nameof(RefineryDoneCount), nameof(ReadyCountText), nameof(RefiningCountText),
            nameof(NextDoneText), nameof(OnOrderValueText), nameof(NewOrderOpen));
    }

    // ---------------------------------------------------------------- summary strip

    public string ReadyCountText => _orders.DoneCount(Clock()).ToString(CultureInfo.InvariantCulture);

    public string RefiningCountText
    {
        get
        {
            var now = Clock();
            return _orders.All.Count(o => !o.IsDone(now)).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>When the next running order finishes ("next done 21:00"), or empty when none runs.</summary>
    public string NextDoneText
    {
        get
        {
            var now = Clock();
            return _orders.All.Where(o => !o.IsDone(now)).OrderBy(o => o.DoneAt).FirstOrDefault() is { } next
                ? "next done " + DoneWhen(next.DoneAt, now)
                : "";
        }
    }

    /// <summary>The estimated value of every order that has one, or empty.</summary>
    public string OnOrderValueText
    {
        get
        {
            var values = _orders.All.Select(OrderValue).Where(v => v is not null).Select(v => v!.Value).ToList();
            return values.Count == 0 ? "" : "≈ " + SellValue.FormatExact(values.Sum()) + " aUEC";
        }
    }

    private bool? _newOrderOpen;

    /// <summary>The new-order form: open when there are no orders, folded away once there are, unless the player opened it.</summary>
    public bool NewOrderOpen
    {
        get => _newOrderOpen ?? !HasOrders;
        set { _newOrderOpen = value; Raise(); }
    }

    /// <summary>
    /// What an order's refined output is worth at in-game prices: a terminal order by each material's output; a typed order
    /// of one ore by its SCU times the refinery yield. Null when there are no prices or it cannot be told (several ores typed).
    /// </summary>
    private decimal? OrderValue(RefineryOrder o)
    {
        if (_prices is null && _sell is null) return null;
        var now = DateTimeOffset.UtcNow;
        if (o.Parts.Count > 0)
        {
            decimal sum = 0;
            var any = false;
            foreach (var p in o.Parts.Where(p => p.Yield > 0))
            {
                var name = _catalog.Find(p.Material)?.Name ?? p.Material;
                if (BuyerPrice.Best(name, _sell, _prices, now) is not { PricePerScu: var price }) continue;
                sum += SellValue.Estimate(p.Yield / 100.0, price);
                any = true;
            }
            return any ? sum : null;
        }
        var names = o.Contents.Split([',', ';', '+', '/', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length != 1 || o.Scu <= 0 || _catalog.Find(names[0]) is not { } ore) return null;
        if (BuyerPrice.Best(ore.Name, _sell, _prices, now) is not { PricePerScu: var each }) return null;
        return SellValue.Estimate(o.Scu, each, LearnedYields.Estimate(ore.Name, _get(), _yields).Percent);
    }

    private static string AutoDetail(RefineryOrder o)
    {
        if (!o.Auto) return "";
        var parts = new List<string>();
        if (o.Number >= 0) parts.Add($"work order {o.Number.ToString(CultureInfo.InvariantCulture)}");
        if (o.Method.Length > 0) parts.Add(o.Method);
        if (o.Cost >= 0) parts.Add("cost " + o.Cost.ToString("#,0.##", CultureInfo.InvariantCulture) + " aUEC");
        else parts.Add("no quote read");
        return string.Join(" · ", parts);
    }

    // ---------------------------------------------------------------- auto-tracking

    /// <summary>Reads the refinery terminal when one is on screen (Settings; off until the reader is checked on captures).</summary>
    public bool ReadRefineryTerminal
    {
        get => _get().ReadRefineryTerminal;
        set { Change(s => s.ReadRefineryTerminal = value); Raise(); }
    }

    /// <summary>Whether an order read off the terminal is done (read from the read thread: the terminal reader then looks for the delivered notice).</summary>
    public bool AnyRefineryOrderDone => _anyOrderDone;

    /// <summary>What the order tracker made of the readings since the last call (for the refinery notes file).</summary>
    public IReadOnlyList<string> TakeRefineryNotes() => _tracker.TakeNotes();

    /// <summary>
    /// The station a terminal reading is at: the one its header names; else the one a terminal named in the last
    /// <see cref="TerminalStationKept"/>; else Levski when the player is in Nyx (its only refinery); else the refinery picked
    /// on this page.
    /// </summary>
    internal string TerminalStation(string headerText, DateTimeOffset now)
    {
        var named = RefineryStations.FromHeader(headerText, Stations);
        if (named.Length > 0)
        {
            _terminalStation = named;
            _terminalStationAt = now;
            return named;
        }
        if (_terminalStation.Length > 0 && now - _terminalStationAt <= TerminalStationKept) return _terminalStation;
        if (string.Equals(_get().Location, "Nyx", StringComparison.OrdinalIgnoreCase)) return "Levski";
        return RefineryStations.Canonical(SelectedStation);
    }

    /// <summary>A reading of the refinery terminal taken at <paramref name="taken"/> (UI thread).</summary>
    public void TakeRefineryReading(RefineryScreenReading read, DateTimeOffset taken)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            var before = _orders.All.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
            if (_tracker.Take(TerminalStation(read.StationText, taken), read, taken))
            {
                foreach (var _ in _orders.All.Where(o => !before.Contains(o.Id)))
                    _stats?.RefineryOrderAdded();
                RefreshOrders();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify($"Refinery orders not saved: {e.Message}");
        }
    }

    /// <summary>The game log said these work orders were completed (UI thread).</summary>
    public void RefineryCompletedInLog(IEnumerable<RefineryCompletion> completions)
    {
        var changed = false;
        try
        {
            foreach (var c in completions)
                changed |= _tracker.LogCompleted(c.Station, c.At);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify($"Refinery orders not saved: {e.Message}");
        }
        if (changed) TickOrders();
    }

    private static string DoneWhen(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var day = local.Date == now.ToLocalTime().Date ? "" : local.Date == now.ToLocalTime().Date.AddDays(1) ? "tomorrow " : local.ToString("ddd ", CultureInfo.InvariantCulture);
        return day + local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}
