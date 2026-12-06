using System.Text.Json;

namespace Mining.Core.Ores;

/// <summary>How rare an ore is, the game's five tiers: Legendary rocks are the rarest and sign the lowest radar numbers.</summary>
public enum Rarity { Common, Uncommon, Rare, Epic, Legendary }

/// <summary>An ore: its name, its radar signature for one rock, and its rarity tier.</summary>
public sealed record Ore(string Name, int Signature, Rarity Rarity = Rarity.Common)
{
    /// <summary>
    /// The tier a signature falls in: the game gives each tier its own band of radar numbers (Legendary 3,170-3,200, Epic
    /// 3,370-3,400, Rare 3,540-3,600, Uncommon 3,825-3,900, Common 4,180-4,300 in 4.10).
    /// </summary>
    public static Rarity RarityOf(int signature) => signature switch
    {
        < 3300 => Rarity.Legendary,
        < 3500 => Rarity.Epic,
        < 3700 => Rarity.Rare,
        < 4000 => Rarity.Uncommon,
        _ => Rarity.Common,
    };
}

/// <summary>A panel name resolved against the catalog. Unknown: Ore == null and !IsInert.</summary>
public readonly record struct ResolvedName(Ore? Ore, bool IsInert);

public sealed class OreCatalog
{
    private const string ResourceName = "Mining.Core.Data.ores.json";
    private const string InertPanelName = "INERT MATERIALS";

    private static readonly Lazy<OreCatalog> DefaultCatalog = new(LoadDefault);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly IReadOnlyDictionary<Rarity, int> _maxRocks;

    /// <summary>The largest radar number worth reading (ground fields and salvage included); anything above is a misread.</summary>
    public const int DefaultMaxSignature = 250_000;

    /// <summary>The ground kinds a file without a "ground" list gets: ROC 4,000 x 1-30, hand 3,000 x 1-50, salvage 2,000 x 1-30.</summary>
    private static readonly GroundKind[] DefaultGround = [new("ROC", 4000, 30), new("Hand", 3000, 50), new("Salvage", 2000, 30)];

    private OreCatalog(IReadOnlyDictionary<Rarity, int> maxRocks, IReadOnlyList<Ore> ores, IReadOnlyList<GroundKind> ground, int maxSignature)
    {
        _maxRocks = maxRocks;
        MaxRocks = maxRocks.Values.Max();
        Ores = ores;
        Ground = ground;
        MaxSignature = maxSignature;
    }

    /// <summary>The ground deposits that sign a number of their own (ROC, hand, salvage), in the order they are listed.</summary>
    public IReadOnlyList<GroundKind> Ground { get; }

    /// <summary>The largest radar number worth reading; a bigger one is not a real signature.</summary>
    public int MaxSignature { get; }

    public static OreCatalog Default => DefaultCatalog.Value;

    /// <summary>The largest cluster limit of any rarity.</summary>
    public int MaxRocks { get; }

    /// <summary>
    /// The most rocks a cluster of this rarity holds. The game's own sizes are Legendary 2, Epic 3, Rare 4, Uncommon 5 and
    /// Common 6; the limits live in ores.json.
    /// </summary>
    public int MaxRocksFor(Rarity rarity) => _maxRocks[rarity];

    public IReadOnlyList<Ore> Ores { get; }

