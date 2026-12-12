using System.Globalization;

namespace Mining.Core.Refining;

/// <summary>
/// Keeps the <see cref="RefineryBook"/> up to date from what the refinery terminal shows and what the game log says.
/// <list type="bullet">
/// <item>A panel counts only when two readings in a row agree on it (<see cref="SamePanel"/>): a panel caught half drawn,
/// or under the game's "order accepted" box, says something else a moment later.</item>
/// <item>A SETUP panel's quote (method, cost, time) is kept for <see cref="QuoteKept"/>, the newest <see cref="QuotesKept"/>,
/// and given to the new order whose time it fits: placed = due − quoted time, and that has to fall just after the quote
/// was last seen. A quote stands on screen only a second or two before CONFIRM takes it away, so one whole reading of it
/// is enough; it can only ever go to an order whose time it matches.</item>
/// <item>An order is known again by its station, when it is done and its number or a material in common, never by the
/// number alone: the number moves up when an earlier order is collected. Its <see cref="KeyOf">key</see> is the station,
/// when it was placed and its first material.</item>
/// <item>A COMPLETED panel, or the log's "A Refinery Work Order has been Completed at …", marks an order done; the
/// "WORK ORDER DELIVERED" notice takes the one done order the terminal no longer shows off the book.</item>
/// </list>
/// Not thread-safe: call it from one thread (the app calls it on the UI thread, where the book lives).
/// </summary>
public sealed class RefineryTracker
{
    public static readonly TimeSpan QuoteKept = TimeSpan.FromMinutes(15);
    public const int QuotesKept = 8;

    /// <summary>
    /// Two readings further apart than this do not count as "in a row". A running order's table is read column by column at
    /// several sizes, about 3.5 s a panel on a 4K frame (2026-12-07), so three panels take about 10 s: the window leaves room.
    /// </summary>
    public static readonly TimeSpan InARow = TimeSpan.FromSeconds(30);

    /// <summary>How long after the "WORK ORDER DELIVERED" notice the collected order is looked for.</summary>
    public static readonly TimeSpan CollectWindow = TimeSpan.FromSeconds(30);

    /// <summary>How far from a log completion's time an order may be due and still be the one it names.</summary>
    public static readonly TimeSpan LogWindow = TimeSpan.FromMinutes(15);

    /// <summary>From an hour up the terminal shows hours and minutes only, so times read off it are a minute out either way.</summary>
    private const int RoughFrom = 3600;

    private readonly RefineryBook _book;
    private readonly Func<string> _newId;
    private readonly List<Quote> _quotes = [];
    private readonly List<string> _notes = [];
    private RefineryScreenReading _last = RefineryScreenReading.Empty;
    private string _lastStation = "";
    private DateTimeOffset _lastTaken;
    private bool _noticeUp;
    private string _collectStation = "";
    private DateTimeOffset _collectUntil;
    private int _toCollect;
    private string _collectWhy = "";

    public RefineryTracker(RefineryBook book, Func<string>? newId = null)
    {
        _book = book ?? throw new ArgumentNullException(nameof(book));
        _newId = newId ?? (() => Guid.NewGuid().ToString("N"));
    }

    /// <summary>A quote off a SETUP panel. Parts are the rows the quote gives a yield: the ones refined.</summary>
    public sealed record Quote(string Station, string Method, double Cost, int Seconds, IReadOnlyList<RefineryPart> Parts, DateTimeOffset Taken, bool Used);

    /// <summary>The quotes kept, oldest first (for tests and tools).</summary>
    public IReadOnlyList<Quote> Quotes => _quotes.ToList();

    /// <summary>What became of each reading's orders and quotes since the last call, a line each.</summary>
    public IReadOnlyList<string> TakeNotes()
    {
        var notes = _notes.ToList();
        _notes.Clear();
        return notes;
    }

    /// <summary>Whether an order on the book is done by now (only then is the delivered notice worth looking for).</summary>
    public bool AnyDone(DateTimeOffset now) => _book.All.Any(o => o.IsDone(now));

