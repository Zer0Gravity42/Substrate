using System.Reflection;
using System.Text.Json;

namespace Mining.Core.Ores;

/// <summary>
/// The qualities each ore comes in: since 4.8 an ore spawns with one of a few set values (seven, and a rare perfect 1000),
/// so a quality that is none of its ore's values is a misread, or a patch that changed them. The Blueprints page snaps a typed quality
/// to these values. The table ships with the app (<c>Data/ore-quality.json</c>, read from the game files' quality bands by
/// <c>scripts/blueprints/make_ore_quality.py</c>); a local <c>Data/ore-quality.local.json</c> adds to it. Without any table every
/// quality fits, nothing is checked and nothing snaps.
/// </summary>
public sealed class OreQualities
{
    private const string ResourceName = "Mining.Core.Data.ore-quality.json";
    private const string LocalResourceName = "Mining.Core.Data.ore-quality.local.json";
    private static readonly Lazy<OreQualities> DefaultTable = new(LoadDefault);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, int[]> _ores;

    private OreQualities(Dictionary<string, int[]> ores, string? source)
    {
        _ores = ores;
        Source = source;
    }

    public static OreQualities Default => DefaultTable.Value;

    /// <summary>A table that knows no ore: every quality fits.</summary>
    public static OreQualities Empty { get; } = new([], null);

    /// <summary>Where the values come from, or null for an empty table.</summary>
    public string? Source { get; }

    /// <summary>Whether the table holds values for <paramref name="ore"/>.</summary>
    public bool Knows(string ore) => Find(ore) is not null;

    /// <summary>The ore's qualities, ascending; empty for an ore the table does not know.</summary>
    public IReadOnlyList<int> ValuesOf(string ore) => Find(ore) ?? [];

    /// <summary>
    /// The qualities a blueprint can be given for the ore: quality 0 and then the ore's values; empty for an ore the table does not
    /// know. No band in the game files comes out at 0 (it is only the floor of the lowest band), but the game's blueprints allow for it:
    /// 1,386 ingredient slots in 4.10.201 need at least 1, so material at 0 exists. Crafting only: <see cref="Fits"/> still treats a
    /// panel reading of 0 as off-band.
    /// </summary>
    public IReadOnlyList<int> CraftingValuesOf(string ore) => Find(ore) is { } values ? [0, .. values] : [];

    /// <summary>
    /// Whether <paramref name="quality"/> is one the ore comes in. True for an ore the table does not know (nothing to
    /// check it against).
    /// </summary>
    public bool Fits(string ore, int quality) => Find(ore) is not { } values || Array.IndexOf(values, quality) >= 0;

    /// <summary>
    /// The value of <paramref name="ore"/> nearest to <paramref name="quality"/>, and not below <paramref name="atLeast"/> (a blueprint's
    /// least quality). A quality half way between two values goes to the lower one: it never claims better ore than was typed. An ore the
    /// table does not know, or one with no value at or above <paramref name="atLeast"/>, gets <paramref name="quality"/> back unchanged.
    /// </summary>
    public int Snap(string ore, int quality, int atLeast = 0) =>
        Find(ore) is { } values ? Snap(values, quality, atLeast) : quality;

    /// <summary><see cref="Snap(string, int, int)"/> on a list of values already found.</summary>
    public static int Snap(IReadOnlyList<int> values, int quality, int atLeast = 0)
    {
        var allowed = values.Where(v => v >= atLeast).ToArray();
        return allowed.Length == 0 ? quality : Nearest(allowed, quality);
    }

    /// <summary>The value in <paramref name="values"/> nearest to <paramref name="quality"/>; the lower one on a tie; the quality itself when there are none.</summary>
    public static int Nearest(IReadOnlyList<int> values, int quality)
    {
        if (values.Count == 0) return quality;
        var best = values[0];
        foreach (var v in values)
        {
            var gap = Math.Abs((long)v - quality);
            var bestGap = Math.Abs((long)best - quality);
            if (gap < bestGap || (gap == bestGap && v < best)) best = v;
        }
        return best;
    }

    /// <summary>
    /// The ore's values. A name the table does not hold as written is tried without an ore mark at the end: the blueprints call the
    /// harvested kind "Saldynium ore", and a panel row reads "GOLD (ORE)".
    /// </summary>
    private int[]? Find(string ore)
    {
        var key = Key(ore);
        if (key.Length == 0) return null;
        if (_ores.TryGetValue(key, out var values)) return values;
        foreach (var mark in new[] { "ORE", "RAW", "GEM" })
            if (key.Length > mark.Length && key.EndsWith(mark, StringComparison.Ordinal) && _ores.TryGetValue(key[..^mark.Length], out values))
                return values;
        return null;
    }

    /// <summary>"Aluminium" and "Aluminum", "Pressurized Ice" and "pressurized  ice" are one key: letters and digits, upper case.</summary>
    private static string Key(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var key = new string(name.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return key == "ALUMINIUM" ? "ALUMINUM" : key;
    }

    /// <summary>Reads a table: <c>{ "source": "...", "ores": { "Gold": [359, 553, ...] } }</c>. A later table's ore replaces an earlier one's.</summary>
    public static OreQualities Load(params Stream[] tables)
    {
        var ores = new Dictionary<string, int[]>();
        string? source = null;
        foreach (var stream in tables)
        {
            var dto = JsonSerializer.Deserialize<Dto>(stream, Json) ?? throw new FormatException("ore quality table is empty");
            source ??= dto.Source;
            foreach (var (name, values) in dto.Ores ?? [])
            {
                var clean = (values ?? []).Where(v => v is >= 1 and <= 1000).Distinct().Order().ToArray();
                if (clean.Length > 0 && Key(name).Length > 0) ores[Key(name)] = clean;
            }
        }
        return new OreQualities(ores, source);
    }

    private static OreQualities LoadDefault()
    {
        try
        {
            var assembly = typeof(OreQualities).Assembly;
            var streams = new List<Stream>();
            foreach (var name in new[] { ResourceName, LocalResourceName })
                if (assembly.GetManifestResourceStream(name) is { } s) streams.Add(s);
            try
            {
                return streams.Count == 0 ? Empty : Load([.. streams]);
            }
            finally
            {
                foreach (var s in streams) s.Dispose();
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or IOException)
        {
            return Empty; // a damaged table must never stop the reader: nothing is checked
        }
    }

    private sealed class Dto
    {
        public string? Source { get; set; }
        public Dictionary<string, int[]?>? Ores { get; set; }
    }
}