    public static OreCatalog Load(Stream json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var dto = JsonSerializer.Deserialize<CatalogDto>(json, JsonOptions)
            ?? throw new InvalidDataException("Ore catalog JSON is empty.");

        // maxRocksByRarity wins; a rarity it leaves out (or a file with only the old maxRocks) takes maxRocks.
        var byRarity = new Dictionary<Rarity, int>();
        foreach (var (key, value) in dto.MaxRocksByRarity ?? [])
        {
            if (!Enum.TryParse<Rarity>(key, ignoreCase: true, out var named))
                throw new InvalidDataException($"Unknown rarity '{key}' in maxRocksByRarity.");
            byRarity[named] = value;
        }
        var limits = new Dictionary<Rarity, int>();
        foreach (var rarity in Enum.GetValues<Rarity>())
        {
            var limit = byRarity.TryGetValue(rarity, out var own) ? own : dto.MaxRocks;
            if (limit < 1)
                throw new InvalidDataException($"Ore catalog needs a rock limit of at least 1 for {rarity} (maxRocksByRarity or maxRocks).");
            limits[rarity] = limit;
        }

        var ores = new List<Ore>();
        foreach (var entry in dto.Ores ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.Signature <= 0)
                throw new InvalidDataException("Ore catalog entries need a name and a positive signature.");
            var rarity = entry.Rarity is { Length: > 0 } r
                ? Enum.TryParse<Rarity>(r, ignoreCase: true, out var parsed) ? parsed : throw new InvalidDataException($"Unknown rarity '{r}' for {entry.Name}.")
                : Ore.RarityOf(entry.Signature);
            ores.Add(new Ore(entry.Name, entry.Signature, rarity));
        }

        var ground = new List<GroundKind>();
        foreach (var entry in dto.Ground ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.PerUnit <= 0 || entry.MaxCount < 1)
                throw new InvalidDataException("Ore catalog ground entries need a name, a positive perUnit and a maxCount of at least 1.");
            ground.Add(new GroundKind(entry.Name.Trim(), entry.PerUnit, entry.MaxCount));
        }

        return new OreCatalog(limits, ores.AsReadOnly(), dto.Ground is null ? DefaultGround : ground.AsReadOnly(),
            dto.MaxSignature > 0 ? dto.MaxSignature : DefaultMaxSignature);
    }

    public Ore? Find(string name)
    {
        foreach (var ore in Ores)
        {
            if (string.Equals(ore.Name, name, StringComparison.OrdinalIgnoreCase))
                return ore;
        }
        return null;
    }

    /// <summary>
    /// Names the scan panel prints that are not "catalog name" or "catalog name (suffix)", in capitals
    /// with single spaces, mapped to the catalog name they stand for: "RAW ICE" is Ice, "RAW SILICON" (seen on the owner's MOLE
    /// panels, 2026-12-04) is Silicon.
    /// </summary>
    public static IReadOnlyDictionary<string, string> PanelAliases { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["RAW ICE"] = "Ice", ["RAW SILICON"] = "Silicon" };

    /// <summary>
    /// Resolves a name as printed on the scan panel: "BEXALITE (RAW)" -> Bexalite, "INERT MATERIALS" -> inert,
    /// "RAW ICE" -> Ice (<see cref="PanelAliases"/>). A trailing parenthesised suffix is dropped, the rest
    /// trimmed (runs of spaces taken as one) and matched case-insensitively. Anything else gives
    /// Ore == null and IsInert == false.
    /// </summary>
    public ResolvedName ResolvePanelName(string printed)
    {
        if (string.IsNullOrWhiteSpace(printed))
            return default;

        var name = printed.Trim();
        // "BEXALITE (RAW)", or a long name cut at the panel's edge: "HEPHAESTANITE (R".
        var open = name.LastIndexOf('(');
        if (open > 0)
            name = name[..open].Trim();

        if (name.Length == 0)
            return default;

        if (string.Equals(name, InertPanelName, StringComparison.OrdinalIgnoreCase))
            return new ResolvedName(null, true);

        var single = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (PanelAliases.TryGetValue(single, out var alias))
            return new ResolvedName(Find(alias), false);

        return new ResolvedName(Find(name), false);
    }

    private static OreCatalog LoadDefault()
    {
        using var stream = typeof(OreCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' not found.");
        return Load(stream);
    }

    private sealed class CatalogDto
    {
        public int MaxRocks { get; set; }
        public Dictionary<string, int>? MaxRocksByRarity { get; set; }
        public int MaxSignature { get; set; }
        public List<GroundDto>? Ground { get; set; }
        public List<OreDto>? Ores { get; set; }
    }

    private sealed class GroundDto
    {
        public string? Name { get; set; }
        public int PerUnit { get; set; }
        public int MaxCount { get; set; }
    }

    private sealed class OreDto
    {
        public string? Name { get; set; }
        public int Signature { get; set; }
        public string? Rarity { get; set; }
    }
}
