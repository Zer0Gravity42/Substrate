using Mining.Core.Ores;
using Mining.Core.Pricing;

namespace Mining.Core.Tests;

public class SellBookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private const string Json = """
        { "status": "ok", "data": [
          { "commodity_name": "Quantainium", "terminal_name": "CRU-L1", "price_sell": 88000, "date_modified": 1795945586 },
          { "commodity_name": "Quantainium", "terminal_name": "Area 18", "price_sell": 91000, "date_modified": 1795945000 },
          { "commodity_name": "Quantainium", "terminal_name": "Nobody buys", "price_sell": 0, "date_modified": 1795945000 },
          { "commodity_name": "Agricium", "terminal_name": "Lorville", "price_sell": 2900 },
          { "commodity_name": "Medical Supplies", "terminal_name": "Lorville", "price_sell": 100 },
          { "commodity_name": "Gold", "terminal_name": "Lorville", "price_sell": "lots" } ] }
        """;

    [Fact]
    public void Terminals_come_best_price_first_and_only_for_catalog_ores_that_pay()
    {
        var book = SellBook.FromUexJson(Json, OreCatalog.Default, Now);
        Assert.Equal(["Area 18", "CRU-L1"], book.For("quantainium").Select(p => p.Terminal));
        Assert.Equal(91000m, book.For("Quantainium")[0].PricePerScu);
        Assert.Empty(book.For("Gold"));
        Assert.Empty(book.For("Medical Supplies"));
        Assert.False(book.IsEmpty);
    }

    [Fact]
    public void The_report_time_is_read_from_unix_seconds_when_given()
    {
        var book = SellBook.FromUexJson(Json, OreCatalog.Default, Now);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795945000), book.For("Quantainium")[0].Reported);
        Assert.Null(book.For("Agricium")[0].Reported);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"status\": \"error\" }")]
    [InlineData("[]")]
    public void A_response_of_the_wrong_shape_is_refused(string json) =>
        Assert.Throws<FormatException>(() => SellBook.FromUexJson(json, OreCatalog.Default, Now));

    [Fact]
    public void A_response_with_nothing_for_our_ores_is_empty()
    {
        var book = SellBook.FromUexJson("""{ "status": "ok", "data": [ { "commodity_name": "Scrap", "terminal_name": "x", "price_sell": 5 } ] }""", OreCatalog.Default, Now);
        Assert.True(book.IsEmpty);
    }
}
