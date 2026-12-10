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
    private readonly Dictionary<string, List<string>> _poolsOfBlueprint = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _poolSize = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BlueprintMission>> _missionsOfPool = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _rankOrder = new(StringComparer.OrdinalIgnoreCase);

    private BlueprintBook(IReadOnlyList<Blueprint> all, Dictionary<string, BlueprintProperty> properties, string? source,
        IReadOnlyList<string> ranks, IReadOnlyList<BlueprintMission> missions, IReadOnlyList<(string Id, IReadOnlyList<string> Blueprints)> pools)
    {
        All = all;
        _properties = properties;
        Source = source;
        Ranks = ranks;
        _byId = new Dictionary<string, Blueprint>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in all) _byId.TryAdd(b.Id, b);
        for (var i = 0; i < ranks.Count; i++) _rankOrder.TryAdd(ranks[i], i);
        foreach (var (id, members) in pools)
        {
            _poolSize[id] = members.Count;
            foreach (var bp in members)
            {
                if (!_poolsOfBlueprint.TryGetValue(bp, out var list)) _poolsOfBlueprint[bp] = list = [];
                if (!list.Contains(id, StringComparer.OrdinalIgnoreCase)) list.Add(id);
            }
        }
        foreach (var m in missions)
        {
            if (!_missionsOfPool.TryGetValue(m.Pool, out var list)) _missionsOfPool[m.Pool] = list = [];
            list.Add(m);
        }
    }

    public static BlueprintBook Default => DefaultBook.Value;

    public static BlueprintBook Empty { get; } = new([], new(StringComparer.OrdinalIgnoreCase), null, [], [], []);

    /// <summary>Every rank a mission can name, lowest first, as the game orders them. Ranks of different guilds share the order.</summary>
    public IReadOnlyList<string> Ranks { get; }

    /// <summary>Every mission that pays out a blueprint, with its contractor, title, rank and regions.</summary>
    public IReadOnlyList<BlueprintMission> Missions => _missionsOfPool.Values.SelectMany(x => x).ToList();

    /// <summary>
    /// Where this blueprint comes from, grouped by contractor and payout chance, best odds first. Empty when no mission pays it out.
    /// </summary>
    public IReadOnlyList<BlueprintSourceBlock> ObtainedFrom(Blueprint blueprint)
    {
        var blocks = new List<BlueprintSourceBlock>();
        if (!_poolsOfBlueprint.TryGetValue(blueprint.Id, out var pools)) return blocks;
        foreach (var pool in pools)
        {
            if (!_missionsOfPool.TryGetValue(pool, out var missions) || !_poolSize.TryGetValue(pool, out var size) || size <= 0) continue;
            foreach (var group in missions.GroupBy(m => (m.Contractor, m.Chance)))
            {
                var list = group.OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase).ThenBy(m => RankIndex(m.Rank)).ToList();
                var chance = group.Key.Chance;
                blocks.Add(new BlueprintSourceBlock(group.Key.Contractor, chance, pool, size, chance / size, list));
            }
        }
        return blocks.OrderByDescending(b => b.Odds).ThenBy(b => b.Contractor, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"Neutral to Head Contractor" for the lowest and highest of these ranks; "Any rank" when the game names none.</summary>
    public string RankRange(IEnumerable<string?> ranks)
    {
        var known = ranks.Where(r => r is not null && _rankOrder.ContainsKey(r)).Select(r => _rankOrder[r!]).ToList();
        if (known.Count == 0) return "Any rank";
        var low = Ranks[known.Min()];
        var high = Ranks[known.Max()];
        return low == high ? low : $"{low} to {high}";
    }

    private int RankIndex(string? rank) =>
        rank is not null && _rankOrder.TryGetValue(rank, out var i) ? i : int.MaxValue;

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

        var missions = new List<BlueprintMission>();
        foreach (var m in dto.Missions ?? [])
        {
            if (m is null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Pool) || string.IsNullOrWhiteSpace(m.Title)) continue;
            missions.Add(new BlueprintMission(m.Id, m.Contractor ?? "", m.Title.Trim(), string.IsNullOrWhiteSpace(m.Rank) ? null : m.Rank,
                (m.Regions ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToList(), m.Chance <= 0 ? 1 : m.Chance,
                m.Pool.Trim().ToLowerInvariant()));
        }
        var pools = (dto.Pools ?? [])
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id))
            .Select(p => (p!.Id!.Trim().ToLowerInvariant(), (IReadOnlyList<string>)(p.Blueprints ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim().ToLowerInvariant()).ToList()))
            .ToList();
        var ranks = (dto.Ranks ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToList();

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
            all.Add(new Blueprint(b.Id.Trim().ToLowerInvariant(), b.Name.Trim(), b.Type ?? "", b.Subtype, b.Maker, b.Seconds, b.NoKnownSource, b.IsDefault, slots, givers, b.NameFromFile));
        }
        return new BlueprintBook(all, properties, dto.Source, ranks, missions, pools);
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
        [JsonPropertyName("ranks")] public List<string?>? Ranks { get; set; }
        [JsonPropertyName("pools")] public List<PoolDto?>? Pools { get; set; }
        [JsonPropertyName("missions")] public List<MissionDto?>? Missions { get; set; }
    }

    private sealed class PoolDto
    {
        public string? Id { get; set; }
        public List<string?>? Blueprints { get; set; }
    }

    private sealed class MissionDto
    {
        public string? Id { get; set; }
        public string? Contractor { get; set; }
        public string? Title { get; set; }
        public string? Rank { get; set; }
        public List<string?>? Regions { get; set; }
        public double Chance { get; set; } = 1;
        public string? Pool { get; set; }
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
        public bool NameFromFile { get; set; }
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
