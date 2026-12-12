using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Mining.Core.Config;
using Mining.Core.Crafting;
using Mining.Core.Ores;

namespace Mining.App.ViewModels;

/// <summary>One blueprint in the list: its name and kind, what it takes, and its marks.</summary>
public sealed record BlueprintRow(
    string Id, string Name, string KindText, string MakerText, string IngredientsText, bool IsOwned, bool IsFavourite, bool NoKnownSource,
    string SourceText = "", bool IsRawName = false)
{
    /// <summary>The same rule and wording as the Ore Finder: in the game, but no mission gives it. An owned blueprint is never greyed.</summary>
    public bool IsUnobtainable => NoKnownSource && !IsOwned;

    public string? UnobtainableText => IsUnobtainable ? BlueprintsViewModel.UnobtainableNote : null;
}

/// <summary>One line of a blueprint's result: the property, its change as text, and whether the change helps.</summary>
public sealed record BlueprintResultLine(string Label, string ValueText, bool IsGood, bool IsNeutral = false);

/// <summary>
/// One ingredient on the open blueprint. The quality is typed (0..1000); a value that is not a number, or is out of range, keeps the
/// last good one. <see cref="NeedsText"/> says the least quality the game accepts, when there is one.
/// While snapping is on and the ingredient's game values are known (<paramref name="values"/>), the quality counts as the nearest of
/// them, never below the least quality; while typing, the box keeps what was typed and <see cref="SnapNote"/> says the value used, and
/// <see cref="Commit"/> puts that value in the box.
/// </summary>
public sealed class BlueprintSlotRow : ObservableObject
{
    private readonly Action _changed;
    private readonly IReadOnlyList<int> _values;
    private readonly Func<bool> _snap;
    private int _quality;
    private string _qualityText;

    public BlueprintSlotRow(string name, string ingredient, bool isOre, double quantity, int minQuality, bool useCubicScu, int quality, Action changed,
        bool hasEffect = true, IReadOnlyList<int>? values = null, Func<bool>? snap = null)
    {
        HasEffect = hasEffect;
        Name = name;
        Ingredient = ingredient;
        IsOre = isOre;
        MinQuality = minQuality;
        _values = values ?? [];
        _snap = snap ?? (() => false);
        _quality = Apply(quality);
        _qualityText = _quality.ToString(CultureInfo.InvariantCulture);
        _changed = changed;
        QuantityText = isOre
            ? (useCubicScu ? (quantity * 100).ToString("0.#", CultureInfo.InvariantCulture) + " cSCU" : quantity.ToString("0.##", CultureInfo.InvariantCulture) + " SCU")
            : quantity.ToString("0", CultureInfo.InvariantCulture) + (quantity == 1 ? " item" : " items");
    }

    public string Name { get; }
    public string Ingredient { get; }
    public bool IsOre { get; }
    public int MinQuality { get; }
    public string QuantityText { get; }

    public int Quality => _quality;

    /// <summary>The slider's value: the same quality as the box, as a number (0..1000, whole steps).</summary>
    public double QualityValue
    {
        get => _quality;
        set
        {
            // A drag lands on its value straight away: the box shows the snapped number too.
            _quality = Apply((int)Math.Round(Math.Clamp(double.IsNaN(value) ? CraftMaths.NeutralQuality : value, 0, 1000)));
            _qualityText = _quality.ToString(CultureInfo.InvariantCulture);
            Raise(nameof(QualityText), nameof(Quality), nameof(QualityValue), nameof(SnapNote));
            _changed();
        }
    }