    /// <summary>
    /// A reading as it comes off the screen at <paramref name="station"/> at <paramref name="taken"/>. Quotes are noted at
    /// once; panels go to the book only when the reading before (same station, within <see cref="InARow"/>) said the same.
    /// True when the book changed.
    /// </summary>
    public bool Take(string station, RefineryScreenReading read, DateTimeOffset taken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (string.IsNullOrWhiteSpace(station)) return false;
        foreach (var panel in read.Panels.Where(p => p.Kind == RefineryPanelKind.Setup))
            NoteQuote(station, panel, taken);

        var steady = new List<RefineryPanelReading>();
        if (InARowWith(station, taken))
            steady.AddRange(read.Panels.Where(p => p.Kind != RefineryPanelKind.Setup &&
                                                   _last.Panels.Any(b => SamePanel(p, taken, b, _lastTaken))));
        var recent = InARowWith(station, taken);
        var before = recent ? _last : RefineryScreenReading.Empty;
        _last = read;
        _lastStation = station;
        _lastTaken = taken;

        var changed = Apply(station, steady, taken);
        return NoteCollected(station, read, before, taken) | changed;
    }

    /// <summary>
    /// The game log said a work order was completed at <paramref name="station"/> at <paramref name="at"/>: the order there,
    /// not yet done, that is due nearest that moment (within <see cref="LogWindow"/>) is marked done. Typed orders count too.
    /// True when one was marked.
    /// </summary>
    public bool LogCompleted(string station, DateTimeOffset at)
    {
        var order = _book.All
            .Where(o => o.Completed is null && o.Started <= at && RefineryStations.Same(o.Station, station))
            .Where(o => (o.DoneAt - at).Duration() <= LogWindow)
            .OrderBy(o => (o.DoneAt - at).Duration())
            .FirstOrDefault();
        if (order is null)
        {
            _notes.Add($"log: an order completed at {station} {at:HH:mm:ss}, none on the book fits");
            return false;
        }
        _book.Put(order with { Completed = at });
        _notes.Add($"log: {Describe(order)} completed at {at:HH:mm:ss}");
        return true;
    }

    /// <summary>
    /// What tells an order from the others while it runs: station, when it was placed (when the quote gave that), and its
    /// first material and quality; an order without its quote has its number and due time in place of when it was placed.
    /// Never the number alone: that moves up as an earlier order is collected.
    /// </summary>
    public static string KeyOf(RefineryOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var when = order.Quoted
            ? order.Started.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
            : $"#{order.Number}@{order.DoneAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";
        var first = order.Parts.Count > 0 ? $"|{order.Parts[0].Material}|{order.Parts[0].Quality}" : "";
        return $"{RefineryStations.Canonical(order.Station)}|{when}{first}";
    }

    /// <summary>
    /// A panel the book can take: PROCESSING with a time remaining and every row it names with its quality and yield, at
    /// least one of them not inert; COMPLETED with its rows named.
    /// </summary>
    public static bool Usable(RefineryPanelReading panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (panel.Kind is not (RefineryPanelKind.Processing or RefineryPanelKind.Completed)) return false;
        if (panel.Kind == RefineryPanelKind.Processing && panel.Seconds <= 0) return false;
        var named = 0;
        foreach (var row in panel.Rows)
        {
            if (IsInert(row.Material)) continue;
            if (row.Material.Length == 0 || row.Quality < 0 || row.Yield < 0) return false;
            named++;
        }
        return named > 0;
    }

    /// <summary>
    /// Whether two readings of a panel, taken at <paramref name="aTaken"/> and <paramref name="bTaken"/>, are of the same
    /// thing: kind, number and rows alike; for PROCESSING, due at the same moment give or take <paramref name="slack"/>
    /// seconds (70 from an hour up, where the terminal rounds); for SETUP, the same method, cost and time. The slack is
    /// wide because the terminal's countdown is not a steady clock: at a busy refinery it runs ahead and then stalls
    /// (Levski 2026-12-12: 20 s gone in 5 s, then 95 s in 7 minutes).
    /// </summary>
    public static bool SamePanel(RefineryPanelReading a, DateTimeOffset aTaken, RefineryPanelReading b, DateTimeOffset bTaken, int slack = 60)
    {
        if (a.Kind != b.Kind || a.OrderNumber != b.OrderNumber) return false;
        if (!SameParts(PartsOf(a, refinedOnly: false), PartsOf(b, refinedOnly: false))) return false;
        switch (a.Kind)
        {
            case RefineryPanelKind.Completed:
                return true;
            case RefineryPanelKind.Processing:
                var rough = a.Seconds >= RoughFrom || b.Seconds >= RoughFrom;
                var dueA = aTaken.AddSeconds(a.Seconds);
                var dueB = bTaken.AddSeconds(b.Seconds);
                return (dueA - dueB).Duration() <= TimeSpan.FromSeconds(rough ? Math.Max(slack, 70) : slack);
            default:
                return a.Method == b.Method && a.Cost.Equals(b.Cost) && a.Seconds == b.Seconds;
        }
    }

