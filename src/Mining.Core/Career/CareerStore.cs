using System.Text;
using System.Text.Json;

namespace Mining.Core.Career;

/// <summary>
/// career.json: the career's permanent counts and the UTC day each achievement was earned (code to yyyy-MM-dd). Load never
/// throws: a missing file gives an empty career, a corrupt one is kept as &lt;path&gt;.bad, and one that could not be read is
/// never written over in this run. With no path it lives in memory only (replay, tests).
/// </summary>
public sealed class CareerStore(string? path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string? _path = path is null ? null : Path.GetFullPath(path);

    // The last load could not read the file (locked, no access). It may hold the player's history, so nothing is saved over it.
    private bool _unread;

    public CareerCounts Counts { get; private set; } = new();

    /// <summary>Earned achievements: code to the UTC day it was earned.</summary>
    public Dictionary<string, string> Unlocked { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Why the last load found nothing usable, or null.</summary>
    public string? LoadProblem { get; private set; }

    private sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public CareerCounts? Counts { get; set; }
        public Dictionary<string, string>? Unlocked { get; set; }
    }

    public void Load()
    {
        LoadProblem = null;
        _unread = false;
        Counts = new CareerCounts();
        Unlocked = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var shape = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_path, Encoding.UTF8), Json);
            Counts = Clean(shape?.Counts ?? new CareerCounts());
            foreach (var (code, day) in shape?.Unlocked ?? [])
                if (code is not null && day is not null) Unlocked[code] = day;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            LoadProblem = $"The career file was not valid; kept as {Path.GetFileName(_path)}.bad.";
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadProblem = $"The career file could not be read ({e.Message}).";
            _unread = true;
        }
    }

    public void Save()
    {
        if (_path is null || _unread) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new FileShape { Counts = Counts, Unlocked = Unlocked }, Json), Encoding.UTF8);
        File.Move(temp, _path, overwrite: true);
    }

    // JSON can hand back nulls for the collections; the rest of the code counts on them being there.
    private static CareerCounts Clean(CareerCounts c)
    {
        c.OreKinds = new HashSet<string>(c.OreKinds ?? [], StringComparer.Ordinal);
        c.Systems = new HashSet<string>(c.Systems ?? [], StringComparer.Ordinal);
        c.ClustersByDay = new Dictionary<string, int>(c.ClustersByDay ?? [], StringComparer.Ordinal);
        return c;
    }
}
