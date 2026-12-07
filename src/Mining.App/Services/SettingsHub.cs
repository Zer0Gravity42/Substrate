using Mining.Core.Config;
using Mining.Core.Pricing;
using Mining.Core.Training;

namespace Mining.App.Services;

/// <summary>Deep copies of <see cref="Settings"/>, keeping the case-insensitive comparers.</summary>
public static class SettingsCopy
{
    public static Settings Clone(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ic = StringComparer.OrdinalIgnoreCase;
        var stations = new Dictionary<string, Dictionary<string, double>>(ic);
        foreach (var (station, ores) in s.StationModifierOverrides ?? [])
        {
            if (station is not null && ores is not null)
                stations[station] = new Dictionary<string, double>(ores, ic);
        }

        return new Settings
        {
            Version = s.Version,
            TargetOres = new HashSet<string>(s.TargetOres ?? [], ic),
            QualityThreshold = s.QualityThreshold,
            QualityOverrides = new Dictionary<string, int>(s.QualityOverrides ?? [], ic),
            SoundsOn = s.SoundsOn,
            SpeakQuality = s.SpeakQuality,
            SoundVolume = s.SoundVolume,
            MaxMassKg = s.MaxMassKg,
            ShowSellValue = s.ShowSellValue,
            ShowRawRead = s.ShowRawRead,
            PriceMode = s.PriceMode,
            RefineryStation = s.RefineryStation,
            MethodBaseYields = new Dictionary<string, double>(s.MethodBaseYields ?? [], ic),
            StationModifierOverrides = stations,
            OverlayOpacity = s.OverlayOpacity,
            FollowPanelDrift = s.FollowPanelDrift,
            LoadoutShip = s.LoadoutShip,
            LoadoutHeads = [.. s.LoadoutHeads ?? []],
            LoadoutGadget = s.LoadoutGadget,
            Fleet = (s.Fleet ?? []).Select(f => f.Copy()).ToList(),
            ActiveShipId = s.ActiveShipId,
            Theme = s.Theme,
            ShowTopLine = s.ShowTopLine,
            ShowRarityColour = s.ShowRarityColour,
            ShowQualityRing = s.ShowQualityRing,
            ShowCannotMinePill = s.ShowCannotMinePill,
            ShowBreakPill = s.ShowBreakPill,
            ReadRefineryTerminal = s.ReadRefineryTerminal,
            ScanIncludesHead = s.ScanIncludesHead,
            BreakMode = s.BreakMode,
            CountActiveModules = s.CountActiveModules,
            CheckForUpdates = s.CheckForUpdates,
            IncludePrereleases = s.IncludePrereleases,
            MinReadableHeight = s.MinReadableHeight,
            Layouts = new Dictionary<string, ElementLayout>(s.Layouts ?? []), // ElementLayout is an immutable record
            PanelPins = new Dictionary<string, PanelPin>(s.PanelPins ?? []), // so is PanelPin
            FarTagPins = new Dictionary<string, FarTagPin>(s.FarTagPins ?? []), // and FarTagPin
            EditModeHotkey = s.EditModeHotkey,
            ThatWasWrongHotkey = s.ThatWasWrongHotkey,
            MuteHotkey = s.MuteHotkey,
            TrainingCaptureHotkey = s.TrainingCaptureHotkey,
            TrainingManufacturer = s.TrainingManufacturer,
            TrainingFov = s.TrainingFov,
            AutoTrainingCapture = s.AutoTrainingCapture,
            SendFrames = s.SendFrames,
            SendFramesConsentVersion = s.SendFramesConsentVersion,
            SendFramesMode = s.SendFramesMode,
            SendFramesCodeProtected = s.SendFramesCodeProtected,
            ShareStats = s.ShareStats,
            ShareStatsConsentVersion = s.ShareStatsConsentVersion,
            StatsInstallId = s.StatsInstallId,
            StatsNoticeAtRocks = s.StatsNoticeAtRocks,
            TrainingFolder = s.TrainingFolder,
        };
    }
}

