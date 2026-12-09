using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Mining.Core.Refining;

/// <summary>
/// One material of one finished refinery order, kept for good. The Day is the UTC day it finished (never a clock time).
/// ScuIn and ScuOut are in SCU and null when the terminal did not show them; CostAuec sits on the first entry of an order
/// only, so sums over the ledger stay right; ValueAuec is an estimate from the UEX sell prices when the order finished.
/// Typed is true for an order the player typed in, false for one read off the terminal.
/// </summary>
public sealed record LedgerEntry(string Id, string Day, string Station, string Method, string Material, int? Quality,
    double? ScuIn, double? ScuOut, double? CostAuec, double? ValueAuec, int Minutes, bool Typed);

/// <summary>
/// Every refinery order that finished, one <see cref="LedgerEntry"/> per material, in a file of its own beside the orders.
/// The orders book drops an order when it is collected; the ledger keeps what it was. Load never throws: a missing or
/// corrupt file gives an empty ledger, and a corrupt one is kept as &lt;path&gt;.bad. With no path it lives in memory only.
/// </summary>
public sealed class RefineryLedger(string? path = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string? _path = path is null ? null : Path.GetFullPath(path);
    private readonly List<LedgerEntry> _entries = [];

    // The last load could not read the file (locked, no access). It may still hold history, so it is read and merged before
    // the next save instead of being overwritten.
    private bool _unread;

    public IReadOnlyList<LedgerEntry> Entries => _entries.ToList();

    /// <summary>Why the last load found nothing usable, or null.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>Adds the entry unless one with its Id is already there. True when it was added.</summary>
    public bool Add(LedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_entries.Any(e => e.Id == entry.Id)) return false;
        _entries.Add(entry);
        Save();
        return true;
    }

    public void Load()
    {
        LoadProblem = null;
        _unread = false;
        _entries.Clear();
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<LedgerEntry>>(File.ReadAllText(_path, Encoding.UTF8), Json) ?? [];
            _entries.AddRange(loaded.Where(e => e is { Id: not null, Day: not null, Station: not null, Method: not null, Material: not null }));
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            LoadProblem = $"The refinery ledger was not valid; kept as {Path.GetFileName(_path)}.bad.";
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadProblem = $"The refinery ledger could not be read ({e.Message}).";
            _unread = true;
        }
    }

    private void Save()
    {
        if (_path is null) return;
        if (_unread && !MergeFromFile()) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_entries, Json), Encoding.UTF8);
        File.Move(temp, _path, overwrite: true);
    }

    // Reads the file the last load could not, and puts its entries ahead of the ones added since. False while it still
    // cannot be read, so nothing is written over it; the entries stay in memory for the next save.
    private bool MergeFromFile()
    {
        if (!File.Exists(_path)) { _unread = false; return true; }
        try
        {
            var onDisk = JsonSerializer.Deserialize<List<LedgerEntry>>(File.ReadAllText(_path!, Encoding.UTF8), Json) ?? [];
            var fresh = _entries.ToList();
            _entries.Clear();
            _entries.AddRange(onDisk.Where(e => e is { Id: not null, Day: not null, Station: not null, Method: not null, Material: not null }));
            _entries.AddRange(fresh.Where(f => _entries.All(e => e.Id != f.Id)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            try { File.Move(_path!, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        _unread = false;
        LoadProblem = null;
        return true;
    }

    /// <summary>
    /// The entries for a finished order: one per part, Id "{order.Id}:{index}". A typed order has no parts and gives one
    /// entry (its contents, its SCU in, nothing out). Day is the UTC day of <paramref name="finished"/>.
    /// </summary>
    /// <param name="pricePerScu">The estimated sale price per SCU of a material, or null when none is known.</param>
    public static IReadOnlyList<LedgerEntry> EntriesFor(RefineryOrder order, DateTimeOffset finished, Func<string, double?> pricePerScu)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(pricePerScu);
        var day = finished.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var minutes = (int)Math.Round(order.Duration.TotalMinutes);
        double? cost = order.Cost >= 0 ? order.Cost : null;
        string Id(int i) => order.Id + ":" + i.ToString(CultureInfo.InvariantCulture);

        if (order.Parts.Count == 0)
            return [new LedgerEntry(Id(0), day, order.Station, order.Method, order.Contents, null, order.Scu, null, cost, null, minutes, !order.Auto)];

        var list = new List<LedgerEntry>();
        for (var i = 0; i < order.Parts.Count; i++)
        {
            var part = order.Parts[i];
            double? scuIn = part.Quantity >= 0 ? part.Quantity / 100.0 : null;
            double? scuOut = part.Yield >= 0 ? part.Yield / 100.0 : null;
            double? price = pricePerScu(part.Material);
            double? value = scuOut is { } o && price is { } p ? o * p : null;
            list.Add(new LedgerEntry(Id(i), day, order.Station, order.Method, part.Material, part.Quality, scuIn, scuOut,
                i == 0 ? cost : null, value, minutes, !order.Auto));
        }
        return list;
    }
}
