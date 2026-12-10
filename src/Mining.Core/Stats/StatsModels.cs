namespace Mining.Core.Stats;

/// <summary>
/// The player's own lifetime counts, kept in stats.json on this PC. They never leave the PC on their own: sharing (off by
/// default) sends a separate summary, see <see cref="ShareBuffer"/>.
/// </summary>
public sealed class StatsCounters
{
    /// <summary>Distinct rocks whose scan panel was read. The same rock seen again within <see cref="RockMemory.Hold"/> counts once.</summary>
    public int RocksScanned { get; set; }

    /// <summary>Scanned rocks the saved loadout can break, by the break verdict.</summary>
    public int RocksCanBreak { get; set; }

    /// <summary>Scanned rocks the saved loadout cannot break, by the break verdict.</summary>
    public int RocksCannotBreak { get; set; }

    /// <summary>Scanned rocks where the break verdict was unsure.</summary>
    public int RocksBreakUnsure { get; set; }

    /// <summary>
    /// Rocks actually finished (fractured or mined out). Nothing feeds this yet: the app cannot see a rock break, and Game.log
    /// records no break event. <see cref="MiningStats.RockFinished"/> is where such a signal plugs in once one is found.
    /// </summary>
    public int RocksFinished { get; set; }

    /// <summary>Pings read, by state: match, complex, no_match, unclear, salvage, ground. Each sighting counts once.</summary>
    public Dictionary<string, int> PingsByState { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Distinct scanned rocks that held each ore (catalog names only).</summary>
    public Dictionary<string, int> ScansPerOre { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Times the app was started (live, not replay).</summary>
    public int Sessions { get; set; }

    /// <summary>Minutes the app was open.</summary>
    public long SessionMinutes { get; set; }

    public int RefineryOrdersAdded { get; set; }

    public int RefineryOrdersCompleted { get; set; }
}

/// <summary>One ore of a rock: its catalog name ("Inert" or "Unknown" otherwise), its share in percent and its quality.</summary>
public sealed record OreShare(string Ore, double Pct, int? Quality);

/// <summary>
/// One distinct rock the scan panel was read for, as it goes into a shared summary. The day is UTC and has no time; the
/// system is only one Game.log named; the ping is the last matched far-scan signature within a minute before the panel.
/// Verdict is can, cannot, unsure or null (no loadout or no figures).
/// </summary>
public sealed record RockRecord(string Day, string? Build, string? System, string? Ship, string? Hud, IReadOnlyList<OreShare> Ores,
    double? Mass, double? Resistance, double? Instability, double? Scu, string? Badge, int? Ping, string? Verdict, string? BreakMode,
    bool Confident);

/// <summary>How many times one ping was read on one UTC day: its signature, state, and the ore and count it resolved to (a match only).</summary>
public sealed class PingCount
{
    public string Day { get; set; } = "";
    public int Signature { get; set; }
    public string State { get; set; } = "";
    public string? Ore { get; set; }
    public int? Count { get; set; }
    public int N { get; set; }
}

/// <summary>
/// The reader's own counts for one setup: HUD maker, game FOV, frame height and reader mode. Attempted is every ping and
/// panel looked at, Unclear the unclear pings and invalid panels; Reasons splits them by the reader's own categories.
/// </summary>
public sealed class ReaderCount
{
    public string Hud { get; set; } = "";
    public int Fov { get; set; }
    public int Height { get; set; }
    public string Mode { get; set; } = "";
    public long Attempted { get; set; }
    public long Succeeded { get; set; }
    public long Unclear { get; set; }
    public Dictionary<string, long> Reasons { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Distinct rocks scanned on one UTC day with one loadout: the ship, its heads and modules, and the gadget.</summary>
public sealed class LoadoutCount
{
    public string Day { get; set; } = "";
    public string? Ship { get; set; }
    public List<string> Heads { get; set; } = [];
    public List<string> Modules { get; set; } = [];
    public string? Gadget { get; set; }
    public int N { get; set; }
}

/// <summary>An unexpected error the app caught: the exception's type name and a hash of its stack (method names only, never paths).</summary>
public sealed class CrashCount
{
    public string Type { get; set; } = "";
    public string Stack { get; set; } = "";
    public int N { get; set; }
}

/// <summary>Refined SCU of one material on one UTC day, summed over the finished orders (so the total survives the row cap).</summary>
public sealed class ResourceDay
{
    public string Day { get; set; } = "";
    public string Material { get; set; } = "";
    public double Scu { get; set; }
}

/// <summary>One UTC day of use: minutes Substrate was open, how many times it was started, and minutes the game window was found.</summary>
public sealed class UsageDay
{
    public string Day { get; set; } = "";
    public int Minutes { get; set; }
    public int Sessions { get; set; }
    public int GameMinutes { get; set; }
}

/// <summary>Minutes in one ship (its class id from Game.log, such as ARGO_MOLE) on one UTC day.</summary>
public sealed class ShipDay
{
    public string Day { get; set; } = "";
    public string Ship { get; set; } = "";
    public int Minutes { get; set; }
}

/// <summary>
/// What has been gathered for the next shared summary since the last one was made. It exists only while sharing is on;
/// switching sharing off drops it. Capped so a summary stays small.
/// </summary>
public sealed class ShareBuffer
{
    public const int MaxRocks = 400;
    public const int MaxPingRows = 600;
    public const int MaxReaderRows = 100;
    public const int MaxLoadoutRows = 100;
    public const int MaxCrashRows = 20;
    public const int MaxPages = 30;
    public const int MaxAccountEvents = 12;
    public const int MaxOpenedDays = 14;
    public const int MaxRefineryRows = 200;
    public const int MaxResourceRows = 400;
    public const int MaxRoutePlaces = 60;
    public const int MaxRouteDays = 14;
    public const int MaxUsageDays = 14;
    public const int MaxShipRows = 100;
    public const int MaxHotkeyNames = 30;
    public const int MaxSettingNames = 60;

    public List<RockRecord> Rocks { get; set; } = [];

    /// <summary>Rocks read after <see cref="MaxRocks"/> was reached: counted, not kept.</summary>
    public int RocksLeftOut { get; set; }

    public List<PingCount> Pings { get; set; } = [];
    public List<ReaderCount> Reader { get; set; } = [];
    public List<LoadoutCount> Loadouts { get; set; } = [];
    public List<CrashCount> Crashes { get; set; } = [];

    /// <summary>Finished refinery orders, one row per material (see <see cref="LedgerEntry"/>); at most <see cref="MaxRefineryRows"/>.</summary>
    public List<Refining.LedgerEntry> RefineryRows { get; set; } = [];

    /// <summary>Rows finished after <see cref="MaxRefineryRows"/> was reached: counted, not kept (their SCU is still in <see cref="Resources"/>).</summary>
    public int RefineryRowsLeftOut { get; set; }

    /// <summary>Refined SCU per UTC day and material.</summary>
    public List<ResourceDay> Resources { get; set; } = [];

    /// <summary>The places flown to, by UTC day, in order with repeats collapsed; at most <see cref="MaxRoutePlaces"/> a day and <see cref="MaxRouteDays"/> days.</summary>
    public Dictionary<string, List<string>> Routes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Places after a day's <see cref="MaxRoutePlaces"/> were reached: counted, not kept.</summary>
    public int RoutePlacesLeftOut { get; set; }

    /// <summary>Minutes open, starts and game minutes per UTC day (the newest <see cref="MaxUsageDays"/>).</summary>
    public List<UsageDay> UsageDays { get; set; } = [];

    public List<ShipDay> ShipMinutes { get; set; } = [];

    /// <summary>UEX price fetches tried and how many of them failed.</summary>
    public int PriceLookups { get; set; }
    public int PriceFailures { get; set; }

    /// <summary>Discord link events by short name (signIn, saveOk, saveFailed, ...): how often, never who. Shared only.</summary>
    public Dictionary<string, int> AccountEvents { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Times each hotkey action was used, by action name.</summary>
    public Dictionary<string, int> Hotkeys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Times each setting was changed, by property name (never the value).</summary>
    public Dictionary<string, int> SettingsChanged { get; set; } = new(StringComparer.Ordinal);

    /// <summary>How the game is captured: "wgc" (the game window) or "gdi" (a screen copy); null when not known.</summary>
    public string? Capture { get; set; }

    /// <summary>Times each page of the app window was opened.</summary>
    public Dictionary<string, int> Pages { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The UTC days (yyyy-MM-dd, oldest first, at most <see cref="MaxOpenedDays"/>) the app was started on while sharing was on.</summary>
    public List<string> OpenedDays { get; set; } = [];

    public int Sessions { get; set; }
    public long SessionMinutes { get; set; }
    public int RefineryAdded { get; set; }
    public int RefineryCompleted { get; set; }
    public int UpdateNoticeShown { get; set; }
    public int UpdateAccepted { get; set; }
    public int UpdateFailed { get; set; }

    /// <summary>The newest game build number Game.log gave, if any.</summary>
    public string? GameBuild { get; set; }

    /// <summary>The newest game frame size read (the game window's client area).</summary>
    public int ScreenWidth { get; set; }
    public int ScreenHeight { get; set; }

    /// <summary>Nothing new since the last summary.</summary>
    public bool IsEmpty =>
        Rocks.Count == 0 && RocksLeftOut == 0 && Pings.Count == 0 && Reader.Count == 0 && Loadouts.Count == 0 && Crashes.Count == 0
        && RefineryRows.Count == 0 && RefineryRowsLeftOut == 0 && Resources.Count == 0 && Routes.Count == 0 && RoutePlacesLeftOut == 0
        && UsageDays.Count == 0 && ShipMinutes.Count == 0 && PriceLookups == 0 && PriceFailures == 0 && Hotkeys.Count == 0 && SettingsChanged.Count == 0
        && Pages.Count == 0 && OpenedDays.Count == 0 && Sessions == 0 && SessionMinutes == 0 && RefineryAdded == 0 && RefineryCompleted == 0
        && UpdateNoticeShown == 0 && UpdateAccepted == 0 && UpdateFailed == 0 && AccountEvents.Count == 0;
}

/// <summary>The sharing side of stats.json: present only while sharing is on.</summary>
public sealed class ShareState
{
    /// <summary>When the last summary was made (UTC), or null when none has been yet.</summary>
    public DateTime? LastSummaryUtc { get; set; }

    public ShareBuffer Pending { get; set; } = new();
}

/// <summary>The whole of stats.json.</summary>
public sealed class StatsFile
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public StatsCounters Lifetime { get; set; } = new();

    public ShareState? Share { get; set; }
}

/// <summary>The saved loadout, as names: the ship, each seat's head, every module fitted, and the gadget.</summary>
public sealed record StatsLoadout(string? Ship, IReadOnlyList<string> Heads, IReadOnlyList<string> Modules, string? Gadget)
{
    /// <summary>The loadout in the settings (heads and modules from the saved seat entries; blanks left out).</summary>
    public static StatsLoadout From(Config.Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var entries = (s.LoadoutHeads ?? []).Select(Loadout.RigEntry.Parse).ToList();
        return new StatsLoadout(
            string.IsNullOrWhiteSpace(s.LoadoutShip) ? null : s.LoadoutShip,
            entries.Select(e => e.Head).Where(h => h.Length > 0).ToList(),
            entries.SelectMany(e => e.Modules).Where(m => m.Length > 0).ToList(),
            string.IsNullOrWhiteSpace(s.LoadoutGadget) ? null : s.LoadoutGadget);
    }
}

/// <summary>
/// What the app knows around one read: the game build and star system from Game.log, the ship and HUD maker, the player's
/// FOV setting, the game frame size, the reader mode, the break mode and the loadout, and how to get a break verdict for a
/// rock. Only used for counting; nothing here is sent unless sharing is on.
/// </summary>
public sealed record StatsContext(string? GameBuild, string? System, string? Ship, string Hud, int Fov, int FrameWidth, int FrameHeight,
    string ReaderMode, string BreakMode, StatsLoadout? Loadout, Func<Reading.PanelReading, Loadout.BreakVerdict?>? Verdict = null);
