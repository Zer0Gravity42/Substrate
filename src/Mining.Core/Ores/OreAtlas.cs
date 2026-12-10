using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mining.Core.Ores;

/// <summary>A place an ore is found: system, place, kind (planet, moon, belt...), and its share there when a source gives one (0..1).</summary>
public sealed record OrePlace(string System, string Place, string? Kind, double? Share);

/// <summary>
/// A crafting blueprint that takes the ore, and in how many of its slots. <paramref name="NoKnownSource"/>: it is in the
/// game's data but in no mission reward pool, so no known way to get it (it may still come from somewhere the data does not show).
/// </summary>
public sealed record OreBlueprint(string Name, int? Slots, string? Category, bool NoKnownSource = false);

/// <summary>What the Ore Finder knows about one ore beyond the catalog: where it is found and what it is made into.</summary>
public sealed record OreFacts(IReadOnlyList<OrePlace> Places, IReadOnlyList<OreBlueprint> Blueprints)
{
    public static OreFacts None { get; } = new([], []);
}

/// <summary>
/// Where each ore is found and what it feeds, from the app's own table (Data/ore-atlas.json, built from public game data;
/// its "about" names the sources and dates). Ores the table does not cover get <see cref="OreFacts.None"/>.
/// </summary>
public sealed class OreAtlas
{
    private const string ResourceName = "Mining.Core.Data.ore-atlas.json";
    private const string LocalResourceName = "Mining.Core.Data.ore-atlas.local.json";
    private static readonly Lazy<OreAtlas> DefaultAtlas = new(LoadDefault);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, OreFacts> _ores;

    private OreAtlas(Dictionary<string, OreFacts> ores, string? source)
    {
        _ores = ores;
        Source = source;
    }

    public static OreAtlas Default => DefaultAtlas.Value;

    public static OreAtlas Empty { get; } = new(new(StringComparer.OrdinalIgnoreCase), null);

    /// <summary>Where the figures come from and how fresh they are, for the page's footnote.</summary>
    public string? Source { get; }

    public OreFacts For(string oreName) =>
        oreName is not null && _ores.TryGetValue(oreName, out var facts) ? facts : OreFacts.None;

    /// <summary>Every system named in the table, in a fixed order (Stanton, Pyro, Nyx, then any others by name).</summary>
    public IReadOnlyList<string> Systems =>
        _ores.Values.SelectMany(f => f.Places).Select(p => p.System).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => Array.IndexOf(KnownSystems, s) is var i && i >= 0 ? i : KnownSystems.Length).ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static readonly string[] KnownSystems = ["Stanton", "Pyro", "Nyx"];

    /// <summary>The ores found at a place, most common there first.</summary>
    public IReadOnlyList<(string Ore, OrePlace Place)> AtPlace(string system, string place) =>
        _ores.SelectMany(kv => kv.Value.Places.Where(p =>
                    string.Equals(p.System, system, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Place, place, StringComparison.OrdinalIgnoreCase))
                .Select(p => (kv.Key, p)))
            .OrderByDescending(x => x.p.Share ?? -1).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Reads the table. Places and blueprints with no name are dropped; shares outside 0..1 become unknown.</summary>
    public static OreAtlas Load(Stream json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var dto = JsonSerializer.Deserialize<AtlasDto>(json, Json) ?? throw new FormatException("ore atlas is empty");
        var ores = new Dictionary<string, OreFacts>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, o) in dto.Ores ?? [])
        {
            if (string.IsNullOrWhiteSpace(name) || o is null) continue;
            var places = (o.Places ?? [])
                .Where(p => p is { System: { Length: > 0 }, Place: { Length: > 0 } })
                .Select(p => p with { Share = p.Share is >= 0 and <= 1 ? p.Share : null })
                .OrderByDescending(p => p.Share ?? -1).ToList();
            var blueprints = (o.Blueprints ?? [])
                .Where(b => b is { Name: { Length: > 0 } })
                .OrderByDescending(b => b.Slots ?? 0).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
            ores[name.Trim()] = new OreFacts(places, blueprints);
        }
        return new OreAtlas(ores, dto.Source);
    }

    private static OreAtlas LoadDefault()
    {
        // A local table (Data/ore-atlas.local.json, git-ignored) wins where this build has one; otherwise the committed one
        // (SCMDB's extract of the game files, credited in NOTICE).
        var assembly = typeof(OreAtlas).Assembly;
        using var stream = assembly.GetManifestResourceStream(LocalResourceName) ?? assembly.GetManifestResourceStream(ResourceName);
        return stream is null ? Empty : Load(stream);
    }

    private sealed class AtlasDto
    {
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("ores")] public Dictionary<string, OreDto?>? Ores { get; set; }
    }

    private sealed class OreDto
    {
        [JsonPropertyName("places")] public List<OrePlace>? Places { get; set; }
        [JsonPropertyName("blueprints")] public List<OreBlueprint>? Blueprints { get; set; }
    }
}