    public string QualityText
    {
        get => _qualityText;
        set
        {
            if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 0 || q > 1000)
            {
                _qualityText = value ?? ""; // show what was typed; the value stays the last good one
                Raise(nameof(QualityText), nameof(SnapNote));
                return;
            }
            _qualityText = q.ToString(CultureInfo.InvariantCulture); // the box is not changed while the user types
            _quality = Apply(q);
            Raise(nameof(QualityText), nameof(Quality), nameof(QualityValue), nameof(SnapNote));
            _changed();
        }
    }

    /// <summary>True when the game's values for this ingredient are known, so it can snap.</summary>
    public bool CanSnap => _values.Count > 0;

    /// <summary>"Uses 647" while the box holds a number that counts as another; empty otherwise.</summary>
    public string SnapNote =>
        int.TryParse(_qualityText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed) && typed != _quality
            ? $"Uses {_quality.ToString(CultureInfo.InvariantCulture)}"
            : "";

    /// <summary>Said in snap mode for an ingredient whose game values are not known: its quality is taken as typed.</summary>
    public string NoValuesText => _snap() && !CanSnap && HasEffect ?"The game's values for this one aren't known, so the number is used as typed." : "";

    /// <summary>Typing is done (the box lost focus, or Enter): the box shows the quality in use.</summary>
    public void Commit()
    {
        _qualityText = _quality.ToString(CultureInfo.InvariantCulture);
        Raise(nameof(QualityText), nameof(SnapNote));
    }

    /// <summary>The snap setting changed: in snap, the quality moves onto the nearest value; going freeform changes no number.</summary>
    public void SnapChanged()
    {
        var before = _quality;
        _quality = Apply(_quality);
        _qualityText = _quality.ToString(CultureInfo.InvariantCulture);
        Raise(nameof(QualityText), nameof(Quality), nameof(QualityValue), nameof(SnapNote), nameof(NoValuesText));
        if (_quality != before) _changed();
    }

    private int Apply(int quality) =>
        _snap() && CanSnap
            ? OreQualities.Snap(_values, quality, MinQuality)
            : quality;

    public string NeedsText => MinQuality > 0 ? $"Needs {MinQuality.ToString(CultureInfo.InvariantCulture)}+" : "";

    public bool HasMinimum => MinQuality > 0;

    /// <summary>
    /// False when this ingredient's quality changes no stat. Some armour slots name a stat in the game files but give it no range,
    /// so any quality crafts the same item.
    /// </summary>
    public bool HasEffect { get; }

    public string NoEffectText => HasEffect ? "" : "This material does not affect stats in game right now.";
}

/// <summary>
/// The Blueprints page: a search-and-filter list on the left, the chosen blueprint on the right (the Ore Finder's split), with its
/// ingredients, the quality each one is typed at, and what that does to the result. Favourites are saved; owned marks come from the
/// game log.
/// </summary>
public sealed class BlueprintsViewModel : ObservableObject
{
    public const string UnobtainableNote = "Exists in game but recipe not obtainable: no mission rewards it.";

    private readonly BlueprintBook _book;
    private readonly Func<OwnedBlueprintBook> _owned;
    private readonly Func<Settings> _get;
    private readonly Action<Settings> _save;
    private readonly IReadOnlyList<string> _oreNames;
    private readonly Action<string> _notify;
    private readonly Action _targetsChanged;
    private readonly Func<string, string, CancellationToken, Task<string?>>? _pictures;
    private readonly OreQualities _qualities;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private string? _picturePath;
    private string? _shownPicture;

    private string _search = "";
    private bool _ownedOnly;
    private bool _unownedOnly;
    private bool _favouritesOnly;
    private string? _chosenId;
    private IReadOnlyList<BlueprintSlotRow> _slots = [];
    private IReadOnlyList<BlueprintResultLine> _results = [];

    public BlueprintsViewModel(
        BlueprintBook book, Func<OwnedBlueprintBook> owned, Func<Settings> get, Action<Settings> save,
        IEnumerable<string> oreNames, Action<string> notify, Action targetsChanged,
        Func<string, string, CancellationToken, Task<string?>>? pictures = null, OreQualities? qualities = null)
    {
        _pictures = pictures;
        _qualities = qualities ?? OreQualities.Default;
        _book = book ?? BlueprintBook.Empty;
        _owned = owned ?? (() => new OwnedBlueprintBook());
        _get = get ?? throw new ArgumentNullException(nameof(get));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _oreNames = oreNames.ToList();
        _notify = notify ?? (_ => { });
        _targetsChanged = targetsChanged ?? (() => { });
    }

    public string Search
    {
        get => _search;
        set { _search = value ?? ""; Raise(nameof(Search), nameof(Rows), nameof(CountText)); }
    }