    private bool InARowWith(string station, DateTimeOffset taken) =>
        RefineryStations.Same(station, _lastStation) && taken >= _lastTaken && taken - _lastTaken <= InARow;

    // ------------------------------------------------------------------ quotes

    private void NoteQuote(string station, RefineryPanelReading panel, DateTimeOffset now)
    {
        if (panel.Method.Length == 0 || panel.Cost < 0 || panel.Seconds <= 0) return; // not quoted yet, or not all read
        var parts = PartsOf(panel, refinedOnly: true);
        var same = _quotes.FindLastIndex(q => !q.Used && RefineryStations.Same(q.Station, station) && q.Method == panel.Method &&
                                              q.Cost.Equals(panel.Cost) && q.Seconds == panel.Seconds);
        if (same >= 0)
        {
            var q = _quotes[same];
            _quotes[same] = q with { Taken = now, Parts = parts.Count >= q.Parts.Count ? parts : q.Parts };
        }
        else
        {
            _quotes.Add(new Quote(station, panel.Method, panel.Cost, panel.Seconds, parts, now, false));
            _notes.Add($"quote at {station}: {panel.Method}, {panel.Cost:0.##} aUEC, {RefineryTime.Format(TimeSpan.FromSeconds(panel.Seconds))}");
        }
        _quotes.RemoveAll(q => now - q.Taken > QuoteKept);
        while (_quotes.Count > QuotesKept)
            _quotes.RemoveAt(0);
    }

    /// <summary>
    /// The quote a new order was set up from: of the station's quotes not used yet, the one whose time puts the moment the
    /// order was placed just after it was last seen (from 15 s before to 2 minutes after; a minute more either way when the
    /// terminal rounds to the minute). One seen more than a minute before the order is read must share a material with it.
    /// </summary>
    private int QuoteFor(string station, IReadOnlyList<RefineryPart> parts, int remaining, DateTimeOffset now, out string why)
    {
        var best = -1;
        var bestGap = double.MaxValue;
        var here = 0;
        for (var i = 0; i < _quotes.Count; i++)
        {
            var q = _quotes[i];
            if (q.Used || !RefineryStations.Same(q.Station, station)) continue;
            here++;
            var since = (now - q.Taken).TotalSeconds;
            var rough = remaining >= RoughFrom || q.Seconds >= RoughFrom;
            if (since < 0 || remaining > q.Seconds + (rough ? 60 : 2)) continue;
            var gap = since + remaining - q.Seconds; // placed − last seen, in seconds
            if (gap < (rough ? -75 : -15) || gap > 120) continue;
            if (since > 60 && !Overlap(q.Parts, parts)) continue;
            if (Math.Abs(gap) < bestGap)
            {
                best = i;
                bestGap = Math.Abs(gap);
            }
        }
        why = best >= 0 ? "" : here == 0 ? "no quote seen for it" : $"{here} quote(s) at the station, none fits its time";
        return best;
    }

    // ------------------------------------------------------------------ orders

    private bool Apply(string station, IReadOnlyList<RefineryPanelReading> panels, DateTimeOffset now)
    {
        var changed = false;
        foreach (var panel in panels.Where(Usable))
            changed |= panel.Kind == RefineryPanelKind.Completed ? ApplyCompleted(station, panel, now) : ApplyProcessing(station, panel, now);
        return changed;
    }

    private bool ApplyCompleted(string station, RefineryPanelReading panel, DateTimeOffset now)
    {
        var parts = PartsOf(panel, refinedOnly: false);
        var candidates = _book.All.Where(o => o.Auto && RefineryStations.Same(o.Station, station) && Overlap(o.Parts, parts)).ToList();
        var known = candidates.FirstOrDefault(o => SameParts(o.Parts, parts)) ?? candidates.FirstOrDefault();
        if (known is null)
        {
            var order = NewOrder(station, panel.OrderNumber, parts, now.AddSeconds(-1), TimeSpan.FromSeconds(1), now) with { Completed = now };
            _book.Put(order with { Key = KeyOf(order) });
            _notes.Add($"new {Describe(order)}, already completed");
            return true;
        }
        var updated = known with
        {
            Completed = known.Completed ?? now,
            Duration = known.DoneAt > now ? now - known.Started : known.Duration,
            Number = panel.OrderNumber >= 0 ? panel.OrderNumber : known.Number,
            Parts = Merge(known.Parts, parts, takeYields: false),
            Seen = now,
        };
        var meaningful = updated.Completed != known.Completed || updated.Number != known.Number || updated.Parts.Count != known.Parts.Count || updated.Duration != known.Duration;
        _book.Put(Refresh(updated), save: meaningful);
        if (known.Completed is null) _notes.Add($"{Describe(known)} completed");
        return meaningful;
    }

