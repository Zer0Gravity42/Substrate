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
    private ICommand? _selectThemeCommand, _addQualityOverrideCommand, _removeQualityOverrideCommand, _openDataFolderCommand;
    private ICommand? _chooseGameFolderCommand, _clearGameFolderCommand;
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

    // ---------------------------------------------------------------- game and about

    /// <summary>The game's channel folder (LIVE, PTU...), once found (set by the app).</summary>
    public string? LiveFolder
    {
        get => _liveFolder;
        set
        {
            _liveFolder = value;
            Raise(nameof(LiveFolder), nameof(GameFolderText), nameof(GameFilesNoticeVisible));
        }
    }

    public string GameFolderText => _liveFolder is { } live
        ? $"Game log: {live}"
        : "Game log not found yet: start Star Citizen once, or choose the game folder below.";

    private bool _gameFolderLookedFor, _gameFilesNoticeDismissed;
    private ICommand? _dismissGameFilesNoticeCommand;

    /// <summary>The first look for the game's folder is done (set by the app): the notice below may show from now on.</summary>
    public void GameFolderLookedFor(string? live)
    {
        _gameFolderLookedFor = true;
        LiveFolder = live;
    }

    /// <summary>The app window's notice: the game's files were not found, with a button to choose the folder. Gone once a folder is found or for this run after "Not now".</summary>
    public bool GameFilesNoticeVisible => _gameFolderLookedFor && _liveFolder is null && !_gameFilesNoticeDismissed;

    public ICommand DismissGameFilesNoticeCommand => _dismissGameFilesNoticeCommand ??= new RelayCommand(() =>
    {
        _gameFilesNoticeDismissed = true;
        Raise(nameof(GameFilesNoticeVisible));
    });

    /// <summary>Asks the window for the game folder the player picks; null when they cancel.</summary>
    public Func<string?>? ChooseGameFolderPath { get; set; }

    public bool HasGameFolderChoice => !string.IsNullOrEmpty(_get().GameFolder);

    public ICommand ChooseGameFolderCommand => _chooseGameFolderCommand ??= new RelayCommand(ChooseGameFolder);

    public ICommand ClearGameFolderCommand => _clearGameFolderCommand ??= new RelayCommand(() => SetGameFolder(""));

    private void ChooseGameFolder()
    {
        if (ChooseGameFolderPath?.Invoke() is { } folder)
            SetGameFolder(folder);
    }

    /// <summary>Saves the choice, shows the game line for it, and reads the game log again straight away.</summary>
    private void SetGameFolder(string folder)
    {
        Change(s => s.GameFolder = folder);
        if (folder.Length > 0 && Mining.Core.Ores.OwnedBlueprintBook.ChosenFolder(folder) is null)
            Notify("No Star Citizen game log in that folder; the usual places are searched instead.");
        LiveFolder = Mining.Core.Ores.OwnedBlueprintBook.ResolveLiveFolder(_get().GameFolder);
        Raise(nameof(HasGameFolderChoice));
        RescanOwned();
    }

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
