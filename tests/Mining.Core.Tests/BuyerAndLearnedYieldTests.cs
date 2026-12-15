using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Pricing;
using Mining.Core.Refining;

namespace Mining.Core.Tests;

/// <summary>A rock is worth what the best recent buyer pays for what the refinery really returns.</summary>
public sealed class BuyerAndLearnedYieldTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static long Ago(double days) => Now.AddDays(-days).ToUnixTimeSeconds();

    private static SellBook Sell(params (string Ore, string Terminal, int Price, double? DaysAgo)[] rows) =>
        SellBook.FromUexJson("{\"status\":\"ok\",\"data\":[" + string.Join(",", rows.Select(r =>
            $"{{\"commodity_name\":\"{r.Ore}\",\"terminal_name\":\"{r.Terminal}\",\"price_sell\":{r.Price}"
            + (r.DaysAgo is { } d ? $",\"date_modified\":{Ago(d)}" : "") + "}")) + "]}", OreCatalog.Default, Now);

    private static PriceBook Average(string ore, int price) =>
        PriceBook.FromUexJson($"{{\"status\":\"ok\",\"data\":[{{\"name\":\"{ore}\",\"price_sell\":{price}}}]}}", Now);

    // ---- BuyerPrice ----

    [Fact]
    public void BestBuyer_is_the_highest_recent_terminal_not_the_average()
    {
        var sell = Sell(("Riccite", "ArcCorp 141", 91000, 4), ("Riccite", "Lorville", 67000, 1));
        var buyer = BuyerPrice.Best("Riccite", sell, Average("Riccite", 68844), Now)!;
        Assert.Equal("ArcCorp 141", buyer.Terminal);
        Assert.Equal(91000m, buyer.PricePerScu);
        Assert.False(buyer.IsAverage);
    }

    [Fact]
    public void A_report_older_than_a_week_is_skipped_for_the_next_best_recent_one()
    {
        var sell = Sell(("Quantainium", "Fallow Field", 170000, 13), ("Quantainium", "Area 18", 150000, 2), ("Quantainium", "CRU-L1", 140000, 1));
        Assert.Equal("Area 18", BuyerPrice.Best("Quantainium", sell, null, Now)!.Terminal);
    }

    [Fact]
    public void With_no_recent_report_the_general_UEX_price_stands_in()
    {
        var sell = Sell(("Gold", "Old Place", 31000, 20), ("Gold", "Undated", 30000, null));
        var buyer = BuyerPrice.Best("Gold", sell, Average("Gold", 28489), Now)!;
        Assert.True(buyer.IsAverage);
        Assert.Equal("", buyer.Terminal);
        Assert.Equal(28489m, buyer.PricePerScu);
    }

    [Fact]
    public void With_neither_book_there_is_no_buyer()
    {
        Assert.Null(BuyerPrice.Best("Gold", null, null, Now));
        Assert.Null(BuyerPrice.Best("Gold", Sell(("Gold", "Old Place", 31000, 20)), null, Now));
        Assert.Null(BuyerPrice.Best("", Sell(("Gold", "Here", 1, 1)), null, Now));
    }

    // ---- LearnedYields ----

    private const string Levski = "Refinement Center - Levski";

    private static StationModifiers Fixture() => StationModifiers.FromUexJson(RefineryYieldTests.FixtureJson(), Now);

    private static LedgerEntry Order(string material, double? scuIn, double? scuOut, string day = "2026-12-12",
        string station = "Levski", string method = "Ferron Exchange") =>
        new($"{material}-{day}-{scuIn}-{scuOut}", day, station, method, material, 500, scuIn, scuOut, null, null, 10, false);

    [Fact]
    public void An_ore_with_orders_of_its_own_uses_what_they_returned()
    {
        // The owner's real order: 6.5 SCU of Iron in, 3.16 out.
        var learned = LearnedYields.From([Order("Iron", 6.5, 3.16)]);
        var estimate = learned.Estimate("Iron", new Settings(), Fixture());
        Assert.Equal(YieldSource.Orders, estimate.Source);
        Assert.Equal(48.6, estimate.Percent, 1);
    }

    [Fact]
    public void An_ore_with_no_orders_gets_the_formula_scaled_by_how_far_orders_fell_short()
    {
        var uex = Fixture();
        var settings = new Settings();
        var learned = LearnedYields.From([Order("Iron", 6.5, 2.9)]);

        var ironFormula = RefineryYield.PercentFor("Iron", settings, uex, Levski, "Ferron Exchange");
        var scale = 2.9 / 6.5 * 100.0 / ironFormula;
        var gold = learned.Estimate("Gold", settings, uex);

        Assert.Equal(YieldSource.Scaled, gold.Source);
        Assert.Equal(RefineryYield.PercentFor("Gold", settings, uex) * scale, gold.Percent, 6);
        Assert.True(gold.Percent < RefineryYield.PercentFor("Gold", settings, uex));
    }

    [Fact]
    public void With_no_orders_the_formula_stands_and_says_so()
    {
        var estimate = LearnedYields.None.Estimate("Gold", new Settings(), Fixture());
        Assert.Equal(YieldSource.Formula, estimate.Source);
        Assert.Equal(RefineryYield.PercentFor("Gold", new Settings(), Fixture()), estimate.Percent);
    }

    [Fact]
    public void Orders_that_do_not_show_both_amounts_or_that_return_more_than_went_in_are_ignored()
    {
        var learned = LearnedYields.From([Order("Silicon", null, 0.66), Order("Iron", 5, null), Order("Gold", 2, 3), Order("Tin", 0, 0)]);
        Assert.True(learned.IsEmpty);
    }

    [Fact]
    public void Only_the_newest_orders_of_an_ore_are_averaged()
    {
        // An old outlier (10 %), then five at 50 %.
        var entries = new List<LedgerEntry> { Order("Iron", 10, 1, day: "2026-11-01") };
        for (var i = 0; i < 5; i++)
            entries.Add(Order("Iron", 10, 5, day: "2026-12-0" + (i + 1)));
        Assert.Equal(50.0, LearnedYields.From(entries).Estimate("Iron", new Settings(), null).Percent, 6);
    }

    [Fact]
    public void Ore_names_match_with_or_without_the_ore_or_raw_tail()
    {
        var learned = LearnedYields.From([Order("Iron (Ore)", 10, 5)]);
        Assert.Equal(YieldSource.Orders, learned.Estimate("iron", new Settings(), null).Source);
    }

    [Fact]
    public void The_scale_is_never_above_the_formula_and_the_yield_never_above_100()
    {
        // An order that beat the formula does not push other ores over it.
        var learned = LearnedYields.From([Order("Iron", 10, 9.9)]);
        var gold = learned.Estimate("Gold", new Settings(), null);
        Assert.True(gold.Percent <= RefineryYield.PercentFor("Gold", new Settings(), null));
        Assert.InRange(learned.Estimate("Iron", new Settings(), null).Percent, 0, 100);
    }

    [Fact]
    public void A_named_method_uses_only_its_own_base_yield()
    {
        var settings = new Settings();
        settings.MethodBaseYields["Ferron Exchange"] = 40;
        Assert.Equal(40, RefineryYield.PercentFor("Unobtainium", settings, null, null, "Ferron Exchange"));
        Assert.Equal(45, RefineryYield.PercentFor("Unobtainium", settings, null, null, null));
        Assert.Equal(45, RefineryYield.PercentFor("Unobtainium", settings, null, null, "Something Else"));
    }
}
