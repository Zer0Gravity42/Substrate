using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mining.Core.Training;

/// <summary>What the server has accepted so far, and today's totals against the caps. Kept as one small JSON file in the training folder.</summary>
public sealed class UploadState
{
    public const string FileName = "upload-state.json";

    public List<SentRecord> Sent { get; set; } = [];

    /// <summary>Captures the server refused or the cutter could not make. They stay local and are not tried again.</summary>
    public List<string> Rejected { get; set; } = [];

    /// <summary>The UTC day <see cref="FilesToday"/> and <see cref="BytesToday"/> count, as yyyy-MM-dd.</summary>
    public string? Day { get; set; }

    public int FilesToday { get; set; }

    public long BytesToday { get; set; }

    /// <summary>One accepted file: the capture name it came from (with any crop suffix), its SHA-256 and where the server put it.</summary>
    public sealed record SentRecord(string Name, string Sha256, string Key, string SentAtUtc);

    /// <summary>Reads the state, or an empty one when the file is missing or unreadable (the server overwrites a repeat, so that is safe).</summary>
    public static UploadState Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<UploadState>(File.ReadAllText(path)) ?? new UploadState();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new UploadState();
        }
    }

    /// <summary>Writes the state through a temporary file, so a crash never leaves half a file.</summary>
    public void Save(string path)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, path, overwrite: true);
    }

    public bool Has(string name) => Sent.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    public void Record(SentRecord record) => Sent.Add(record);

    public bool IsRejected(string name) => Rejected.Contains(name, StringComparer.Ordinal);

    public void MarkRejected(string name)
    {
        if (!IsRejected(name)) Rejected.Add(name);
    }

    /// <summary>Counts a file against today's caps, starting the count afresh on a new UTC day.</summary>
    public void CountToday(DateOnly today, long bytes)
    {
        var key = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Day != key) { Day = key; FilesToday = 0; BytesToday = 0; }
        FilesToday++;
        BytesToday += bytes;
    }

    public (int Files, long Bytes) TodayFor(DateOnly today) =>
        Day == today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? (FilesToday, BytesToday) : (0, 0);
}

/// <summary>A capture waiting to go: its PNG and sidecar in the auto folder.</summary>
public sealed record UploadItem(string Name, string PngPath, string JsonPath, DateTime WrittenUtc);

/// <summary>
/// Finds the captures that may go: a PNG with a readable sidecar, named like a capture, not yet sent, and not written in
/// the last <see cref="Settle"/> (the game may still be writing it). Oldest first.
/// </summary>
public static class UploadQueue
{
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);

    private static readonly Regex CaptureName = new(@"^(argo|gatac|misc|drake)-fov\d{2,3}-\d{4}\.png$", RegexOptions.CultureInvariant);

    public static bool IsCaptureName(string name) => CaptureName.IsMatch(name);

    public static IReadOnlyList<UploadItem> Scan(string autoFolder, DateTime nowUtc, UploadState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!Directory.Exists(autoFolder)) return [];

        var items = new List<UploadItem>();
        foreach (var png in Directory.EnumerateFiles(autoFolder, "*.png"))
        {
            var name = Path.GetFileName(png);
            if (!IsCaptureName(name) || state.Has(name) || state.IsRejected(name)) continue;

            var json = Path.ChangeExtension(png, ".json");
            if (!File.Exists(json)) continue;
            var written = new[] { File.GetLastWriteTimeUtc(png), File.GetLastWriteTimeUtc(json) }.Max();
            if (nowUtc - written < Settle) continue;
            if (!SidecarReadable(json)) continue;

            items.Add(new UploadItem(name, png, json, written));
        }
        return items.OrderBy(i => i.WrittenUtc).ThenBy(i => i.Name, StringComparer.Ordinal).ToList();
    }

    private static bool SidecarReadable(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
