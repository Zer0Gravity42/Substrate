using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mining.Core.Refining;

/// <summary>One material of a work order: what, at what quality, cSCU put in (-1 unknown) and cSCU that comes out.</summary>
public sealed record RefineryPart(string Material, int Quality, int Yield, int Quantity = -1);

/// <summary>
/// One refinery work order the player started: where, what went in, and when it finishes. The time comes from the game's
/// refinery terminal ("1h 23m" left when it was set up); the order is done once that has passed, or once the terminal or
/// the game log said it was (<see cref="Completed"/>).
/// <para>
/// Orders typed in by the player have only the six positional fields. Orders read off the terminal (<see cref="Auto"/>)
/// carry the rest; every one of those has a default, so an orders file written before they existed still loads.
/// For an auto order, Started is when it was placed when its quote was seen (<see cref="Quoted"/>), else when it was first
/// seen; Started + Duration is always when it is done.
/// </para>
/// </summary>
public sealed record RefineryOrder(string Id, string Station, string Contents, double Scu, DateTimeOffset Started, TimeSpan Duration)
{
    /// <summary>Read off the refinery terminal (true) or typed in by the player (false, and every older file).</summary>
    public bool Auto { get; init; }

    /// <summary>What tells this order from others for as long as it runs (see <see cref="RefineryTracker.KeyOf"/>); "" for typed ones.</summary>
    public string Key { get; init; } = "";

    /// <summary>"WORK ORDER n" as the terminal last showed it; -1 unknown. It moves up when an earlier order is collected.</summary>
    public int Number { get; init; } = -1;

    /// <summary>The refining method, from the quote; "" unknown.</summary>
    public string Method { get; init; } = "";

    /// <summary>Total cost in aUEC, from the quote; -1 unknown.</summary>
    public double Cost { get; init; } = -1;

    /// <summary>True when Started is the moment the order was placed (its quote was seen and matched).</summary>
    public bool Quoted { get; init; }

    /// <summary>What goes in and comes out, as far as the terminal showed it.</summary>
    public IReadOnlyList<RefineryPart> Parts { get; init; } = [];

    /// <summary>When a terminal last showed it; null for typed ones.</summary>
    public DateTimeOffset? Seen { get; init; }

    /// <summary>When a terminal or the game log said it was done; null while not known.</summary>
    public DateTimeOffset? Completed { get; init; }

    public DateTimeOffset DoneAt => Started + Duration;

    public bool IsDone(DateTimeOffset now) => Completed is not null || now >= DoneAt;

    /// <summary>Time left, never below zero.</summary>
    public TimeSpan Left(DateTimeOffset now) => IsDone(now) ? TimeSpan.Zero : DoneAt - now;
}

/// <summary>Refinery times as the terminal shows them ("2d 4h 13m", "1h 05m 30s", "45m") and as typed ("1:23", "1:23:45").</summary>
public static partial class RefineryTime
{
    /// <summary>The longest order accepted (a guard against a slip of the keyboard).</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(14);

    [GeneratedRegex(@"^\s*(?:(\d+)\s*d)?\s*(?:(\d+)\s*h)?\s*(?:(\d+)\s*m(?:in)?)?\s*(?:(\d+)\s*s)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Units();

    [GeneratedRegex(@"^\s*(\d+):(\d{1,2})(?::(\d{1,2}))?\s*$")]
    private static partial Regex Clock();

    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (Clock().Match(text) is { Success: true } c)
        {
            var h = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture);
            var m = int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture);
            var s = c.Groups[3].Success ? int.Parse(c.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            if (m > 59 || s > 59) return false;
            time = new TimeSpan(h, m, s);
        }
        else if (Units().Match(text) is { Success: true } u && (u.Groups[1].Success || u.Groups[2].Success || u.Groups[3].Success || u.Groups[4].Success))
        {
            static int Get(Group g) => g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
            time = new TimeSpan(Get(u.Groups[1]), Get(u.Groups[2]), Get(u.Groups[3]), Get(u.Groups[4]));
        }
        else if (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            time = TimeSpan.FromMinutes(minutes); // a bare number is minutes
        else
            return false;
        return time > TimeSpan.Zero && time <= Longest;
    }

    /// <summary>"2d 4h", "1h 05m", "12m 30s", "40s".</summary>
    public static string Format(TimeSpan time)
    {
        if (time <= TimeSpan.Zero) return "0s";
        var t = TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds));
        if (t.Days > 0) return $"{t.Days}d {t.Hours}h";
        if (t.Hours > 0) return $"{t.Hours}h {t.Minutes:00}m";
        if (t.Minutes > 0) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }
}

/// <summary>
/// The player's refinery orders, kept in their own file beside the settings (a bad orders file never costs the settings).
/// Load never throws: a missing or corrupt file gives an empty book, and a corrupt one is kept as &lt;path&gt;.bad.
/// With no path the book lives in memory only.
/// </summary>
public sealed class RefineryBook
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string? _path;
    private readonly List<RefineryOrder> _orders = [];

    public RefineryBook(string? path = null)
    {
        _path = path is null ? null : Path.GetFullPath(path);
    }

    /// <summary>Soonest done first.</summary>
    public IReadOnlyList<RefineryOrder> Orders => _orders.OrderBy(o => o.DoneAt).ToList();

    /// <summary>Why the last load found nothing usable, or null.</summary>
    public string? LoadProblem { get; private set; }

    public int DoneCount(DateTimeOffset now) => _orders.Count(o => o.IsDone(now));

    public RefineryOrder Add(string station, string contents, double scu, DateTimeOffset started, TimeSpan duration)
    {
        var order = new RefineryOrder(Guid.NewGuid().ToString("N"), station.Trim(), contents.Trim(), Math.Max(0, scu), started, duration);
        _orders.Add(order);
        Save();
        return order;
    }

    /// <summary>Every order, in the order they were added.</summary>
    public IReadOnlyList<RefineryOrder> All => _orders.ToList();

    public RefineryOrder? Find(string id) => _orders.FirstOrDefault(o => o.Id == id);

    /// <summary>
    /// Adds <paramref name="order"/>, or puts it in place of the one with its Id. Saved unless <paramref name="save"/> is
    /// false (a change only of when it was last seen is not worth a write every second).
    /// </summary>
    public void Put(RefineryOrder order, bool save = true)
    {
        ArgumentNullException.ThrowIfNull(order);
        var at = _orders.FindIndex(o => o.Id == order.Id);
        if (at >= 0) _orders[at] = order;
        else _orders.Add(order);
        if (save) Save();
    }

    /// <summary>Takes an order off the book (collected, or cancelled).</summary>
    public bool Remove(string id)
    {
        if (_orders.RemoveAll(o => o.Id == id) == 0) return false;
        Save();
        return true;
    }

    public void Load()
    {
        LoadProblem = null;
        _orders.Clear();
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<RefineryOrder>>(File.ReadAllText(_path, Encoding.UTF8), Json) ?? [];
            _orders.AddRange(loaded
                .Where(o => o is { Id: not null, Station: not null, Contents: not null } && o.Duration > TimeSpan.Zero)
                .Select(o => o with
                {
                    Key = o.Key ?? "",
                    Method = o.Method ?? "",
                    Parts = (o.Parts ?? []).Where(p => p is { Material: not null }).ToList(),
                }));
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            LoadProblem = $"Refinery orders file was not valid; kept as {Path.GetFileName(_path)}.bad.";
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadProblem = $"Refinery orders file could not be read ({e.Message}).";
        }
    }

    private void Save()
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_orders, Json), Encoding.UTF8);
        File.Move(temp, _path, overwrite: true);
    }
}