    public bool OwnedOnly
    {
        get => _ownedOnly;
        set
        {
            _ownedOnly = value;
            if (value) _unownedOnly = false; // the two filters cannot both be on
            Raise(nameof(OwnedOnly), nameof(UnownedOnly), nameof(Rows), nameof(CountText));
        }
    }

    /// <summary>Only blueprints you do not have yet.</summary>
    public bool UnownedOnly
    {
        get => _unownedOnly;
        set
        {
            _unownedOnly = value;
            if (value) _ownedOnly = false;
            Raise(nameof(OwnedOnly), nameof(UnownedOnly), nameof(Rows), nameof(CountText));
        }
    }

    public bool FavouritesOnly
    {
        get => _favouritesOnly;
        set { _favouritesOnly = value; Raise(nameof(FavouritesOnly), nameof(Rows), nameof(CountText)); }
    }

    /// <summary>The list: favourites first, then owned, then the rest by name; greyed ones last.</summary>
    public IReadOnlyList<BlueprintRow> Rows
    {
        get
        {
            var owned = _owned();
            var favourites = _get().FavouriteBlueprints;
            var wordKeys = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(SearchKey).Where(k => k.Length > 0).ToArray();
            var query = _book.All.AsEnumerable();
            if (_ownedOnly) query = query.Where(b => owned.Has(b.Name));
            if (_unownedOnly) query = query.Where(b => !owned.Has(b.Name));
            if (_favouritesOnly) query = query.Where(b => favourites.Contains(b.Id));
            if (wordKeys.Length > 0)
                query = query.Where(b => { var hay = Haystack(b); return wordKeys.All(k => hay.Contains(k, StringComparison.Ordinal)); });

            return query
                .Select(b => new { B = b, Owned = owned.Has(b.Name), Fav = favourites.Contains(b.Id) })
                .OrderBy(x => x.B.NameFromFile ? 1 : 0) // named by its file: the bottom of the list
                .ThenByDescending(x => x.Fav).ThenByDescending(x => x.Owned)
                .ThenBy(x => x.B.NoKnownSource && !x.Owned ? 1 : 0)
                .ThenBy(x => x.B.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => new BlueprintRow(
                    x.B.Id, x.B.Name, BlueprintKinds.Label(x.B.Type, x.B.Subtype), x.B.Maker ?? "",
                    string.Join(", ", x.B.Slots.Select(s => s.Ingredient).Distinct(StringComparer.OrdinalIgnoreCase)),
                    x.Owned, x.Fav, x.B.NoKnownSource, SourceSummary(x.B), x.B.NameFromFile))
                .ToList();
        }
    }

