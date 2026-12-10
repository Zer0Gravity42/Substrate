namespace Mining.App.Services;

/// <summary>Where the app keeps its files: everything under one root, by default %LOCALAPPDATA%\MiningOverlay.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay"));

    public string Root { get; }

    /// <summary>Same file as <see cref="Mining.Core.Config.SettingsStore.DefaultPath"/> for the default root.</summary>
    public string Settings => Path.Combine(Root, "settings.json");

    /// <summary>The player's refinery orders (kept apart from the settings).</summary>
    public string RefineryOrders => Path.Combine(Root, "refinery-orders.json");
    public string RefineryLedger => Path.Combine(Root, "refinery-ledger.json");

    /// <summary>What the refinery order tracker made of each terminal reading and log notice, a line each (for checking the reader).</summary>
    public string RefineryNotes => Path.Combine(Root, "refinery-notes.txt");

    /// <summary>The player's own mining counts (see <see cref="Mining.Core.Stats.MiningStats"/>).</summary>
    public string Stats => Path.Combine(Root, "stats.json");

    /// <summary>The player's mining career: permanent counts and earned achievements (see <see cref="Mining.Core.Career.CareerStore"/>).</summary>
    public string Career => Path.Combine(Root, "career.json");

    /// <summary>The Discord sign-in (its token sealed for this Windows user). No file means signed out.</summary>
    public string Account => Path.Combine(Root, "account.json");

    /// <summary>An online save waiting to be merged in at the next start.</summary>
    public string RestorePending => Path.Combine(Root, "restore-pending.json");

    /// <summary>The career files an online save covers.</summary>
    public Mining.Core.Account.CloudRestore.Files CareerFiles => new(RestorePending, RefineryLedger, Stats, Career);

    /// <summary>Stats summaries made for sharing and not sent yet (only while sharing is on).</summary>
    public string StatsOutbox => Path.Combine(Root, "stats-outbox");

    /// <summary>The blueprint names read from the game's log.</summary>
    public string OwnedBlueprints => Path.Combine(Root, "owned-blueprints.json");

    public string Templates => Path.Combine(Root, "templates");
    public string DigitTemplates => Path.Combine(Templates, "digits");
    public string IconTemplates => Path.Combine(Templates, "icons");

    /// <summary>The Argo panel templates.</summary>
    public string PanelTemplates => Path.Combine(Templates, "panel");

    public string Fonts => Path.Combine(Root, "fonts");
    public string Sessions => Path.Combine(Root, "sessions");

    /// <summary>Session logs of replay runs, kept apart from real play.</summary>
    public string ReplaySessions => Path.Combine(Sessions, "replay");

    public string Misreads => Path.Combine(Root, "misreads");
    /// <summary>The run log of unclear reads (CSV and crops).</summary>
    public string Reads => Path.Combine(Root, "reads");
    public string UnknownTags =>Path.Combine(Root, "unknown-tags");
    public string PriceCache => Path.Combine(Root, "cache", "uex-commodities.json");
    public string YieldCache => Path.Combine(Root, "cache", "uex-refineries-yields.json");
    public string MarketCache => Path.Combine(Root, "cache", "uex-marketplace-listings.json");
}
