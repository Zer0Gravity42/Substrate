using System.Globalization;
using System.Windows.Input;
using Mining.Core.Ores;
using Mining.Core.Pricing;

namespace Mining.App.ViewModels;

/// <summary>One ore in the Ore Finder's list: name, rarity, signature, refined price.</summary>
public sealed record OreListRow(string Name, Rarity Rarity, string SignatureText, string PriceText, OreChoice? Choice = null);

/// <summary>A place on the chosen ore's card, with its share as text and as a bar width (0..1).</summary>
public sealed record OrePlaceRow(string System, string Place, string KindText, string ShareText, double Bar);

/// <summary>A terminal that buys the chosen ore: name, price, and how old the report is (Old when over a month).</summary>
public sealed record OreSellRow(string Terminal, string PriceText, string AgeText, bool IsOld);

/// <summary>A blueprint on the chosen ore's card.</summary>
public sealed record OreBlueprintRow(string Name, string SlotsText, string Category, bool IsOwned = false, bool NoKnownSource = false)
{
    /// <summary>Greyed out: in the game but no mission gives it. A blueprint the player has is never greyed.</summary>
    public bool IsUnobtainable => NoKnownSource && !IsOwned;

    public string? UnobtainableText => IsUnobtainable ? "Exists in game but recipe not obtainable: no mission rewards it." : null;
}

/// <summary>The chosen ore's card.</summary>
public sealed record OreCard(
    string Name, Rarity Rarity, string SignatureText, string PriceText, bool IsTarget,
    IReadOnlyList<ClusterStepRow> Cluster, IReadOnlyList<OrePlaceRow> Places, IReadOnlyList<OreBlueprintRow> Blueprints, IReadOnlyList<OreSellRow> SellPoints)
{
    public bool HasSellPoints => SellPoints.Count > 0;
    public string RarityText => Rarity.ToString().ToUpperInvariant();
    public bool HasPlaces => Places.Count > 0;
    public bool HasBlueprints => Blueprints.Count > 0;
}

/// <summary>The Ore Finder page: every ore by rarity, and for the chosen one where it is found, what it sells for and what it makes.</summary>
public sealed partial class MainViewModel
{
    private OreAtlas _atlas = OreAtlas.Default;
    private string _finderSearch = "";
    private string? _chosenOre;
    private SellBook? _sell;

    /// <summary>The places and blueprints table; the app's own by default.</summary>
    public OreAtlas Atlas
    {
        get => _atlas;
        set { _atlas = value ?? OreAtlas.Empty; RaiseOreFinder(); }
    }

    public string FinderSearch
    {
        get => _finderSearch;
        set { _finderSearch = value ?? ""; Raise(); Raise(nameof(OreRows)); }
    }

