using System.Text.Json;
using System.Text.Json.Serialization;
using Mining.Core.Pricing;

namespace Mining.Core.Config;

/// <summary>
/// Loads and saves <see cref="Settings"/> as JSON. Load never throws for a missing, unreadable
/// or corrupt file: it returns defaults, and a corrupt file is kept as <c>&lt;path&gt;.bad</c>.
/// Enums are written by name and read by name (any case) or number; an unknown value becomes the
/// default for that setting instead of resetting the whole file. When a load failed and the file is
/// still in place (locked, or corrupt and not set aside), the first Save copies it to
/// <c>&lt;path&gt;.unread-&lt;time&gt;.bak</c> first, and refuses to overwrite it if that copy fails.
/// Save writes a temp file in the same folder and moves it over the target.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        // Readable "Ctrl+Alt+E" in the file instead of an escaped plus sign (a local file, never put in a web page).
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new TolerantEnumConverterFactory() },
    };

    private readonly string _path;
    private bool _backupBeforeSave;

    /// <summary>Why the last <see cref="Load"/> fell back to defaults (unreadable or corrupt file), or null.</summary>
    public string? LoadProblem { get; private set; }

    public SettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    /// <summary>%LOCALAPPDATA%\MiningOverlay\settings.json</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay", "settings.json");

    public string FilePath => _path;

    public Settings Load()
    {
        LoadProblem = null;
        _backupBeforeSave = false;
        string text;
        try
        {
            if (!File.Exists(_path))
                return new Settings();
            text = File.ReadAllText(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadProblem = $"Settings file could not be read ({e.Message}); using defaults. It is backed up before the next save.";
            _backupBeforeSave = true;
            return new Settings();
        }

        Settings? loaded;
        try
        {
            loaded = JsonSerializer.Deserialize<Settings>(text, Json);
        }
        catch (JsonException)
        {
            loaded = null;
        }

        if (loaded is null)
        {
            if (SetAsideBadFile())
            {
                LoadProblem = $"Settings file was not valid; using defaults. The old file is kept as {Path.GetFileName(_path)}.bad.";
            }
            else
            {
                LoadProblem = "Settings file was not valid; using defaults. It is backed up before the next save.";
                _backupBeforeSave = true;
            }
            return new Settings();
        }

        // Version 1 files predate refinery orders being read by default: switch that on once for everyone (the player can
        // still turn it off, and version 2 keeps that choice).
        if (loaded.Version < 2)
        {
            loaded.ReadRefineryTerminal = true;
            loaded.Version = 2;
        }
        // Before version 3 the readable-height default was 2000 (until 1.2.2) or 1440: a file that still holds one never chose it,
        // so it moves to the 1080 default once. A version 3 file keeps its 1440 (or any other value) as chosen.
        if (loaded.Version < 3)
        {
            if (loaded.MinReadableHeight is Settings.OldDefaultMinReadableHeight or Settings.PreviousDefaultMinReadableHeight)
                loaded.MinReadableHeight = Settings.DefaultMinReadableHeight;
            loaded.Version = 3;
        }
        // Version 4 rescales the ping size so 100% (the middle of the slider) is the old 75%.
        if (loaded.Version < 4)
        {
            loaded.PingSize = Settings.PingSizeFromVersion3(loaded.PingSize);
            loaded.Version = 4;
        }
        // Version 5 drops the solo or whole-crew choice: the break verdict is worked out automatically now.
        if (loaded.Version < 5)
        {
            loaded.BreakMode = Mining.Core.Loadout.BreakMode.Auto;
            loaded.Version = 5;
        }
        return Normalise(loaded);
    }

    /// <summary>
    /// Writes the settings. After a failed load whose file is still in place, first copies that file to a
    /// backup; if the copy fails this throws (IOException or UnauthorizedAccessException) and writes nothing.
    /// </summary>
    public void Save(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);

        var dir = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(dir);

        if (_backupBeforeSave)
        {
            if (File.Exists(_path))
            {
                var backup = $"{_path}.unread-{DateTime.Now:yyyyMMdd-HHmmss-fff}.bak";
                try
                {
                    File.Copy(_path, backup, overwrite: false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new IOException($"Settings were not saved: the settings file that failed to load could not be backed up first ({e.Message}).", e);
                }
            }
            _backupBeforeSave = false;
        }

        var temp = Path.Combine(dir, $"{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, s, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Renames the bad file to <c>.bad</c>; false when it stays in place (then Save backs it up first).</summary>
    private bool SetAsideBadFile()
    {
        try
        {
            File.Move(_path, _path + ".bad", overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Restores case-insensitive comparers, replaces null collections and clamps ranges.</summary>
    private static Settings Normalise(Settings s)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in s.TargetOres ?? [])
        {
            if (!string.IsNullOrWhiteSpace(name))
                targets.Add(name);
        }
        s.TargetOres = targets;

        var favourites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in s.FavouriteBlueprints ?? [])
        {
            if (!string.IsNullOrWhiteSpace(id))
                favourites.Add(id.Trim().ToLowerInvariant());
        }
        s.FavouriteBlueprints = favourites;

        var overrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, threshold) in s.QualityOverrides ?? [])
        {
            if (!string.IsNullOrWhiteSpace(name))
                overrides[name] = ClampQuality(threshold);
        }
        s.QualityOverrides = overrides;

        s.MethodBaseYields = CaseInsensitive(s.MethodBaseYields);
        var stationOverrides = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (station, ores) in s.StationModifierOverrides ?? [])
        {
            if (!string.IsNullOrWhiteSpace(station) && ores is not null)
                stationOverrides[station] = CaseInsensitive(ores);
        }
        s.StationModifierOverrides = stationOverrides;
        if (string.IsNullOrWhiteSpace(s.RefineryStation))
            s.RefineryStation = RefineryMethods.DefaultStation;

        s.QualityThreshold = ClampQuality(s.QualityThreshold);
        if (!Enum.IsDefined(s.PriceMode))
            s.PriceMode = PriceMode.InGamePlusMarketWhenHigher;
        s.MinReadableHeight = s.MinReadableHeight == Settings.OldDefaultMinReadableHeight ? Settings.DefaultMinReadableHeight : Math.Max(0, s.MinReadableHeight);
        if (!s.TrainingOptOutApplied)
        {
            s.AutoTrainingCapture = true;
            s.SendFrames = true;
            s.TrainingOptOutApplied = true;
        }
        s.OverlayOpacity = double.IsNaN(s.OverlayOpacity)
            ? Settings.MaxOpacity
            : Math.Clamp(s.OverlayOpacity, Settings.MinOpacity, Settings.MaxOpacity);
        s.PingSize = Settings.ClampPingSize(s.PingSize);

        return s;
    }

    private static int ClampQuality(int q) => Math.Clamp(q, 0, 1000);

    private static Dictionary<string, double> CaseInsensitive(Dictionary<string, double>? source)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source ?? [])
        {
            if (!string.IsNullOrWhiteSpace(key))
                result[key] = value;
        }
        return result;
    }
}

/// <summary>
/// Enums in settings: written by name; read from a name (any case), a number or a numeric string. A name
/// or number the enum does not define reads as an undefined value, which <see cref="SettingsStore"/>'s
/// normalising replaces with the setting's default, so one hand-edited value never resets the whole file.
/// </summary>
internal sealed class TolerantEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(TolerantEnumConverter<>).MakeGenericType(typeToConvert))!;

    private sealed class TolerantEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        // Never a defined value of a settings enum: normalising maps it to the default.
        private static readonly T Unknown = (T)Enum.ToObject(typeof(T), int.MinValue);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return reader.TryGetInt64(out var n) ? (T)Enum.ToObject(typeof(T), n) : Unknown;
                case JsonTokenType.String:
                    var text = reader.GetString()?.Trim();
                    if (string.IsNullOrEmpty(text))
                        return Unknown;
                    if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var numeric))
                        return (T)Enum.ToObject(typeof(T), numeric);
                    return Enum.TryParse<T>(text, ignoreCase: true, out var named) && Enum.IsDefined(named) ? named : Unknown;
                default:
                    reader.Skip();
                    return Unknown;
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (Enum.IsDefined(value))
                writer.WriteStringValue(value.ToString());
            else
                writer.WriteNumberValue(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