    public string CountText =>
        $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} of {_book.All.Count.ToString("N0", CultureInfo.InvariantCulture)}";

    /// <summary>Where it comes from, in a line: the givers, or that the game files name none, or that it has no known source.</summary>
    public static string SourceText(Blueprint b) =>
        b.GivenBy.Count > 0 ? "Obtained from " + JoinNames(b.GivenBy)
        : b.NoKnownSource ? "No known source: no mission reward gives it in the game files."
        : "In a reward pool, but the game files do not name who gives it.";

    /// <summary>The short form for a list row: the best source with its odds, else the first giver, else the note for no source.</summary>
    private string SourceSummary(Blueprint b)
    {
        var best = _book.ObtainedFrom(b).FirstOrDefault();
        if (best is not null) return $"{OddsText(best.Odds)} · {best.Contractor}"; // the odds first, so truncation never hides them
        return b.GivenBy.Count > 0 ? b.GivenBy[0] + (b.GivenBy.Count > 1 ? " +" + (b.GivenBy.Count - 1) : "")
            : b.NoKnownSource ? "No known source" : "In a reward pool";
    }

    /// <summary>The chance for one blueprint in a line: "14%", or one decimal place below 10%, or "0%".</summary>
    public static string OddsText(double odds)
    {
        var pct = odds * 100;
        if (pct <= 0) return "0%";
        return pct >= 10
            ? Math.Round(pct).ToString("0", CultureInfo.InvariantCulture) + "%"
            : Math.Round(pct, 1).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>
    /// The sources for the open blueprint, best odds first: each contractor's missions with the same title grouped, with their
    /// rank span and regions. Empty when no mission in the game files pays the blueprint out.
    /// </summary>
    private IReadOnlyList<BlueprintSourceView> ObtainedViews(Blueprint b) =>
        _book.ObtainedFrom(b).Select(block =>
        {
            var lines = block.Missions.GroupBy(m => m.Title, StringComparer.OrdinalIgnoreCase)
                .Select(g => new BlueprintMissionLine(g.Key,
                    $"{_book.RankRange(g.Select(m => m.Rank))} · {RegionText(g.SelectMany(m => m.Regions))}"))
                .ToList();
            var pays = block.Chance >= 1 ? "pays out every time" : $"pays out {OddsText(block.Chance)} of the time";
            return new BlueprintSourceView(
                block.Contractor,
                OddsText(block.Odds) + " per mission",
                $"One of {block.PoolSize.ToString(CultureInfo.InvariantCulture)} blueprints in this reward · {pays}",
                lines,
                $"Show {lines.Count.ToString(CultureInfo.InvariantCulture)} missions");
        }).ToList();

    private static string RegionText(IEnumerable<string> regions)
    {
        var names = regions.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return "Any region";
        return names.Count <= 3
            ? string.Join(", ", names)
            : string.Join(", ", names.Take(3)) + " +" + (names.Count - 3).ToString(CultureInfo.InvariantCulture);
    }

    private readonly Dictionary<string, string> _haystacks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a search looks in: the name, kind, maker, ingredients, and each source's contractor and mission titles, each reduced to
    /// letters and digits and kept apart by a bar.
    /// </summary>
    private string Haystack(Blueprint b)
    {
        if (_haystacks.TryGetValue(b.Id, out var cached)) return cached;
        var sources = _book.ObtainedFrom(b).SelectMany(block => new[] { block.Contractor }
            .Concat(block.Missions.Select(m => m.Title)));
        var hay = string.Join("|", new[] { SearchKey(b.Name), SearchKey(BlueprintKinds.Label(b.Type, b.Subtype)), SearchKey(b.Maker) }
            .Concat(b.Slots.Select(s => SearchKey(s.Ingredient)))
            .Concat(sources.Select(SearchKey)));
        _haystacks[b.Id] = hay;
        return hay;
    }

    /// <summary>
    /// Text as a search sees it: lower case, letters and digits only, accents dropped. "FR-66", "fr 66" and "FR66" are all "fr66";
    /// "Frost-Star" and "froststar" are both "froststar".
    /// </summary>
    public static string SearchKey(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var key = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        }
        return key.ToString();
    }

    /// <summary>The Star Citizen Wiki's search for a blueprint's name: it goes to the page when the title matches, else lists matches.</summary>
    public static string WikiUrl(string name) =>
        "https://starcitizen.tools/index.php?search=" + Uri.EscapeDataString(name) + "&go=Go";

    /// <summary>Opens a link in the default browser. Replaced in tests.</summary>
    public Action<string> OpenUrl { get; set; } = url =>
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    };

    public ICommand OpenWikiCommand => new RelayCommand(() =>
    {
        if (Chosen is { } b) OpenUrl(WikiUrl(b.Name));
    });

    /// <summary>The picture shown full size over the page, or null when none is open.</summary>
    public string? ShownPicture
    {
        get => _shownPicture;
        private set
        {
            if (value == _shownPicture) return;
            _shownPicture = value;
            Raise(nameof(ShownPicture), nameof(IsPictureShown));
        }
    }

    public bool IsPictureShown => _shownPicture is not null;

    /// <summary>Shows the cached picture full size inside the app. It can run only when there is a picture.</summary>
    public ICommand OpenPictureCommand => new RelayCommand<string>(path => ShownPicture = path);

    public ICommand ClosePictureCommand => new RelayCommand(() => ShownPicture = null);

    /// <summary>The blueprint on the right, or null when none is open.</summary>
    public Blueprint? Chosen => _chosenId is null ? null : _book.Find(_chosenId);

    public string? ChosenId
    {
        get => _chosenId;
        set
        {
            if (string.Equals(value, _chosenId, StringComparison.OrdinalIgnoreCase)) return;
            _chosenId = value;
            _slots = BuildSlots(Chosen);
            _picturePath = null;
            ShownPicture = null;
            Raise(nameof(ChosenId), nameof(Chosen), nameof(Card), nameof(Slots), nameof(Results), nameof(HasChosen));
            LoadPicture(Chosen);
        }
    }

    /// <summary>Looks for the open blueprint's picture; the card shows it when found. A late answer for a blueprint no longer open is dropped.</summary>
    private void LoadPicture(Blueprint? b)
    {
        if (_pictures is null || b is null) return;
        var id = b.Id;
        _ = _pictures(id, b.Name, CancellationToken.None).ContinueWith(
            t => Post(() => SetPicture(id, t.IsCompletedSuccessfully ? t.Result : null)), TaskScheduler.Default);
    }

    private void Post(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }

    private void SetPicture(string id, string? path)
    {
        if (!string.Equals(id, _chosenId, StringComparison.OrdinalIgnoreCase)) return;
        _picturePath = path;
        Raise(nameof(Card));
    }

    public bool HasChosen => Chosen is not null;

    /// <summary>The open blueprint's header: name, kind, maker, time, owned and favourite marks, and the target action.</summary>
    public BlueprintCard? Card
    {
        get
        {
            if (Chosen is not { } b) return null;
            var owned = _owned().Has(b.Name);
            var fav = _get().FavouriteBlueprints.Contains(b.Id);
            var targets = TargetNames(b);
            var missing = targets.Where(t => !IsTargeted(t)).ToList();
            var targetText = targets.Count == 0 ? "No ores in this blueprint"
                : missing.Count == 0 ? "All targeted"
                : "Target these ores";
            var meta = string.Join("  ·  ", new[] { b.Maker, TimeText(b.Seconds) }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return new BlueprintCard(
                _picturePath, b.Id, b.Name, BlueprintKinds.Label(b.Type, b.Subtype), meta,
                owned, fav, b.NoKnownSource && !owned, b.NoKnownSource && !owned ? UnobtainableNote : null,
                targetText, missing.Count > 0,
                targets.Count == 0 ? "" : string.Join(", ", targets), WikiUrl(b.Name), SourceText(b), ObtainedViews(b));
        }
    }

    /// <summary>The ingredients of the open blueprint, each with its quality box.</summary>
    public IReadOnlyList<BlueprintSlotRow> Slots => _slots;

    /// <summary>
    /// Snap: each quality counts as the nearest value its ore comes in. Saved in settings; turning it on moves the open blueprint's
    /// qualities onto those values.
    /// </summary>
    public bool SnapQualities
    {
        get => _get().SnapBlueprintQualities;
        set
        {
            if (_get().SnapBlueprintQualities == value) return;
            _save(WithSettings(s => s.SnapBlueprintQualities = value));
            foreach (var slot in _slots) slot.SnapChanged();
            Raise(nameof(SnapQualities), nameof(FreeformQualities));
        }
    }

    /// <summary>Freeform: each quality stays exactly as typed. The other side of <see cref="SnapQualities"/>, for the page's second option.</summary>
    public bool FreeformQualities
    {
        get => !SnapQualities;
        set => SnapQualities = !value;
    }

    /// <summary>
    /// What the open blueprint does at the qualities typed, one line a property. No line for a property no ingredient changes.
    /// </summary>
    public IReadOnlyList<BlueprintResultLine> Results
    {
        get
        {
            if (Chosen is not { } b) return [];
            var qualities = _slots.Select(s => s.Quality).ToList();
            var lines = CraftMaths.Combine(b, qualities, _book).Select(r => new BlueprintResultLine(
                r.Name,
                r.Pips != 0 ? PipText(r.Pips) : PercentText(r.Multiplier),
                r.IsGood, IsNeutral: r.Pips == 0 && Math.Abs(r.Multiplier - 1.0) < 1e-9)).ToList();
            return lines.Count == 0 ? [new BlueprintResultLine("No effect at this quality", "", false, IsNeutral: true)] : lines;
        }
    }

    /// <summary>Saves the blueprint as a favourite, or removes it. Saves once per change.</summary>
    public void ToggleFavourite(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        _save(WithSettings(s =>
        {
            if (!s.FavouriteBlueprints.Remove(id)) s.FavouriteBlueprints.Add(id);
        }));
        Raise(nameof(Rows), nameof(CountText), nameof(Card));
    }

    /// <summary>
    /// Adds the open blueprint's ores to the target ores. Add only: nothing is removed. Gems and items are not ores and are left out.
    /// </summary>
    public void TargetOres()
    {
        if (Chosen is not { } b) return;
        var missing = TargetNames(b).Where(t => !IsTargeted(t)).ToList();
        if (missing.Count == 0) return;
        _save(WithSettings(s => { foreach (var name in missing) s.TargetOres.Add(name); }));
        _notify($"Now targeting {JoinNames(missing)}.");
        _targetsChanged();
        Raise(nameof(Card));
    }

    /// <summary>Called when the owned marks change (the game log was read): the list and the open card follow.</summary>
    public void Refresh() => Raise(nameof(Rows), nameof(CountText), nameof(Card), nameof(Results));

    public ICommand FavouriteCommand => new RelayCommand<string>(ToggleFavourite);

    public ICommand TargetCommand => new RelayCommand(TargetOres);

    private IReadOnlyList<BlueprintSlotRow> BuildSlots(Blueprint? b) =>
        b is null
            ? []
            : b.Slots.Select(s => new BlueprintSlotRow(s.Name, s.Ingredient, s.IsOre, s.Quantity, s.MinQuality,
                useCubicScu: _get().UseCubicScu, quality: CraftMaths.NeutralQuality, changed: RaiseResults,
                hasEffect: s.Effects.Count > 0, values: _qualities.CraftingValuesOf(s.Ingredient), snap: () => _get().SnapBlueprintQualities)).ToList();

    private void RaiseResults() => Raise(nameof(Results));

    /// <summary>The target ore names this blueprint's ore ingredients map to, in order, without repeats.</summary>
    private List<string> TargetNames(Blueprint b) =>
        b.Slots.Where(s => s.IsOre)
            .Select(s => CraftOres.TargetName(s.Ingredient, _oreNames))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private bool IsTargeted(string name) =>
        _get().TargetOres.Contains(name);

    private Settings WithSettings(Action<Settings> change)
    {
        var s = _get();
        change(s);
        return s;
    }

    private static string TimeText(int seconds) =>
        seconds <= 0 ? "" : seconds < 120 ? $"{seconds.ToString(CultureInfo.InvariantCulture)} s" : $"{(seconds / 60).ToString(CultureInfo.InvariantCulture)} min";

    private static string PercentText(double multiplier)
    {
        var pct = Math.Round((multiplier - 1.0) * 100, 1, MidpointRounding.AwayFromZero);
        return pct == 0 ? "0%" : (pct > 0 ? "+" : "") + pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    private static string PipText(int pips) =>
        (pips > 0 ? "+" : "") + pips.ToString(CultureInfo.InvariantCulture) + (Math.Abs(pips) == 1 ? " pip" : " pips");

    private static string JoinNames(IReadOnlyList<string> names) =>
        names.Count switch
        {
            1 => names[0],
            2 => $"{names[0]} and {names[1]}",
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
}

/// <summary>The open blueprint's header.</summary>
public sealed record BlueprintCard(
    string? PicturePath, string Id, string Name, string KindText, string MetaText, bool IsOwned, bool IsFavourite,
    bool IsUnobtainable, string? UnobtainableText, string TargetText, bool CanTarget, string TargetOresText, string WikiUrl, string SourceText,
    IReadOnlyList<BlueprintSourceView> ObtainedFrom)
{
    /// <summary>True when a mission in the game files pays this blueprint out.</summary>
    public bool HasMissions => ObtainedFrom.Count > 0;
}

/// <summary>One contractor's source for a blueprint, as the page shows it: the odds, a line of detail, and the missions behind it.</summary>
public sealed record BlueprintSourceView(string Contractor, string OddsText, string DetailText, IReadOnlyList<BlueprintMissionLine> Missions, string MissionsToggleText);

/// <summary>One mission title in a source, with its rank span and regions.</summary>
public sealed record BlueprintMissionLine(string Title, string Detail);