    /// <summary>Rarest first, then by signature; filtered by the search box.</summary>
    public IReadOnlyList<OreListRow> OreRows =>
        _catalog.Ores
            .Where(o => _finderSearch.Length == 0 || o.Name.Contains(_finderSearch.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o => o.Rarity).ThenBy(o => o.Signature)
            .Select(o => new OreListRow(o.Name, o.Rarity, o.Signature.ToString("N0", Inv), PriceText(o.Name), Ores.FirstOrDefault(c => string.Equals(c.Name, o.Name, StringComparison.OrdinalIgnoreCase))))
            .ToList();

    public OreListRow? ChosenOreRow
    {
        get => OreRows.FirstOrDefault(r => string.Equals(r.Name, ChosenOre, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is null) return; // the list refreshes; keep the choice
            ChosenOre = value.Name;
        }
    }

    /// <summary>The ore on the card: the one picked, else the last scan's likeliest, else the rarest.</summary>
    public string ChosenOre
    {
        get => _chosenOre ?? _lastScan?.ChartOre?.Name ?? _catalog.Ores.OrderByDescending(o => o.Rarity).ThenBy(o => o.Signature).First().Name;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, _chosenOre, StringComparison.OrdinalIgnoreCase)) return;
            _chosenOre = value;
            Raise(nameof(ChosenOre), nameof(ChosenOreRow), nameof(OreCard));
        }
    }

    public OreCard? OreCard
    {
        get
        {
            if (_catalog.Find(ChosenOre) is not { } ore) return null;
            var facts = _atlas.For(ore.Name);
            var top = facts.Places.Max(p => p.Share) ?? 0;
            var cluster = Enumerable.Range(1, 6)
                .Select(n => new ClusterStepRow("×" + n.ToString(Inv), (ore.Signature * n).ToString("N0", Inv), false)).ToList();
            var places = facts.Places.Select(p => new OrePlaceRow(
                p.System, p.Place, p.Kind is { Length: > 0 } k ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(k.Replace('_', ' ')) : "",
                p.Share is { } s ? s.ToString("0.#%", Inv) : "",
                p.Share is { } v && top > 0 ? v / top : 0)).ToList();
            var blueprints = facts.Blueprints.Select(b => new OreBlueprintRow(
                b.Name, b.Slots is { } n ? $"{n.ToString(Inv)} slot{(n == 1 ? "" : "s")}" : "", b.Category ?? "", _owned.Has(b.Name), b.NoKnownSource))
                .OrderByDescending(b => b.IsOwned).ThenBy(b => b.IsUnobtainable).ToList();
            var isTarget = (_get().TargetOres ?? []).Contains(ore.Name);
            var sells = (_sell?.For(ore.Name) ?? []).Take(8).Select(p => new OreSellRow(
                p.Terminal, p.PricePerScu.ToString("N0", Inv) + " aUEC", p.Reported is { } at ? Age(at) + " ago" : "", p.Reported is { } r && Clock() - r > TimeSpan.FromDays(30))).ToList();
            return new OreCard(ore.Name, ore.Rarity, ore.Signature.ToString("N0", Inv), PriceText(ore.Name), isTarget, cluster, places, blueprints, sells);
        }
    }

    /// <summary>Where each ore sells (UEX), or null when none was ever fetched.</summary>
    public SellBook? Sell
    {
        get => _sell;
        set
        {
            if (ReferenceEquals(_sell, value)) return;
            _sell = value;
            Raise(nameof(Sell), nameof(OreCard));
        }
    }

    /// <summary>Where the places and blueprints come from, or a note that they are not in yet.</summary>
    public string AtlasSourceText => _atlas.Source is { Length: > 0 } s ? DropShareNote(s) : "Where-to-find and blueprint tables are not in this build yet.";

    /// <summary>The data file's source line ends with a note on how shares are worked out; the page does not show it.</summary>
    private static string DropShareNote(string source)
    {
        var at = source.IndexOf("A place's share", StringComparison.Ordinal);
        return at < 0 ? source : source[..at].TrimEnd();
    }

    private string PriceText(string ore) =>
        _prices?.RefinedPricePerScu(ore) is { } p ? p.ToString("N0", Inv) + " aUEC/SCU" : "";

    private OwnedBlueprintBook _owned = new();
    private ICommand? _rescanOwnedCommand;

    /// <summary>The blueprints the player has received, read from the game's log; empty until scanned.</summary>
    public OwnedBlueprintBook OwnedBlueprints
    {
        get => _owned;
        set { _owned = value ?? new OwnedBlueprintBook(); RaiseOwned(); }
    }

    /// <summary>Set by the host: scans the game's log for received blueprints and returns how many are new, or null when it cannot.</summary>
    public Func<int?>? ScanOwned { get; set; }

    public ICommand RescanOwnedCommand => _rescanOwnedCommand ??= new RelayCommand(RescanOwned);

    public string OwnedText => _ownedNote ?? (_owned.Count == 0 ? "No blueprints read from the game log yet." : $"{_owned.Count.ToString(Inv)} blueprints read from your game log.");
    private string? _ownedNote;

    public void RescanOwned()
    {
        var added = ScanOwned?.Invoke();
        _ownedNote = added is null ? "The game folder was not found, so the log was not read."
            : _owned.Problem ?? (added == 0 ? null : $"{added.Value.ToString(Inv)} new from the log; {_owned.Count.ToString(Inv)} in all.");
        RaiseOwned();
    }

    /// <summary>The game has logged new blueprints while the app runs: say so and refresh the marks.</summary>
    public void BlueprintsReceived(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return;
        Notify(names.Count == 1 ? $"Blueprint received: {names[0]}" : $"{names.Count.ToString(Inv)} blueprints received");
        _ownedNote = null;
        RaiseOwned();
    }

    private void RaiseOwned()
    {
        Raise(nameof(OwnedBlueprints), nameof(OwnedText), nameof(OreCard));
        _blueprints?.Refresh();
    }

    private void RaiseOreFinder() =>
        Raise(nameof(Atlas), nameof(OreRows), nameof(ChosenOreRow), nameof(OreCard), nameof(AtlasSourceText));
}
