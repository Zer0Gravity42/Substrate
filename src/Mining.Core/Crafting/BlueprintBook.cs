using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mining.Core.Crafting;

/// <summary>
/// The crafting blueprints and the properties their qualities change. Read from Data/blueprints.json (built from the game's own files by
/// scripts/Update-Blueprints.ps1); a local file (Data/blueprints.local.json, git-ignored) wins where this build has one.
/// </summary>
public sealed class BlueprintBook
{
    private const string ResourceName = "Mining.Core.Data.blueprints.json";
    private const string LocalResourceName = "Mining.Core.Data.blueprints.local.json";
    private static readonly Lazy<BlueprintBook> DefaultBook = new(LoadDefault);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, Blueprint> _byId;
    private readonly Dictionary<string, BlueprintProperty> _properties;

    private BlueprintBook(IReadOnlyList<Blueprint> all, Dictionary<string, BlueprintProperty> properties, string? source)
    {
        All = all;
        _properties = properties;
        Source = source;
        _byId = new Dictionary<string, Blueprint>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in all) _byId.TryAdd(b.Id, b);
    }

    public static BlueprintBook Default => DefaultBook.Value;

    public static BlueprintBook Empty { get; } = new([], new(StringComparer.OrdinalIgnoreCase), null);

    /// <summary>Every blueprint, in the order the data file gives them.</summary>
    public IReadOnlyList<Blueprint> All { get; }

    /// <summary>Where the figures come from and when they were extracted, for the page's footnote.</summary>
    public string? Source { get; }

    public Blueprint? Find(string id) => id is not null && _byId.TryGetValue(id, out var b) ? b : null;

    /// <summary>The property's display name and direction; an unknown key is shown as itself, higher is better.</summary>
    public BlueprintProperty Property(string key) =>
        key is not null && _properties.TryGetValue(key, out var p) ? p : new BlueprintProperty(key ?? "", key ?? "", false);

    /// <summary>
    /// Reads the data file. Blueprints with no name or no id are dropped, ingredients with no name too; a blank property name keeps its key.
    /// Throws <see cref="FormatException"/> when the file is empty or not the expected shape.
    /// </summary>
    public static BlueprintBook Load(Stream json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var dto = JsonSerializer.Deserialize<BookDto>(json, Json) ?? throw new FormatException("blueprint data is empty");
        var properties = new Dictionary<string, BlueprintProperty>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in dto.Properties ?? [])
        {
            if (string.IsNullOrWhiteSpace(p?.Key)) continue;
            properties[p.Key] = new BlueprintProperty(p.Key, string.IsNullOrWhiteSpace(p.Name) ? p.Key : p.Name, p.LowerIsBetter);
        }

        var all = new List<Blueprint>();
        foreach (var b in dto.Blueprints ?? [])
        {
            if (b is null || string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Name)) continue;
            var slots = (b.Slots ?? [])
                .Where(s => s is { Ingredient: { Length: > 0 } })
                .Select(s => new BlueprintSlot(
                    s!.Name ?? "", s.Ingredient!.Trim(), s.IsOre, s.Quantity is >= 0 ? s.Quantity : 0, Math.Clamp(s.MinQuality, 0, 1000),
                    (s.Effects ?? []).Where(e => e is { Property: { Length: > 0 } })
                        .Select(e => new QualityEffect(e!.Property!, (e.Bands ?? []).Where(x => x is not null).Select(x => new QualityBand(x!.Start, x.End, x.AtStart, x.AtEnd)).ToList(), e.Additive))
                        .ToList()))
                .ToList();
            var givers = (b.Sources ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            all.Add(new Blueprint(b.Id.Trim().ToLowerInvariant(), b.Name.Trim(), b.Type ?? "", b.Subtype, b.Maker, b.Seconds, b.NoKnownSource, b.IsDefault, slots, givers));
        }
        return new BlueprintBook(all, properties, dto.Source);
    }

    private static BlueprintBook LoadDefault()
    {
        var assembly = typeof(BlueprintBook).Assembly;
        using var stream = assembly.GetManifestResourceStream(LocalResourceName) ?? assembly.GetManifestResourceStream(ResourceName);
        return stream is null ? Empty : Load(stream);
    }

    private sealed class BookDto
    {
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("properties")] public List<PropertyDto?>? Properties { get; set; }
        [JsonPropertyName("blueprints")] public List<BlueprintDto?>? Blueprints { get; set; }
    }

    private sealed class PropertyDto
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public bool LowerIsBetter { get; set; }
    }

    private sealed class BlueprintDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Type { get; set; }
        public string? Subtype { get; set; }
        public string? Maker { get; set; }
        public int Seconds { get; set; }
        public bool NoKnownSource { get; set; }
        public bool IsDefault { get; set; }
        public List<string>? Sources { get; set; }
        public List<SlotDto?>? Slots { get; set; }
    }

    private sealed class SlotDto
    {
        public string? Name { get; set; }
        public string? Ingredient { get; set; }
        public bool IsOre { get; set; }
        public double Quantity { get; set; }
        public int MinQuality { get; set; }
        public List<EffectDto?>? Effects { get; set; }
    }

    private sealed class EffectDto
    {
        public string? Property { get; set; }
        public bool Additive { get; set; }
        public List<BandDto?>? Bands { get; set; }
    }

    private sealed class BandDto
    {
        public int Start { get; set; }
        public int End { get; set; }
        public double AtStart { get; set; }
        public double AtEnd { get; set; }
    }
}
