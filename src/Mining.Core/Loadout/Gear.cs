using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Mining.Core.Loadout;

/// <summary>A ship mining laser head. Power in the game's own units; resistance is the head's own factor in percent (+25 makes rock harder to break). Window is its change to the optimal charge window's size in percent (-40 narrows it).</summary>
public sealed record LaserHead(string Name, int Size, int ModuleSlots, double MaxPower, double MinPower, double ResistancePct, double OptimalRange, double MaxRange,
    double WindowPct = 0, double InstabilityPct = 0, double RatePct = 0);

/// <summary>A module in a head's slot. Power multiplies the head's power; resistance is its own factor in percent.</summary>
public sealed record MiningModule(string Name, string Kind, double PowerMultiplier, double ResistancePct, int? Uses, double WindowPct = 0, double InstabilityPct = 0, double RatePct = 0)
{
    /// <summary>An active module (Surge and the like) fires only for a while; a passive one is always on.</summary>
    public bool IsActive => string.Equals(Kind, "active", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A gadget stuck on the rock. Its changes in percent apply to the rock itself, for every head: resistance (the break), instability,
/// the optimal charge window's size and rate, and cluster (how much useful ore survives the break). Only resistance enters the
/// break model; the rest guide <see cref="GadgetAdvisor"/>. A table without them gives zeros.
/// </summary>
public sealed record Gadget(string Name, double ResistancePct, double InstabilityPct = 0, double WindowPct = 0, double RatePct = 0, double ClusterPct = 0);

/// <summary>One head seat of a ship: the hardpoint size it takes and the head it comes with.</summary>
public sealed record ShipSeat(string Name, int Size, bool Swappable, string? DefaultHead);

public sealed record MiningShip(string Name, IReadOnlyList<ShipSeat> Seats);

/// <summary>
/// The mining gear tables: heads, modules, gadgets and ships. Data/mining-gear.json is made from Star Citizen's own game files by
/// scripts/Update-Gear.ps1 (the figures belong to Cloud Imperium Games).
/// </summary>
public sealed class GearCatalog
{
    private const string ResourceName = "Mining.Core.Data.mining-gear.json";
    private static readonly Lazy<GearCatalog> DefaultCatalog = new(LoadDefault);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public GearCatalog(string? source, IEnumerable<LaserHead> heads, IEnumerable<MiningModule> modules, IEnumerable<Gadget> gadgets, IEnumerable<MiningShip> ships)
    {
        Source = source;
        Heads = heads.ToList();
        Modules = modules.ToList();
        Gadgets = gadgets.ToList();
        Ships = ships.ToList();
    }

    public static GearCatalog Default => DefaultCatalog.Value;

    public static GearCatalog Empty { get; } = new(null, [], [], [], []);

    public string? Source { get; }
    public IReadOnlyList<LaserHead> Heads { get; }
    public IReadOnlyList<MiningModule> Modules { get; }
    public IReadOnlyList<Gadget> Gadgets { get; }
    public IReadOnlyList<MiningShip> Ships { get; }

    public bool IsEmpty => Ships.Count == 0 || Heads.Count == 0;

    public LaserHead? FindHead(string? name) => Heads.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
    public MiningModule? FindModule(string? name) => Modules.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
    public Gadget? FindGadget(string? name) => Gadgets.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
    /// <summary>The ship of that name, ignoring case and accents: "Gatac Hyun" finds the "Gatac Hyūn".</summary>
    public MiningShip? FindShip(string? name) => Ships.FirstOrDefault(s => SameName(s.Name, name));

    /// <summary>Whether two gear names are the same once case and accents are set aside.</summary>
    public static bool SameName(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>The name trimmed and without accents.</summary>
    internal static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>The heads a seat takes: its own size (a fixed seat only its default).</summary>
    public IReadOnlyList<LaserHead> HeadsFor(ShipSeat seat) =>
        seat.Swappable ? Heads.Where(h => h.Size == seat.Size).ToList() : Heads.Where(h => string.Equals(h.Name, seat.DefaultHead, StringComparison.OrdinalIgnoreCase)).ToList();

    public static GearCatalog Load(Stream json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var dto = JsonSerializer.Deserialize<Dto>(json, Json) ?? throw new FormatException("gear table is empty");
        return new GearCatalog(
            dto.Source,
            (dto.Heads ?? []).Where(h => !string.IsNullOrWhiteSpace(h.Name) && h.MaxPower > 0),
            (dto.Modules ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Name)),
            (dto.Gadgets ?? []).Where(g => !string.IsNullOrWhiteSpace(g.Name)),
            (dto.Ships ?? []).Where(s => !string.IsNullOrWhiteSpace(s.Name) && s.Seats is { Count: > 0 }));
    }

    private static GearCatalog LoadDefault()
    {
        var assembly = typeof(GearCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        return stream is null ? Empty : Load(stream);
    }

    private sealed class Dto
    {
        public string? Source { get; set; }
        public List<LaserHead>? Heads { get; set; }
        public List<MiningModule>? Modules { get; set; }
        public List<Gadget>? Gadgets { get; set; }
        public List<MiningShip>? Ships { get; set; }
    }
}