/// <summary>Makes settings safe to save: <see cref="SettingsStore.Save"/> throws on NaN or infinity.</summary>
public static class SettingsValidation
{
    /// <summary>Replaces a non-finite opacity with the default and drops non-finite yields and modifiers.</summary>
    public static void Sanitize(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!double.IsFinite(s.OverlayOpacity))
            s.OverlayOpacity = Settings.MaxOpacity;
        s.OverlayOpacity = Math.Clamp(s.OverlayOpacity, Settings.MinOpacity, Settings.MaxOpacity);
        s.QualityThreshold = Math.Clamp(s.QualityThreshold, 0, 1000);
        if (s.MaxMassKg is <= 0)
            s.MaxMassKg = null;
        s.MinReadableHeight = Math.Max(0, s.MinReadableHeight);
        if (!Enum.IsDefined(s.PriceMode))
            s.PriceMode = PriceMode.InGamePlusMarketWhenHigher;
        if (string.IsNullOrWhiteSpace(s.RefineryStation))
            s.RefineryStation = RefineryMethods.DefaultStation;

        DropNonFinite(s.MethodBaseYields);
        foreach (var ores in s.StationModifierOverrides?.Values ?? Enumerable.Empty<Dictionary<string, double>>())
            DropNonFinite(ores);
        foreach (var key in s.Layouts?.Keys.ToList() ?? [])
        {
            var layout = s.Layouts![key];
            if (layout is null)
                s.Layouts.Remove(key);
            else if (!double.IsFinite(layout.Scale))
                s.Layouts[key] = layout with { Scale = 1.0 };
        }
        s.PanelPins ??= new Dictionary<string, PanelPin>();
        foreach (var key in s.PanelPins.Where(p => p.Value is not { IsUsable: true }).Select(p => p.Key).ToList())
            s.PanelPins.Remove(key);
        s.FarTagPins ??= new Dictionary<string, FarTagPin>();
        foreach (var key in s.FarTagPins.Where(p => p.Value is not { IsUsable: true }).Select(p => p.Key).ToList())
            s.FarTagPins.Remove(key);
        HotkeySettings.Sanitize(s);

        var manufacturer = (s.TrainingManufacturer ?? "").Trim().ToLowerInvariant();
        s.TrainingManufacturer = TrainingCapture.IsManufacturer(manufacturer) ? manufacturer : TrainingCapture.DefaultManufacturer;
        if (!TrainingCapture.IsValidFov(s.TrainingFov))
            s.TrainingFov = TrainingCapture.DefaultFov;
        s.TrainingFolder = string.IsNullOrWhiteSpace(s.TrainingFolder) ? TrainingCapture.DefaultFolder : s.TrainingFolder.Trim();
    }

    private static void DropNonFinite(Dictionary<string, double>? values)
    {
        if (values is null)
            return;
        foreach (var key in values.Where(kv => !double.IsFinite(kv.Value)).Select(kv => kv.Key).ToList())
            values.Remove(key);
    }
}

/// <summary>
/// Holds the settings: <see cref="Live"/> is the one object the app window edits (UI thread only);
/// the read thread gets <see cref="Snapshot"/>, a fresh copy of the last saved state, so a tick never
/// sees a half-made change.
/// </summary>
public sealed class SettingsHub
{
    private readonly Action<Settings> _persist;
    private Settings _published;

    /// <param name="persist">Writes to disk; may throw (the caller of <see cref="Save"/> reports it).</param>
    public SettingsHub(Settings initial, Action<Settings> persist)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(persist);
        _persist = persist;
        HotkeySettings.MoveOldDefaults(initial);
        SettingsValidation.Sanitize(initial);
        Live = initial;
        _published = SettingsCopy.Clone(initial);
    }

    public Settings Live { get; }

    /// <summary>A new copy for every call; safe on any thread.</summary>
    public Settings Snapshot() => SettingsCopy.Clone(Volatile.Read(ref _published));

    /// <summary>The Loadout page's ship, read without copying the settings (asked on every panel read).</summary>
    public string? LoadoutShip => Volatile.Read(ref _published).LoadoutShip;

    /// <summary>Whether automatic training capture is on, read without copying the settings (asked on every read).</summary>
    public bool AutoTrainingCapture => Volatile.Read(ref _published).AutoTrainingCapture;

    /// <summary>Sanitises, publishes the new state to readers, then persists (which may throw; the change still applies in memory).</summary>
    public void Save(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        SettingsValidation.Sanitize(s);
        Volatile.Write(ref _published, SettingsCopy.Clone(s));
        _persist(s);
    }
}
