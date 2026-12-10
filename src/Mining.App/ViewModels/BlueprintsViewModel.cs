using System.Globalization;
using System.Windows.Input;
using Mining.Core.Config;
using Mining.Core.Crafting;
using Mining.Core.Ores;

namespace Mining.App.ViewModels;

/// <summary>One blueprint in the list: its name and kind, what it takes, and its marks.</summary>
public sealed record BlueprintRow(
    string Id, string Name, string KindText, string MakerText, string IngredientsText, bool IsOwned, bool IsFavourite, bool NoKnownSource)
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
/// </summary>
public sealed class BlueprintSlotRow : ObservableObject
{
    private readonly Action _changed;
    private int _quality;
    private string _qualityText;

    public BlueprintSlotRow(string name, string ingredient, bool isOre, double quantity, int minQuality, bool useCubicScu, int quality, Action changed)
    {
        Name = name;
        Ingredient = ingredient;
        IsOre = isOre;
        MinQuality = minQuality;
        _quality = quality;
        _qualityText = quality.ToString(CultureInfo.InvariantCulture);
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

    public string QualityText
    {
        get => _qualityText;
        set
        {
            if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 0 || q > 1000)
            {
                _qualityText = value ?? ""; // show what was typed; the value stays the last good one
                Raise(nameof(QualityText));
                return;
            }
            _qualityText = q.ToString(CultureInfo.InvariantCulture);
            _quality = q;
            Raise(nameof(QualityText), nameof(Quality));
            _changed();
        }
    }

    public string NeedsText => MinQuality > 0 ? $"Needs {MinQuality.ToString(CultureInfo.InvariantCulture)}+" : "";

    public bool HasMinimum => MinQuality > 0;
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

    private string _search = "";
    private bool _ownedOnly;
    private bool _favouritesOnly;
    private string? _chosenId;
    private IReadOnlyList<BlueprintSlotRow> _slots = [];
    private IReadOnlyList<BlueprintResultLine> _results = [];

    public BlueprintsViewModel(
        BlueprintBook book, Func<OwnedBlueprintBook> owned, Func<Settings> get, Action<Settings> save,
        IEnumerable<string> oreNames, Action<string> notify, Action targetsChanged)
    {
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
        set { _ownedOnly = value; Raise(nameof(OwnedOnly), nameof(Rows), nameof(CountText)); }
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
            var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var query = _book.All.AsEnumerable();
            if (_ownedOnly) query = query.Where(b => owned.Has(b.Name));
            if (_favouritesOnly) query = query.Where(b => favourites.Contains(b.Id));
            if (words.Length > 0)
                query = query.Where(b => words.All(w => Matches(b, w)));

            return query
                .Select(b => new { B = b, Owned = owned.Has(b.Name), Fav = favourites.Contains(b.Id) })
                .OrderByDescending(x => x.Fav).ThenByDescending(x => x.Owned)
                .ThenBy(x => x.B.NoKnownSource && !x.Owned ? 1 : 0)
                .ThenBy(x => x.B.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => new BlueprintRow(
                    x.B.Id, x.B.Name, BlueprintKinds.Label(x.B.Type, x.B.Subtype), x.B.Maker ?? "",
                    string.Join(", ", x.B.Slots.Select(s => s.Ingredient).Distinct(StringComparer.OrdinalIgnoreCase)),
                    x.Owned, x.Fav, x.B.NoKnownSource))
                .ToList();
        }
    }

    public string CountText =>
        $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} of {_book.All.Count.ToString("N0", CultureInfo.InvariantCulture)}";

    private static bool Matches(Blueprint b, string word) =>
        b.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
        || BlueprintKinds.Label(b.Type, b.Subtype).Contains(word, StringComparison.OrdinalIgnoreCase)
        || (b.Maker?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)
        || b.Slots.Any(s => s.Ingredient.Contains(word, StringComparison.OrdinalIgnoreCase));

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
            Raise(nameof(ChosenId), nameof(Chosen), nameof(Card), nameof(Slots), nameof(Results), nameof(HasChosen));
        }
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
                b.Id, b.Name, BlueprintKinds.Label(b.Type, b.Subtype), meta,
                owned, fav, b.NoKnownSource && !owned, b.NoKnownSource && !owned ? UnobtainableNote : null,
                targetText, missing.Count > 0,
                targets.Count == 0 ? "" : string.Join(", ", targets));
        }
    }

    /// <summary>The ingredients of the open blueprint, each with its quality box.</summary>
    public IReadOnlyList<BlueprintSlotRow> Slots => _slots;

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
                useCubicScu: _get().UseCubicScu, quality: CraftMaths.NeutralQuality, changed: RaiseResults)).ToList();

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
    string Id, string Name, string KindText, string MetaText, bool IsOwned, bool IsFavourite,
    bool IsUnobtainable, string? UnobtainableText, string TargetText, bool CanTarget, string TargetOresText);
