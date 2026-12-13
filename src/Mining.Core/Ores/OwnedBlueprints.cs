using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mining.Core.Ores;

/// <summary>
/// The blueprints the player has been given, learned from the game's own log: each time one arrives the game logs a
/// "Received Blueprint: name" notification. Only those names are kept; nothing else from the log is stored.
/// </summary>
public sealed partial class OwnedBlueprintBook
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly SortedSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _scanned = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new(); // a scan on a pool thread and the page read the same book

    public OwnedBlueprintBook(string? path = null)
    {
        _path = path is null ? null : Path.GetFullPath(path);
    }

    public IReadOnlyCollection<string> Names { get { lock (_gate) return [.. _names]; } }

    public int Count { get { lock (_gate) return _names.Count; } }

    /// <summary>Why the last load or scan went wrong, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>"Antium Core Maroon" and "JS-400 [MIL-S2-A]" and "js-400" compare by letters and digits only, ignoring any bracketed grade.</summary>
    public static string Key(string name) =>
        new([.. BracketedPart().Replace(name ?? "", "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    public bool Has(string name)
    {
        if (Key(name) is not { Length: > 0 } key) return false;
        lock (_gate) return _names.Any(n => Key(n) == key);
    }

    /// <summary>The names of blueprints received, from log lines, in the order seen (repeats kept). Unresolved "@item_" names are skipped.</summary>
    public static IReadOnlyList<string> Parse(IEnumerable<string> lines)
    {
        var found = new List<string>();
        foreach (var line in lines)
        {
            if (!line.Contains("Received Blueprint", StringComparison.Ordinal)) continue;
            if (ReceivedLine().Match(line) is { Success: true } m && m.Groups[1].Value.Trim() is { Length: > 0 } name && name[0] != '@')
                found.Add(name);
        }
        return found;
    }

    /// <summary>The names the last <see cref="Scan"/> found that were not known before, in the order found.</summary>
    public IReadOnlyList<string> LastAdded { get; private set; } = [];

    /// <summary>
    /// Reads Game.log and the saved logs beside it (logbackups) in the game's folder, from where the last scan stopped: a saved log
    /// already read is skipped, and Game.log is read only past what was read before (from the start when it is shorter, which means the
    /// game made a new one). The log is read while the game may have it open. With <paramref name="currentOnly"/> only Game.log is
    /// looked at, for a quick check while playing. Returns how many new blueprints were found.
    /// </summary>
    public int Scan(string liveFolder, bool currentOnly = false)
    {
        Problem = null;
        LastAdded = [];
        if (!Directory.Exists(liveFolder)) { Problem = "The game folder was not found."; return 0; }
        var current = Path.Combine(liveFolder, "Game.log");
        var files = new List<string>();
        try
        {
            var backups = Path.Combine(liveFolder, "logbackups");
            if (!currentOnly && Directory.Exists(backups)) files.AddRange(Directory.EnumerateFiles(backups, "*.log"));
            if (File.Exists(current)) files.Add(current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"The game folder could not be read ({e.Message}).";
            return 0;
        }

        var added = new List<string>();
        var changed = false;
        foreach (var file in files)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long offset;
                lock (_gate) offset = _scanned.TryGetValue(file, out var seen) ? seen : 0;
                if (stream.Length == offset) continue;
                if (stream.Length < offset) offset = 0; // a new log under the same name
                var isCurrent = string.Equals(file, current, StringComparison.OrdinalIgnoreCase);
                var names = new List<string>();
                var end = ReadNames(stream, offset, toEnd: !isCurrent, names);
                lock (_gate)
                {
                    foreach (var name in names) if (_names.Add(name)) added.Add(name);
                    _scanned[file] = end;
                }
                changed = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Problem = $"A game log could not be read ({e.Message}).";
            }
        }
        if (changed) Save();
        LastAdded = added;
        return added.Count;
    }

    /// <summary>
    /// Reads the file from <paramref name="offset"/> a megabyte at a time, collecting received-blueprint names. Returns where the next
    /// read should start: after the last whole line, so a line the game is still writing is read again once it is finished
    /// (unless <paramref name="toEnd"/>, for a log that is finished).
    /// </summary>
    private static long ReadNames(FileStream stream, long offset, bool toEnd, List<string> names)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[1 << 20];
        var carry = new MemoryStream();
        long position = offset;
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            position += n;
            var start = 0;
            while (start < n)
            {
                var i = Array.IndexOf(buffer, (byte)'\n', start, n - start);
                if (i < 0) { carry.Write(buffer, start, n - start); break; }
                carry.Write(buffer, start, i - start);
                TakeLine(carry, names);
                start = i + 1;
            }
        }
        if (toEnd) { TakeLine(carry, names); return position; }
        return position - carry.Length;
    }

    private static void TakeLine(MemoryStream line, List<string> names)
    {
        if (line.Length > 0 && line.GetBuffer().AsSpan(0, (int)line.Length).IndexOf("Received Blueprint"u8) >= 0)
            names.AddRange(Parse([Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length)]));
        line.SetLength(0);
    }

    private static readonly string[] Channels = ["LIVE", "PTU", "EPTU", "TECH-PREVIEW", "HOTFIX"];

    /// <summary>
    /// The game's channel folder (LIVE, PTU, EPTU, TECH-PREVIEW or HOTFIX), looked for in the usual places on every fixed
    /// drive. When there are several, the one whose Game.log was written last is the one being played; with no logs, LIVE
    /// comes first. Null when none is found.
    /// </summary>
    public static string? FindLiveFolder(IEnumerable<string>? roots = null)
    {
        var drives = roots ?? DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName);
        var parents = new[] { @"Program Files\Roberts Space Industries\StarCitizen", @"Roberts Space Industries\StarCitizen", @"Games\StarCitizen" };
        return NewestChannel(drives.SelectMany(drive => parents.SelectMany(parent => Channels.Select(channel => Path.Combine(drive, parent, channel)))));
    }

    /// <summary>
    /// The game folder the player chose on the Settings page (the StarCitizen folder, or its LIVE or PTU folder). It is the folder
    /// itself when it holds Game.log, else the channel folder whose log was written last. Null when the choice is blank, missing, or
    /// holds no channel folder, so the usual places are searched instead.
    /// </summary>
    public static string? ChosenFolder(string? chosen)
    {
        if (string.IsNullOrWhiteSpace(chosen)) return null;
        try
        {
            var folder = Path.GetFullPath(chosen.Trim());
            if (!Directory.Exists(folder)) return null;
            if (File.Exists(Path.Combine(folder, "Game.log"))) return folder;
            return NewestChannel(Channels.Select(channel => Path.Combine(folder, channel)));
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The game folder to read: the player's choice when it holds a game log (see <see cref="ChosenFolder"/>), else the usual places.</summary>
    public static string? ResolveLiveFolder(string? chosen) => ChosenFolder(chosen) ?? FindLiveFolder();

    /// <summary>Of these folders that exist, the one whose Game.log was written last; with no logs, the first one.</summary>
    private static string? NewestChannel(IEnumerable<string> folders)
    {
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            var log = Path.Combine(folder, "Game.log");
            var time = File.Exists(log) ? File.GetLastWriteTimeUtc(log) : DateTime.MinValue;
            if (best is null || time > bestTime) (best, bestTime) = (folder, time);
        }
        return best;
    }

    public void Load()
    {
        Problem = null;
        lock (_gate) { _names.Clear(); _scanned.Clear(); }
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var dto = JsonSerializer.Deserialize<Dto>(File.ReadAllText(_path, Encoding.UTF8), Json);
            lock (_gate)
            {
                foreach (var n in dto?.Names ?? []) if (!string.IsNullOrWhiteSpace(n)) _names.Add(n);
                foreach (var (k, v) in dto?.Scanned ?? []) _scanned[k] = v;
            }
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            Problem = $"The owned-blueprints file was not valid; kept as {Path.GetFileName(_path)}.bad.";
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"The owned-blueprints file could not be read ({e.Message}).";
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            Dto dto;
            lock (_gate) dto = new Dto { Names = [.. _names], Scanned = new(_scanned) };
            File.WriteAllText(temp, JsonSerializer.Serialize(dto, Json), Encoding.UTF8);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"The owned-blueprints file could not be saved ({e.Message}).";
        }
    }

    [GeneratedRegex(@"Added notification ""Received Blueprint: (.+?): "" \[")]
    private static partial Regex ReceivedLine();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex BracketedPart();

    private sealed class Dto
    {
        public List<string>? Names { get; set; }
        public Dictionary<string, long>? Scanned { get; set; }
    }
}
