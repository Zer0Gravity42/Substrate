using System.Text;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Crafting;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public class BlueprintsViewModelTests
{
    private static readonly BlueprintBook Shipped = BlueprintBook.Default;

    private sealed class Harness
    {
        public Settings Settings { get; } = new();
        public int Saves { get; set; }
        public List<string> Notices { get; } = [];
        public int TargetsChanged { get; set; }
        public OwnedBlueprintBook Owned { get; set; } = new();
        public BlueprintsViewModel Vm { get; set; } = null!;
    }

    private static Harness Make(BlueprintBook? book = null)
    {
        var h = new Harness();
        h.Vm = new BlueprintsViewModel(
            book ?? Shipped, () => h.Owned, () => h.Settings, _ => h.Saves++,
            OreCatalog.Default.Ores.Select(o => o.Name), n => h.Notices.Add(n), () => h.TargetsChanged++);
        return h;
    }

    /// <summary>An owned book with these blueprint names, read from a log the way the app reads the game's.</summary>
    private static OwnedBlueprintBook Owned(params string[] names)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bp-owned-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllLines(Path.Combine(dir, "Game.log"),
                names.Select(n => $"<2026-11-21T01:03:49Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: {n}: \" [1] to queue."));
            var book = new OwnedBlueprintBook();
            book.Scan(dir);
            return book;
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static Blueprint AvesArms => Shipped.All.First(b => b.Name == "Aves Arms");

    [Fact]
    public void Every_blueprint_is_listed_and_the_count_says_so()
    {
        var h = Make();
        Assert.Equal(Shipped.All.Count, h.Vm.Rows.Count);
        Assert.Equal($"{Shipped.All.Count:N0} of {Shipped.All.Count:N0}", h.Vm.CountText);
    }

    [Fact]
    public void Search_matches_every_word_across_name_kind_and_ingredient()
    {
        var h = Make();
        h.Vm.Search = "aves arms";
        Assert.Contains(h.Vm.Rows, r => r.Name == "Aves Arms");
        Assert.True(h.Vm.Rows.Count < Shipped.All.Count);
        // Every blueprint whose name has both words is found; mission titles and contractors can add more.
        var named = Shipped.All.Where(b => b.Name.Contains("aves", StringComparison.OrdinalIgnoreCase) && b.Name.Contains("arms", StringComparison.OrdinalIgnoreCase));
        Assert.All(named, b => Assert.Contains(h.Vm.Rows, r => r.Id == b.Id));
    }

    [Theory]
    [InlineData("fr66")]
    [InlineData("FR-66")]
    [InlineData("fr 66")]
    [InlineData("FR 66")]
    public void Search_ignores_dashes_spaces_and_case_so_FR66_finds_FR_dash_66(string typed)
    {
        var h = Make();
        h.Vm.Search = typed;
        Assert.Contains(h.Vm.Rows, r => r.Name == "FR-66");
    }

    [Theory]
    [InlineData("froststar")]
    [InlineData("frost star")]
    [InlineData("Frost-Star")]
    public void Search_finds_a_hyphenated_name_typed_as_one_word_or_two(string typed)
    {
        var h = Make();
        h.Vm.Search = typed;
        Assert.Contains(h.Vm.Rows, r => r.Name == "Frost-Star SL");
    }

    [Fact]
    public void Search_finds_a_one_word_name_typed_as_two()
    {
        var h = Make();
        h.Vm.Search = "star burn";
        Assert.Contains(h.Vm.Rows, r => r.Name == "StarBurn");
    }

    [Fact]
    public void Search_with_only_punctuation_filters_nothing()
    {
        var h = Make();
        h.Vm.Search = " - ";
        Assert.Equal(Shipped.All.Count, h.Vm.Rows.Count);
    }

    [Theory]
    [InlineData("Hyūn", "hyun")]
    [InlineData("FR-66", "fr66")]
    [InlineData("  Frost - Star ", "froststar")]
    [InlineData(null, "")]
    public void The_search_key_is_lower_case_letters_and_digits_without_accents(string? text, string expected)
    {
        Assert.Equal(expected, BlueprintsViewModel.SearchKey(text));
    }

    [Fact]
    public void Unowned_only_hides_what_the_game_log_gave_you_and_excludes_owned_only()
    {
        var h = Make();
        h.Owned = Owned("Aves Arms");
        h.Vm.UnownedOnly = true;
        Assert.DoesNotContain(h.Vm.Rows, r => r.Name == "Aves Arms");
        Assert.Equal(Shipped.All.Count(b => !h.Owned.Has(b.Name)), h.Vm.Rows.Count);

        h.Vm.OwnedOnly = true; // turning one on turns the other off
        Assert.False(h.Vm.UnownedOnly);
        Assert.True(h.Vm.OwnedOnly);
        h.Vm.UnownedOnly = true;
        Assert.False(h.Vm.OwnedOnly);
    }

    [Fact]
    public void The_wiki_link_searches_the_blueprint_name_and_opens_through_the_opener()
    {
        var h = Make();
        var opened = new List<string>();
        h.Vm.OpenUrl = opened.Add;
        h.Vm.ChosenId = AvesArms.Id;
        Assert.Equal("https://starcitizen.tools/index.php?search=Aves%20Arms&go=Go", h.Vm.Card!.WikiUrl);
        h.Vm.OpenWikiCommand.Execute(null);
        Assert.Equal(["https://starcitizen.tools/index.php?search=Aves%20Arms&go=Go"], opened);
    }

    [Fact]
    public void The_open_blueprint_lists_its_contractor_odds_and_missions()
    {
        var h = Make();
        h.Vm.ChosenId = Shipped.All.First(b => b.Name == "Aril Arms").Id;
        var card = h.Vm.Card!;
        Assert.True(card.HasMissions);
        var source = Assert.Single(card.ObtainedFrom, s => s.Contractor == "Shubin Interstellar");
        Assert.Equal("14% per mission", source.OddsText);
        Assert.Contains("One of 7 blueprints in this reward", source.DetailText);
        Assert.Contains(source.Missions, m => m.Title == "XS Purchase Order: Ship Mined Ore" && m.Detail.StartsWith("Neutral · ", StringComparison.Ordinal));
        Assert.Equal($"Show {source.Missions.Count} missions", source.MissionsToggleText);
    }

    [Fact]
    public void Odds_read_as_whole_percent_and_one_decimal_below_ten()
    {
        Assert.Equal("14%", BlueprintsViewModel.OddsText(1.0 / 7));
        Assert.Equal("3.6%", BlueprintsViewModel.OddsText(0.25 / 7));
        Assert.Equal("0%", BlueprintsViewModel.OddsText(0));
        Assert.Equal("100%", BlueprintsViewModel.OddsText(1));
    }

    [Fact]
    public void The_list_row_names_the_best_contractor_with_its_odds_and_search_finds_contractors()
    {
        var h = Make();
        var aril = Shipped.All.First(b => b.Name == "Aril Arms");
        var row = h.Vm.Rows.First(r => r.Id == aril.Id);
        Assert.StartsWith("14% · Shubin Interstellar", row.SourceText, StringComparison.Ordinal);
        h.Vm.Search = "shubin";
        Assert.Contains(h.Vm.Rows, r => r.Id == aril.Id);
        h.Vm.Search = "purchase order ship mined";
        Assert.Contains(h.Vm.Rows, r => r.Id == aril.Id);
    }

    [Fact]
    public void Blueprints_named_by_their_file_sort_last_and_are_marked_so()
    {
        var h = Make();
        var rows = h.Vm.Rows;
        var raw = rows.Where(r => r.IsRawName).ToList();
        Assert.Equal(Shipped.All.Count(b => b.NameFromFile), raw.Count);
        var firstRaw = rows.ToList().FindIndex(r => r.IsRawName);
        Assert.True(firstRaw > 0);
        Assert.All(rows.Skip(firstRaw), r => Assert.True(r.IsRawName));
    }

    [Fact]
    public void Clicking_the_picture_shows_it_full_size_in_the_app_and_it_closes_again()
    {
        var h = Make();
        var opened = new List<string>();
        h.Vm.OpenUrl = opened.Add;
        h.Vm.ChosenId = AvesArms.Id;
        Assert.False(h.Vm.OpenPictureCommand.CanExecute(null)); // no picture: nothing to show
        Assert.False(h.Vm.IsPictureShown);

        h.Vm.OpenPictureCommand.Execute("C:/cache/aves.png");
        Assert.True(h.Vm.IsPictureShown);
        Assert.Equal("C:/cache/aves.png", h.Vm.ShownPicture);
        Assert.Empty(opened); // shown in the app, not handed to another program

        h.Vm.ClosePictureCommand.Execute(null);
        Assert.False(h.Vm.IsPictureShown);

        h.Vm.OpenPictureCommand.Execute("C:/cache/aves.png");
        h.Vm.ChosenId = Shipped.All.First(b => b.Name == "Aril Arms").Id; // another blueprint closes it
        Assert.False(h.Vm.IsPictureShown);
    }

    [Fact]
    public void Each_slider_moves_only_what_its_ingredient_changes_and_a_slot_with_no_effect_says_so()
    {
        // Aril Arms: Plating (Damage Mitigation), Insulative Liner (both temperatures), Plating Barrier (nothing: the game
        // file names Damage Mitigation for it but gives no range, and the wiki-side sites agree quality there does nothing).
        var h = Make();
        h.Vm.ChosenId = Shipped.All.First(b => b.Name == "Aril Arms").Id;
        string Line(string label) => h.Vm.Results.First(r => r.Label == label).ValueText;
        var slots = h.Vm.Slots;
        Assert.Equal(["Plating", "Insulative Liner", "Plating Barrier"], slots.Select(s => s.Name).ToArray());
        Assert.Equal([true, true, false], slots.Select(s => s.HasEffect).ToArray());
        Assert.Equal("This material does not affect stats in game right now.", slots[2].NoEffectText);
        Assert.Equal("", slots[0].NoEffectText);

        slots[0].QualityValue = 1000;
        Assert.Equal("+10%", Line("Damage Mitigation"));
        slots[0].QualityValue = 520; // a small drag still shows
        Assert.Equal("+0.4%", Line("Damage Mitigation"));

        slots[1].QualityValue = 1000;
        Assert.Equal("+20%", Line("Max Temp"));
        Assert.Equal("+20%", Line("Min Temp"));

        var before = h.Vm.Results.Select(r => r.ValueText).ToArray();
        slots[2].QualityValue = 0;
        Assert.Equal(before, h.Vm.Results.Select(r => r.ValueText).ToArray());
    }

    [Fact]
    public void Every_blueprint_says_where_it_comes_from()
    {
        var h = Make();
        Assert.All(h.Vm.Rows, r => Assert.False(string.IsNullOrWhiteSpace(r.SourceText)));
        h.Vm.ChosenId = AvesArms.Id;
        Assert.Equal("Obtained from The Council", h.Vm.Card!.SourceText);
    }

    [Fact]
    public void A_blueprint_with_no_known_source_says_so_and_one_in_a_pool_without_a_giver_says_that()
    {
        var h = Make();
        var none = Shipped.All.First(b => b.NoKnownSource && b.GivenBy.Count == 0);
        h.Vm.ChosenId = none.Id;
        Assert.StartsWith("No known source", h.Vm.Card!.SourceText);

        var book = BlueprintBook.Load(new MemoryStream(Encoding.UTF8.GetBytes("""
            { "blueprints": [ { "id": "pool-1", "name": "Pooled", "noKnownSource": false, "sources": [] } ] }
            """)));
        Assert.Equal("In a reward pool, but the game files do not name who gives it.", BlueprintsViewModel.SourceText(book.Find("pool-1")!));
    }

    [Fact]
    public void A_blueprint_given_by_several_givers_names_them_all_in_the_card_and_the_first_in_the_list()
    {
        var book = BlueprintBook.Load(new MemoryStream(Encoding.UTF8.GetBytes("""
            { "blueprints": [ { "id": "multi", "name": "Multi", "sources": [ "The Council", "The Collector" ] } ] }
            """)));
        var h = Make(book);
        h.Vm.ChosenId = "multi";
        Assert.Equal("Obtained from The Council and The Collector", h.Vm.Card!.SourceText);
        Assert.Equal("The Council +1", h.Vm.Rows.Single().SourceText);
    }

    [Fact]
    public void Owned_only_keeps_blueprints_the_game_log_gave_you()
    {
        var h = Make();
        h.Owned = Owned("Aves Arms");
        h.Vm.OwnedOnly = true;
        var only = Assert.Single(h.Vm.Rows);
        Assert.Equal("Aves Arms", only.Name);
        Assert.True(only.IsOwned);
    }

    [Fact]
    public void Owned_match_ignores_case_and_bracketed_grade()
    {
        var h = Make();
        h.Owned = Owned("aves arms [MIL-S2-A]");
        h.Vm.OwnedOnly = true;
        Assert.Contains(h.Vm.Rows, r => r.Name == "Aves Arms");
    }

    [Fact]
    public void Favourites_only_keeps_saved_favourites()
    {
        var h = Make();
        h.Settings.FavouriteBlueprints.Add(AvesArms.Id);
        h.Vm.FavouritesOnly = true;
        Assert.Equal(["Aves Arms"], h.Vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public void Favourites_are_listed_first_then_owned_then_the_rest_by_name()
    {
        var h = Make();
        h.Owned = Owned("Aves Arms");
        h.Settings.FavouriteBlueprints.Add(Shipped.All.First(b => b.Name == "P4-AR Rifle").Id);
        var rows = h.Vm.Rows;
        Assert.Equal("P4-AR Rifle", rows[0].Name);
        Assert.True(rows[0].IsFavourite);
        Assert.Equal("Aves Arms", rows[1].Name);
        Assert.True(rows[1].IsOwned);
    }

    [Fact]
    public void A_blueprint_with_no_known_source_is_greyed_unless_owned()
    {
        var h = Make();
        var grey = h.Vm.Rows.First(r => r.NoKnownSource);
        Assert.True(grey.IsUnobtainable);
        Assert.Equal(BlueprintsViewModel.UnobtainableNote, grey.UnobtainableText);

        h.Owned = Owned(grey.Name);
        var after = h.Vm.Rows.First(r => r.Id == grey.Id);
        Assert.False(after.IsUnobtainable);
        Assert.Null(after.UnobtainableText);
    }

    [Fact]
    public void Favourite_saves_once_per_change_and_removes_on_the_second_toggle()
    {
        var h = Make();
        h.Vm.ToggleFavourite(AvesArms.Id);
        Assert.Contains(AvesArms.Id, h.Settings.FavouriteBlueprints);
        Assert.Equal(1, h.Saves);
        h.Vm.ToggleFavourite(AvesArms.Id);
        Assert.DoesNotContain(AvesArms.Id, h.Settings.FavouriteBlueprints);
        Assert.Equal(2, h.Saves);
    }

    [Fact]
    public void Opening_a_blueprint_shows_its_ingredients_and_the_result_at_the_qualities_typed()
    {
        var h = Make();
        h.Vm.ChosenId = AvesArms.Id;
        Assert.True(h.Vm.HasChosen);
        Assert.Equal(AvesArms.Slots.Count, h.Vm.Slots.Count);
        Assert.All(h.Vm.Slots, s => Assert.Equal(CraftMaths.NeutralQuality, s.Quality));

        foreach (var slot in h.Vm.Slots) slot.QualityText = "1000";
        Assert.Contains(h.Vm.Results, r => r.ValueText == "+10%" && r.IsGood);
    }

    [Fact]
    public void A_quality_that_is_not_a_number_or_out_of_range_keeps_the_last_good_value()
    {
        var h = Make();
        h.Vm.ChosenId = AvesArms.Id;
        var slot = h.Vm.Slots[0];
        slot.QualityText = "abc";
        Assert.Equal(CraftMaths.NeutralQuality, slot.Quality);
        slot.QualityText = "1200";
        Assert.Equal(CraftMaths.NeutralQuality, slot.Quality);
        slot.QualityText = "700";
        Assert.Equal(700, slot.Quality);
    }

    [Fact]
    public void The_slider_and_the_typed_box_are_one_quality()
    {
        var slot = new BlueprintSlotRow("Casing", "Laranite", true, 0.03, 0, false, 500, () => { });
        slot.QualityValue = 812.4;
        Assert.Equal(812, slot.Quality);
        Assert.Equal("812", slot.QualityText);
        slot.QualityText = "300";
        Assert.Equal(300, slot.QualityValue, 6);
        slot.QualityValue = 5000;
        Assert.Equal(1000, slot.Quality);
        slot.QualityValue = double.NaN;
        Assert.Equal(500, slot.Quality);
    }

    [Fact]
    public void Needs_text_shows_the_minimum_quality_only_when_there_is_one()
    {
        Assert.Equal("Needs 800+", new BlueprintSlotRow("Casing", "Laranite", true, 0.03, 800, false, 500, () => { }).NeedsText);
        Assert.Equal("", new BlueprintSlotRow("Casing", "Laranite", true, 0.03, 0, false, 500, () => { }).NeedsText);
    }

    [Fact]
    public void Target_these_ores_adds_every_ore_once_names_them_and_never_removes()
    {
        var h = Make();
        h.Settings.TargetOres.Add("Gold");
        h.Vm.ChosenId = AvesArms.Id;
        Assert.Equal("Target these ores", h.Vm.Card!.TargetText);
        Assert.True(h.Vm.Card.CanTarget);

        h.Vm.TargetOres();

        var expected = AvesArms.Slots.Where(s => s.IsOre)
            .Select(s => CraftOres.TargetName(s.Ingredient, OreCatalog.Default.Ores.Select(o => o.Name)))
            .Distinct().ToList();
        Assert.NotEmpty(expected);
        foreach (var ore in expected) Assert.Contains(ore, h.Settings.TargetOres);
        Assert.Contains("Gold", h.Settings.TargetOres); // add only
        var notice = Assert.Single(h.Notices);
        Assert.StartsWith("Now targeting ", notice);
        foreach (var ore in expected) Assert.Contains(ore!, notice);
        Assert.Equal(1, h.TargetsChanged);
        Assert.Equal("All targeted", h.Vm.Card!.TargetText);
        Assert.False(h.Vm.Card.CanTarget);
    }

    [Fact]
    public void A_blueprint_with_no_ore_has_nothing_to_target()
    {
        var book = BlueprintBook.Load(new MemoryStream(Encoding.UTF8.GetBytes("""
            { "blueprints": [ { "id": "item-1", "name": "Item Only", "slots": [ { "name": "Part", "ingredient": "Insulative Liner", "isOre": false, "quantity": 2, "minQuality": 0 } ] } ] }
            """)));
        var h = Make(book);
        h.Vm.ChosenId = "item-1";
        Assert.Equal("No ores in this blueprint", h.Vm.Card!.TargetText);
        Assert.False(h.Vm.Card.CanTarget);
        h.Vm.TargetOres();
        Assert.Empty(h.Notices);
        Assert.Equal(0, h.Saves);
    }

    [Fact]
    public void Refresh_follows_the_owned_marks_without_reloading_the_list()
    {
        var h = Make();
        h.Vm.ChosenId = AvesArms.Id;
        Assert.False(h.Vm.Card!.IsOwned);
        h.Owned = Owned("Aves Arms");
        h.Vm.Refresh();
        Assert.True(h.Vm.Card!.IsOwned);
    }
}