    private bool ApplyProcessing(string station, RefineryPanelReading panel, DateTimeOffset now)
    {
        var parts = PartsOf(panel, refinedOnly: false);
        var due = now.AddSeconds(panel.Seconds);
        var rough = panel.Seconds >= RoughFrom;
        var known = _book.All.FirstOrDefault(o =>
        {
            if (!o.Auto || o.Completed is not null || !RefineryStations.Same(o.Station, station)) return false;
            var apart = (o.DoneAt - due).Duration();
            var sameNumber = o.Number >= 0 && o.Number == panel.OrderNumber;
            var common = Overlap(o.Parts, parts);
            return (apart <= TimeSpan.FromSeconds(rough ? 70 : 10) && (sameNumber || common))
                   || (sameNumber && common && apart <= TimeSpan.FromMinutes(15));
        });

        if (known is not null)
        {
            var newDuration = (due - known.DoneAt).Duration() > TimeSpan.FromSeconds(rough ? 70 : 2) ? due - known.Started : known.Duration;
            var updated = known with
            {
                Duration = newDuration > TimeSpan.Zero ? newDuration : known.Duration,
                Number = panel.OrderNumber >= 0 ? panel.OrderNumber : known.Number,
                Parts = Merge(known.Parts, parts, takeYields: true),
                Seen = now,
            };
            var meaningful = updated.Duration != known.Duration || updated.Number != known.Number || !SameParts(updated.Parts, known.Parts)
                             || updated.Parts.Zip(known.Parts).Any(p => p.First.Yield != p.Second.Yield);
            _book.Put(Refresh(updated), save: meaningful);
            return meaningful;
        }

        var q = QuoteFor(station, parts, panel.Seconds, now, out var why);
        RefineryOrder order;
        if (q >= 0)
        {
            var quote = _quotes[q];
            _quotes[q] = quote with { Used = true };
            var placed = due.AddSeconds(-quote.Seconds);
            // The quote shows what went in (QTY): its rows give the order's parts their quantities, and add the ones this
            // look did not show (a long list scrolls).
            var withQuote = parts.ToList();
            foreach (var qp in quote.Parts)
            {
                var at = withQuote.FindIndex(p => SameMaterial(p, qp));
                if (at < 0) withQuote.Add(qp);
                else if (qp.Quantity >= 0) withQuote[at] = withQuote[at] with { Quantity = qp.Quantity };
            }
            order = NewOrder(station, panel.OrderNumber, withQuote, placed, TimeSpan.FromSeconds(quote.Seconds), now) with
            {
                Method = quote.Method,
                Cost = quote.Cost,
                Quoted = true,
            };
            _notes.Add($"new {Describe(order)}, quote seen {(placed - quote.Taken).TotalSeconds:0} s before it was placed");
        }
        else
        {
            order = NewOrder(station, panel.OrderNumber, parts, now, TimeSpan.FromSeconds(panel.Seconds), now);
            _notes.Add($"new {Describe(order)}, without a quote ({why})");
        }
        order = order with { Key = KeyOf(order) };
        if (_book.All.Any(o => o.Auto && o.Key == order.Key)) return false; // the same order again: nothing new
        _book.Put(order);
        return true;
    }

    private RefineryOrder NewOrder(string station, int number, IReadOnlyList<RefineryPart> parts, DateTimeOffset started, TimeSpan duration, DateTimeOffset seen) =>
        Refresh(new RefineryOrder(_newId(), RefineryStations.Canonical(station), "", 0, started, duration)
        {
            Auto = true,
            Number = number,
            Parts = parts,
            Seen = seen,
        });

