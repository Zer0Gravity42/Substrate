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

    /// <summary>
    /// 1: before refinery orders were read by default. 2: the one-time switch-on for version 1 files has been made.
    /// 3: the readable-height default moved to 1080, and the one-time move for files on the old 1440 or 2000 has been made.
    /// 4: the ping size scale moved so 100% is the old 75%, and version 3 sizes have been moved onto it.
    /// 5: the break verdict is automatic (solo, then the crew); a saved solo or crew choice is no longer read.
    /// </summary>
    public int Version { get; set; } = 5;

    /// <summary>Ore names, case-insensitive.</summary>
    public HashSet<string> TargetOres { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Favourite blueprints by id (their game id, case-insensitive). Ids not in the current data are kept.</summary>
    public HashSet<string> FavouriteBlueprints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Blueprint quantities in cSCU (hundredths of an SCU) rather than SCU. Off by default.</summary>
    public bool UseCubicScu { get; set; } = false;

    /// <summary>
    /// Blueprint qualities snap to the values each ore comes in (on), or stay as typed (off). On by default: a quality between two
    /// values is one no ore in the game has, so its result could never be crafted.
    /// </summary>
    public bool SnapBlueprintQualities { get; set; } = true;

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

    /// <summary>The last game version the game log named, with its channel ("4.10.201.48085 LIVE"; blank = never seen).</summary>
    public string LastGameVersion { get; set; } = "";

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

    /// <summary>The CAN / CANNOT BREAK pill beside a read rock panel, from the saved rig (Loadout).</summary>
    public bool ShowBreakPill { get; set; } = true;

    /// <summary>
    /// Reads refinery work orders off the refinery terminal when one is on screen (not while mining). On by default; a
    /// version 1 settings file is switched on once when it loads (see SettingsStore).
    /// </summary>
    public bool ReadRefineryTerminal { get; set; } = true;

    /// <summary>The scanner's resistance already includes the first head's laser factor, so it is divided back out for the verdict.</summary>
    public bool ScanIncludesHead { get; set; }

    /// <summary>How the break verdict is worked out: one head on its own (Solo, the default) or the whole crew together.</summary>
    public Mining.Core.Loadout.BreakMode BreakMode { get; set; } = Mining.Core.Loadout.BreakMode.Auto;

    /// <summary>Counts active modules (Surge and the like) as fired in the break verdict. On by default, as the game runs them.</summary>
    public bool CountActiveModules { get; set; } = true;

    /// <summary>Looks for a newer release on GitHub when the app starts (the app window shows a quiet notice; nothing installs without a click).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Offers prereleases (tags such as v1.3.0-beta.1) as updates too. Off by default.</summary>
    public bool IncludePrereleases { get; set; }


    /// <summary>0.3..1.0; out-of-range values are clamped on load.</summary>
    public double OverlayOpacity { get; set; } = 1.0;

    /// <summary>
    /// The ping tag's size on the overlay, 0.5..1.5, where 1.0 (the middle of the slider) is <see cref="PingBaseScale"/> times
    /// its size from the game's text. Out-of-range values are clamped on load. Version 3 files held 0.75..2.0 times the text size
    /// and move to this scale once (see SettingsStore).
    /// </summary>
    public double PingSize { get; set; } = 1.0;

    public const double MinPingSize = 0.5, MaxPingSize = 1.5;

    /// <summary>The tag's size at 100%, against its size from the game's text (the old 75%).</summary>
    public const double PingBaseScale = 0.75;

    /// <summary>A finite ping size pulled into 0.5..1.5; NaN or infinity becomes the default.</summary>
    public static double ClampPingSize(double size) =>
        double.IsFinite(size) ? Math.Clamp(size, MinPingSize, MaxPingSize) : 1.0;

    /// <summary>How much the ping tag is scaled from its size from the game's text, for a ping size.</summary>
    public static double PingTagScale(double pingSize) => PingBaseScale * ClampPingSize(pingSize);

    /// <summary>
    /// A version 3 ping size on the new scale: 1.0 was the old default, so it was never chosen and moves to the new 100%;
    /// any other value keeps its size on screen, to the nearest 5%.
    /// </summary>
    public static double PingSizeFromVersion3(double old) =>
        !double.IsFinite(old) || old == 1.0 ? 1.0 : ClampPingSize(Math.Round(old / PingBaseScale * 20, MidpointRounding.AwayFromZero) / 20);

    /// <summary>
    /// Captured frames (the game window's client area) lower than this many pixels are not read
    /// (status ResolutionTooLow). Default 1080, so 1080p screens (and everything larger) are read. 0 reads
    /// every frame. Negative values become 0 on load. Files from before version 3 that still hold the old defaults (2000, and 1440
    /// from 1.2.2 to 1.5.0) move to 1080 once; a version 3 file keeps whatever the player chose.
    /// </summary>
    public int MinReadableHeight { get; set; } = DefaultMinReadableHeight;

    public const int DefaultMinReadableHeight = 1080;

    /// <summary>The default before 1.2.2; a saved file that still holds it never chose it, so it moves to the new default.</summary>
    public const int OldDefaultMinReadableHeight = 2000;

    /// <summary>The default from 1.2.2 to 1.5.0; a version 1 or 2 file that still holds it never chose it, so it moves to the new default.</summary>
    public const int PreviousDefaultMinReadableHeight = 1440;

    /// <summary>
    /// Global hotkeys as text such as "Alt+Shift+W" (Ctrl is avoided: held in the game it makes the ship go down): at least one of Ctrl/Alt/Shift/Win plus one key, no
    /// two the same. The app checks them (an invalid or duplicate value falls back to the defaults).
    /// </summary>
    public string ThatWasWrongHotkey { get; set; } = DefaultThatWasWrongHotkey;

    public string MuteHotkey { get; set; } = DefaultMuteHotkey;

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
    /// "Send mining data to the developer to improve the app": the checkbox on the Scan page. On by default while the app
    /// is early; the tester opts out there (see <see cref="Training.UploadPolicy"/>).
    /// </summary>
    public bool SendFrames { get; set; } = true;

    /// <summary>
    /// Read the screen instead of the game window. Capturing the game window (Windows.Graphics.Capture) can make Windows draw a
    /// yellow border round the game; the screen copy never does, but the game has to stay visible and in front.
    /// </summary>
    public bool CaptureScreenCopy { get; set; }

    /// <summary>
    /// The game folder the player picked on the Settings page: the StarCitizen folder, or its LIVE or PTU folder, for a game installed
    /// somewhere the app does not look. Blank (the default) searches the usual places.
    /// </summary>
    public string GameFolder { get; set; } = "";

    /// <summary>
    /// Set once <see cref="AutoTrainingCapture"/> and <see cref="SendFrames"/> have been switched on for this install. Files
    /// saved while both defaulted to off never had a choice recorded, so the first load turns them on (the tester opts out
    /// from then on, and that choice is kept).
    /// </summary>
    public bool TrainingOptOutApplied { get; set; }

    /// <summary>Whether sent frames wait for the tester's approval, or go by themselves.</summary>
    public Training.UploadMode SendFramesMode { get; set; } = Training.UploadMode.SendByItself;

    /// <summary>The player's switch for sharing anonymous mining stats. Off until they agree to the text (see <see cref="Stats.StatsPolicy"/>); separate from <see cref="SendFrames"/>.</summary>
    public bool ShareStats { get; set; }

    /// <summary>The sharing consent text version the player agreed to; 0 for none. Sharing needs the current version.</summary>
    public int ShareStatsConsentVersion { get; set; }

    /// <summary>The random ID (32 hex digits) that links a player's summaries; made when sharing is first switched on, replaced on request.</summary>
    public string? StatsInstallId { get; set; }

    /// <summary>Show on the player's Discord profile that they are mining (Rich Presence). On by default; it goes to the Discord app on this PC only, and only while the game runs.</summary>
    public bool DiscordPresence { get; set; } = true;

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
}
