using System.Globalization;
using System.Windows.Input;
using Mining.App.Themes;
using Mining.Core.Config;

namespace Mining.App.ViewModels;

/// <summary>One theme as a clickable swatch on the Settings page.</summary>
public sealed record ThemeSwatch(string Id, string Name, string Bg, string Card, string Accent, bool IsSelected);

/// <summary>One ore's own quality threshold: the number is saved as it is typed, a wrong one is refused and the old kept.</summary>
public sealed class QualityOverrideRow : ObservableObject
{
    private readonly Func<string, string, bool> _accept;
    private string _text;

    public QualityOverrideRow(string ore, string text, Func<string, string, bool> accept)
    {
        Ore = ore;
        _text = text;
        _accept = accept;
    }

    public string Ore { get; }

    public string ThresholdText
    {
        get => _text;
        set
        {
            var text = (value ?? "").Trim();
            if (text != _text && _accept(Ore, text))
                _text = text;
            Raise();
        }
    }
}

/// <summary>The Settings page's own parts: theme swatches, per-ore thresholds, the advanced and about lines.</summary>
public sealed partial class MainViewModel
{
    private ICommand? _selectThemeCommand, _addQualityOverrideCommand, _removeQualityOverrideCommand, _resetOverlayCommand, _openDataFolderCommand;
    private string? _liveFolder;

    // ---------------------------------------------------------------- appearance

    public IReadOnlyList<ThemeSwatch> ThemeSwatches
    {
        get
        {
            var current = ThemeManager.Find(_get().Theme).Id;
            return ThemeManager.All.Select(t => new ThemeSwatch(t.Id, t.Name, t.Tokens["Bg"], t.Tokens["Card"], t.Tokens["Accent"], t.Id == current)).ToList();
        }
    }

    public ICommand SelectThemeCommand => _selectThemeCommand ??= new RelayCommand<string>(id =>
    {
        var index = ThemeManager.All.ToList().FindIndex(t => t.Id == id);
        if (index < 0) return;
        ThemeIndex = index;
        Raise(nameof(ThemeSwatches));
    });

    // ---------------------------------------------------------------- per-ore quality thresholds

    public IReadOnlyList<QualityOverrideRow> QualityOverrideRows => (_get().QualityOverrides ?? [])
        .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
        .Select(p => new QualityOverrideRow(p.Key, p.Value.ToString(Inv), AcceptQualityOverride))
        .ToList();

    /// <summary>Ores that have no threshold of their own yet, for the "add" list.</summary>
    public IReadOnlyList<string> OverridableOres
    {
        get
        {
            var taken = _get().QualityOverrides ?? [];
            return _catalog.Ores.Where(o => !taken.ContainsKey(o.Name))
                .Select(o => o.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public ICommand AddQualityOverrideCommand => _addQualityOverrideCommand ??= new RelayCommand<string>(ore =>
    {
        if (string.IsNullOrWhiteSpace(ore) || !OverridableOres.Contains(ore)) return;
        Change(s => (s.QualityOverrides ??= new(StringComparer.OrdinalIgnoreCase))[ore] = s.QualityThreshold);
        Raise(nameof(QualityOverrideRows), nameof(OverridableOres));
    });

    public ICommand RemoveQualityOverrideCommand => _removeQualityOverrideCommand ??= new RelayCommand<string>(ore =>
    {
        if (ore is null) return;
        Change(s => s.QualityOverrides?.Remove(ore));
        Raise(nameof(QualityOverrideRows), nameof(OverridableOres));
    });

    private bool AcceptQualityOverride(string ore, string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, Inv, out var q) || q is < 0 or > 1000)
        {
            Notify($"{ore} threshold: \"{text}\" is not a whole number from 0 to 1000; not changed");
            return false;
        }
        Change(s => (s.QualityOverrides ??= new(StringComparer.OrdinalIgnoreCase))[ore] = q);
        return true;
    }

    // ---------------------------------------------------------------- advanced

    /// <summary>Frames shorter than this many pixels are not read (the text is too small); a whole number above 0.</summary>
    public string MinReadableHeightText
    {
        get => _get().MinReadableHeight.ToString(Inv);
        set
        {
            if (int.TryParse((value ?? "").Trim(), NumberStyles.Integer, Inv, out var h) && h > 0)
                Change(s => s.MinReadableHeight = h);
            else
                Notify($"Minimum readable height: \"{value}\" is not a whole number of pixels; not changed");
            Raise();
        }
    }

    /// <summary>What the last reset of the overlay positions did; empty until one.</summary>
    public string ResetOverlayText { get; private set; } = "";

    /// <summary>Forgets every moved overlay element and every pinned panel, on every monitor: the next read places them afresh.</summary>
    public ICommand ResetOverlayPositionsCommand => _resetOverlayCommand ??= new RelayCommand(() =>
    {
        Change(s =>
        {
            s.Layouts?.Clear();
            s.PanelPins?.Clear();
            s.FarTagPins?.Clear();
        });
        ResetOverlayText = "Overlay positions reset: the next read places them again.";
        Raise(nameof(ResetOverlayText));
    });

    // ---------------------------------------------------------------- game and about

    /// <summary>The game's LIVE folder, once found (set by the app).</summary>
    public string? LiveFolder
    {
        get => _liveFolder;
        set
        {
            _liveFolder = value;
            Raise(nameof(LiveFolder), nameof(GameFolderText));
        }
    }

    public string GameFolderText => _liveFolder is { } live
        ? $"Game log: {live}"
        : "Game log not found yet: start Star Citizen once and the app finds it.";

    /// <summary>The app's own folder (settings, session logs, refinery orders).</summary>
    public string DataFolder { get; set; } = Services.AppPaths.Default.Root;

    public ICommand OpenDataFolderCommand => _openDataFolderCommand ??= new RelayCommand(() => RevealRequested?.Invoke(DataFolder));

    public string VersionText
    {
        get
        {
            var v = Services.TrainingCaptureSaver.AppVersion(typeof(MainViewModel).Assembly) ?? "unknown";
            var plus = v.IndexOf('+');
            return "Version " + (plus > 0 && v.Length > plus + 8 ? v[..(plus + 8)] : v);
        }
    }
}