    /// <summary>Contents and SCU follow the parts: the materials refined, and the cSCU that comes out, in SCU.</summary>
    private static RefineryOrder Refresh(RefineryOrder order)
    {
        var refined = order.Parts.Where(p => !IsInert(p.Material)).ToList();
        return order with
        {
            Contents = string.Join(", ", refined.Select(p => p.Material).Distinct(StringComparer.OrdinalIgnoreCase)),
            Scu = refined.Where(p => p.Yield > 0).Sum(p => p.Yield) / 100.0,
        };
    }

    // ------------------------------------------------------------------ collected

    /// <summary>
    /// "WORK ORDER DELIVERED" comes up once for each order collected; the collected order's panel goes at once. Each time
    /// it comes up, one done order at the station is to be taken off: the one neither this look nor the one before shows,
    /// when that is exactly one (otherwise nothing is taken off: the player can still do it by hand).
    /// </summary>
    private bool NoteCollected(string station, RefineryScreenReading read, RefineryScreenReading before, DateTimeOffset now)
    {
        if (read.Delivered && !_noticeUp)
        {
            if (!RefineryStations.Same(_collectStation, station) || now > _collectUntil) _toCollect = 0;
            _toCollect++;
            _collectStation = station;
            _collectUntil = now + CollectWindow;
            _collectWhy = "";
            _notes.Add($"delivered notice at {station}");
        }
        _noticeUp = read.Delivered;
        if (_toCollect == 0 || now > _collectUntil || !RefineryStations.Same(_collectStation, station)) return false;

        bool Shown(RefineryOrder o, RefineryScreenReading r) =>
            r.Panels.Any(p => p.Kind is RefineryPanelKind.Processing or RefineryPanelKind.Completed && Overlap(o.Parts, PartsOf(p, refinedOnly: false)));
        var gone = _book.All.Where(o => o.Auto && o.IsDone(now) && RefineryStations.Same(o.Station, station) && !Shown(o, read) && !Shown(o, before)).ToList();
        if (gone.Count != 1)
        {
            // Said once for each reason, while the notice is up: the log is how a collect that did nothing is found out.
            var why = $"none taken off: {gone.Count} done orders not on screen";
            if (why != _collectWhy) _notes.Add(why);
            _collectWhy = why;
            return false;
        }
        _book.Remove(gone[0].Id);
        _toCollect--;
        _notes.Add($"{Describe(gone[0])} collected");
        return true;
    }

    // ------------------------------------------------------------------ parts

    internal static IReadOnlyList<RefineryPart> PartsOf(RefineryPanelReading panel, bool refinedOnly) =>
        panel.Rows
            .Where(r => r.Material.Length > 0 && !IsInert(r.Material) && (!refinedOnly || r.Yield >= 0))
            .Select(r => new RefineryPart(r.Material, r.Quality, r.Yield, r.Quantity))
            .ToList();

    private static bool IsInert(string material) => material.Equals("Inert Materials", StringComparison.OrdinalIgnoreCase);

    private static bool SameMaterial(RefineryPart a, RefineryPart b) =>
        a.Quality == b.Quality && string.Equals(a.Material, b.Material, StringComparison.OrdinalIgnoreCase);

    private static bool Overlap(IReadOnlyList<RefineryPart> a, IReadOnlyList<RefineryPart> b) => a.Any(x => b.Any(y => SameMaterial(x, y)));

    private static bool SameParts(IReadOnlyList<RefineryPart> a, IReadOnlyList<RefineryPart> b) =>
        a.Count == b.Count && a.All(x => b.Any(y => SameMaterial(x, y) && x.Yield == y.Yield));

    /// <summary>The parts seen before, with any new ones added; a known part takes the new yield when asked.</summary>
    private static IReadOnlyList<RefineryPart> Merge(IReadOnlyList<RefineryPart> known, IReadOnlyList<RefineryPart> seen, bool takeYields)
    {
        var list = known.ToList();
        foreach (var p in seen)
        {
            var at = list.FindIndex(k => SameMaterial(k, p));
            if (at < 0) list.Add(p);
            else if (takeYields && p.Yield >= 0 && list[at].Yield != p.Yield) list[at] = list[at] with { Yield = p.Yield };
        }
        return list;
    }

    private static string Describe(RefineryOrder o) =>
        $"work order {(o.Number >= 0 ? o.Number.ToString(CultureInfo.InvariantCulture) : "?")} at {o.Station} ({(o.Contents.Length > 0 ? o.Contents : "?")})";
}
