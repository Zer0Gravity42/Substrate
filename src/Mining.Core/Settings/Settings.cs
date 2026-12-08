using Mining.Core.Pricing;

namespace Mining.Core.Config;

/// <summary>
/// User settings, persisted by <see cref="SettingsStore"/>. Keys of TargetOres, QualityOverrides,
/// MethodBaseYields and StationModifierOverrides are case-insensitive; the store restores those
/// comparers on load.
/// </summary>
public sealed class Settings
{
    public const double MinOpacity = 0.3;
    public const double MaxOpacity = 1.0;

    public int Version { get; set; } = 1;

    /// <summary>Ore names, case-insensitive.</summary>
    public HashSet<string> TargetOres { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Global quality threshold, 0..1000.</summary>
    public int QualityThreshold { get; set; } = 800;

    /// <summary>Per-ore quality thresholds, keyed by ore name (case-insensitive).</summary>
    public Dictionary<string, int> QualityOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool SoundsOn { get; set; } = true;
    public bool SpeakQuality { get; set; } = false;

    /// <summary>Hard ceiling for <see cref="SoundVolume"/> (about -6 dB), even if the file is edited by hand.</summary>
    public const double MaxSoundVolume = 0.5;

    public const double DefaultSoundVolume = 0.2;

    private double _soundVolume = DefaultSoundVolume;

    /// <summary>
    /// Master alert volume, linear 0..<see cref="MaxSoundVolume"/>. Clamped on set (and so on load);
    /// NaN becomes the default.
    /// </summary>
    public double SoundVolume
    {
        get => _soundVolume;
        set => _soundVolume = ClampSoundVolume(value);
    }

    public static double ClampSoundVolume(double volume) =>
        double.IsNaN(volume) ? DefaultSoundVolume : Math.Clamp(volume, 0.0, MaxSoundVolume);

    /// <summary>Optional second "can I mine this" check; null means off.</summary>
    public int? MaxMassKg { get; set; }

    public bool ShowSellValue { get; set; } = true;
    public bool ShowRawRead { get; set; } = false;

    /// <summary>In-game price, plus the player-market figure when it is much higher, or market only. Unknown values load as the default.</summary>
    public PriceMode PriceMode { get; set; } = PriceMode.InGamePlusMarketWhenHigher;

    /// <summary>UEX terminal name of the refinery used for the yield estimate; blank means the default.</summary>
    public string RefineryStation { get; set; } = RefineryMethods.DefaultStation;

    /// <summary>User base yields in percent, keyed by method name (case-insensitive); empty = defaults.</summary>
    public Dictionary<string, double> MethodBaseYields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>User yield modifiers in percentage points: station -> ore -> points (case-insensitive). Wins over UEX.</summary>
    public Dictionary<string, Dictionary<string, double>> StationModifierOverrides { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The overlay's scan-panel group follows the game's panel as the HUD sways with the ship (the owner's photos, 2026-12-04).
    /// Off pins it where it was first drawn.
    /// </summary>
    public bool FollowPanelDrift { get; set; } = true;

    /// <summary>The ship picked on the Loadout page (blank = none yet).</summary>
    public string LoadoutShip { get; set; } = "";

    /// <summary>One entry per head seat of that ship: the head, then its modules, separated by "|" (a blank module is an empty slot).</summary>
    public List<string> LoadoutHeads { get; set; } = [];

    /// <summary>The ships the player owns, each with its own rig. The Loadout settings above hold the active one's rig (see <c>Fleet</c>).</summary>
    public List<FleetShip> Fleet { get; set; } = [];

    /// <summary>The id of the active ship in <see cref="Fleet"/> (blank = none).</summary>
    public string ActiveShipId { get; set; } = "";

    /// <summary>The star system picked on the Scan page, or filled in from the game log (blank = not set).</summary>
    public string Location { get; set; } = "";

    /// <summary>The gadget on the rock for the Loadout page (blank = none).</summary>
    public string LoadoutGadget { get; set; } = "";

    /// <summary>
    /// The scanned rock's mass and resistance (as the panel showed them) when the gadget was applied in the app, or null. The same rock
    /// read later with its resistance lowered by the gadget is shown with it already (<see cref="Loadout.GadgetOnRock"/>).
    /// </summary>
    public double? LoadoutGadgetRockMassKg { get; set; }

    public double? LoadoutGadgetRockResistancePct { get; set; }

    /// <summary>The app window's theme (an id from the app's theme list); blank or unknown loads as the default, Graphite Gold.</summary>
    public string Theme { get; set; } = "graphite";

    /// <summary>Draws the most profitable ore (its SCU and quality) under the panel's rows. Kept under its old name so saved settings still load.</summary>
    public bool ShowTopLine { get; set; } = true;

    /// <summary>Colours the ore icon on the far-scan tag by the ore's rarity (Legendary, Epic, Rare, Uncommon, Common).</summary>
    public bool ShowRarityColour { get; set; } = true;

    /// <summary>Rings the quality figure of a row that meets its threshold.</summary>
    public bool ShowQualityRing { get; set; } = true;

    /// <summary>The CAN / CANNOT BREAK pill beside a read rock panel, from the saved rig (Loadout).</summary>
    public bool ShowBreakPill { get; set; } = true;

    /// <summary>
    /// Reads refinery work orders off the refinery terminal when one is on screen (not while mining). Off by default: the
    /// terminal reader has not yet been checked against captures of the terminal.
    /// </summary>
    public bool ReadRefineryTerminal { get; set; }

    /// <summary>The scanner's resistance already includes the first head's laser factor, so it is divided back out for the verdict.</summary>
    public bool ScanIncludesHead { get; set; }

    /// <summary>How the break verdict is worked out: one head on its own (Solo, the default) or the whole crew together.</summary>
    public Mining.Core.Loadout.BreakMode BreakMode { get; set; } = Mining.Core.Loadout.BreakMode.Solo;

    /// <summary>Counts active modules (Surge and the like) as fired in the break verdict. On by default, as the game runs them.</summary>
    public bool CountActiveModules { get; set; } = true;

    /// <summary>Looks for a newer release on GitHub when the app starts (the app window shows a quiet notice; nothing installs without a click).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Offers prereleases (tags such as v1.3.0-beta.1) as updates too. Off by default.</summary>
    public bool IncludePrereleases { get; set; }


    /// <summary>0.3..1.0; out-of-range values are clamped on load.</summary>
    public double OverlayOpacity { get; set; } = 1.0;

    /// <summary>
    /// Captured frames (the game window's client area) lower than this many pixels are not read
    /// (status ResolutionTooLow). Default 2000: below the 2160 px reference with room for a windowed or
    /// maximised game on a 4K screen (client about 2080-2120 px), well above 1440p. 0 reads every frame.
    /// Negative values become 0 on load.
    /// </summary>
    public int MinReadableHeight { get; set; } = DefaultMinReadableHeight;

    public const int DefaultMinReadableHeight = 2000;

    /// <summary>
    /// Global hotkeys as text such as "Alt+Shift+E" (Ctrl is avoided: held in the game it makes the ship go down): at least one of Ctrl/Alt/Shift/Win plus one key, no
    /// two the same. The app checks them (an invalid or duplicate value falls back to the defaults).
    /// </summary>
    public string EditModeHotkey { get; set; } = DefaultEditModeHotkey;

    public string ThatWasWrongHotkey { get; set; } = DefaultThatWasWrongHotkey;

    public string MuteHotkey { get; set; } = DefaultMuteHotkey;

    public const string DefaultEditModeHotkey = "Alt+Shift+E";
    public const string DefaultThatWasWrongHotkey = "Alt+Shift+W";
    public const string DefaultMuteHotkey = "Alt+Shift+M";

    /// <summary>Saves the last frame read, with what was read, as a training sample (see <see cref="Training.TrainingCapture"/>).</summary>
    public string TrainingCaptureHotkey { get; set; } = DefaultTrainingCaptureHotkey;

    public const string DefaultTrainingCaptureHotkey = "Alt+Shift+T";

    /// <summary>The HUD manufacturer in training-capture names: argo, gatac, misc or drake. Anything else loads as argo.</summary>
    public string TrainingManufacturer { get; set; } = Training.TrainingCapture.DefaultManufacturer;

    /// <summary>The game's FOV in training-capture names, 50..140; anything else loads as the default (86, the game's own default FOV).</summary>
    public int TrainingFov { get; set; } = Training.TrainingCapture.DefaultFov;

    /// <summary>Where training captures go (a full path outside any repository); blank loads as the default.</summary>
    public string TrainingFolder { get; set; } = Training.TrainingCapture.DefaultFolder;

    /// <summary>
    /// Saves training frames without a key press, only when the reader had trouble with one (see
    /// <see cref="Training.AutoCaptureGate"/>), into an "auto" folder inside <see cref="TrainingFolder"/>. On by default
    /// while the app is early (the tester opts out); 4K frames are about 10 MB each, and nothing leaves the PC this way.
    /// </summary>
    public bool AutoTrainingCapture { get; set; } = true;

    /// <summary>
    /// The tester's switch for sending hard frames to the developer. On by default while the app is early (the tester
    /// opts out), but nothing is sent until they have agreed to the consent text (see <see cref="Training.UploadPolicy"/>);
    /// the app asks once at start, and declining switches this off.
    /// </summary>
    public bool SendFrames { get; set; } = true;

    /// <summary>The consent text version the tester agreed to; 0 for none. Sending needs the current version.</summary>
    public int SendFramesConsentVersion { get; set; }

    /// <summary>Whether sent frames wait for the tester's approval, or go by themselves.</summary>
    public Training.UploadMode SendFramesMode { get; set; } = Training.UploadMode.SendByItself;

    /// <summary>The invite code, protected for this Windows user (DPAPI) and base64-encoded; null when none is saved.</summary>
    public string? SendFramesCodeProtected { get; set; }

    /// <summary>The player's switch for sharing anonymous mining stats. Off until they agree to the text (see <see cref="Stats.StatsPolicy"/>); separate from <see cref="SendFrames"/>.</summary>
    public bool ShareStats { get; set; }

    /// <summary>The sharing consent text version the player agreed to; 0 for none. Sharing needs the current version.</summary>
    public int ShareStatsConsentVersion { get; set; }

    /// <summary>The random ID (32 hex digits) that links a player's summaries; made when sharing is first switched on, replaced on request.</summary>
    public string? StatsInstallId { get; set; }

    /// <summary>The rock count at which the app window offers sharing once; -1 never again.</summary>
    public int StatsNoticeAtRocks { get; set; } = 20;

    /// <summary>
    /// The quality threshold for an ore: its override (exact key first, then compared case-insensitively,
    /// so a hand-built case-sensitive dictionary still works), else <see cref="QualityThreshold"/>.
    /// </summary>
    public int QualityThresholdFor(string oreName)
    {
        if (QualityOverrides is { } overrides && oreName is not null)
        {
            if (overrides.TryGetValue(oreName, out var exact))
                return exact;
            foreach (var (name, threshold) in overrides)
            {
                if (string.Equals(name, oreName, StringComparison.OrdinalIgnoreCase))
                    return threshold;
            }
        }
        return QualityThreshold;
    }

    /// <summary>Key: <c>$"{monitorKey}|{element}"</c>, element from <see cref="OverlayElements"/>.</summary>
    public Dictionary<string, ElementLayout> Layouts { get; set; } = new();

    public static string LayoutKey(string monitorKey, string element) => $"{monitorKey}|{element}";

    /// <summary>
    /// Where the overlay's scan-panel group is pinned, keyed by monitor key (the same key as <see cref="Layouts"/>
    /// before the "|element" part). Set once by the first validated panel read on that monitor; cleared by
    /// edit mode's reset of a panel element. Entries that are not usable are dropped on load.
    /// </summary>
    public Dictionary<string, PanelPin> PanelPins { get; set; } = new();

    /// <summary>
    /// Where the overlay's far-tag pop-up is pinned, keyed by monitor key like <see cref="PanelPins"/>. Set once by
    /// the first read tag drawn on that monitor; cleared by edit mode's reset of the far tag. Unusable entries are
    /// dropped on load.
    /// </summary>
    public Dictionary<string, FarTagPin> FarTagPins { get; set; } = new();

    /// <summary>The stored layout (clamped), or the default <see cref="ElementLayout"/> if none.</summary>
    public ElementLayout LayoutFor(string monitorKey, string element) =>
        Layouts.TryGetValue(LayoutKey(monitorKey, element), out var layout) && layout is not null
            ? layout.Clamped()
            : new ElementLayout();
}
