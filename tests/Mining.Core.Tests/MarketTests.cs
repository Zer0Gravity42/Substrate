using System.Globalization;
using System.Net;
using System.Text;
using Mining.Core.Alerts;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Pricing;
using Mining.Core.Reading;
using Mining.Core.Refining;

namespace Mining.Core.Tests;

/// <summary>Player-market prices from UEX marketplace listings (Task 20).</summary>
public sealed class MarketTests : IDisposable
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);

    private readonly string _dir;

    public MarketTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static string FixtureJson() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "uex-listings.json"));

    private static MarketBook FixtureBook() => MarketBook.FromUexJson(FixtureJson(), Catalog);

    /// <summary>A UEX listings response with one SCU sell listing per price, for <paramref name="ore"/> at <paramref name="quality"/>.</summary>
    private static string Listings(string ore, int quality, params decimal[] prices)
    {
        var items = prices.Select((p, i) =>
            $$"""{"id":{{i + 1}},"operation":"sell","title":"{{ore}} Q{{quality}} lot {{i + 1}}","unit":"scu","price":"{{p.ToString(CultureInfo.InvariantCulture)}}","is_sold_out":0,"quality":{{quality}}}""");
        return $$"""{"status":"ok","data":[{{string.Join(",", items)}}]}""";
    }

    // ---- ListingParser ----

    [Theory]
    [InlineData("Laranite 1000Q 0.25 SCU", "Laranite", 1000)]
    [InlineData("Iron Q710 - 0-72 SCU- refined- pickup at Orison", "Iron", 710)]
    [InlineData("Titanium - 916Q", "Titanium", 916)]
    [InlineData("958Q Copper 0.585 SCU", "Copper", 958)]
    [InlineData("Refined Lindinium quality 900", "Lindinium", 900)]
    public void Parse_TitleGivesOreAndQuality(string title, string ore, int quality)
    {
        var listing = ListingParser.Parse(title, "scu", 1000m, "sell");

        Assert.NotNull(listing);
        Assert.Equal(ore, listing.Ore);
        Assert.Equal(quality, listing.Quality);
        Assert.Equal(1000m, listing.PricePerScu);
        Assert.True(listing.IsSell);
    }

    [Fact]
    public void Parse_HighQualityWithoutNumber_HasNullQuality_AndBuyIsNotSell()
    {
        var listing = ListingParser.Parse("WTB 1SCU high quality Lindinium", "scu", 14_000_000m, "buy");

        Assert.NotNull(listing);
        Assert.Equal("Lindinium", listing.Ore);
        Assert.Null(listing.Quality);
        Assert.False(listing.IsSell);
    }

    [Theory]
    [InlineData("Government Cartography Agency Medal (Pristine)")]
    [InlineData("Golden Medallion")]        // "Gold" only as a whole word
    [InlineData("Stained Tint Shades")]     // not "Tin"
    public void Parse_TitleWithNoOre_IsNull(string title) =>
        Assert.Null(ListingParser.Parse(title, "scu", 1000m, "sell"));

    [Theory]
    [InlineData("unit")]
    [InlineData("cscu")]
    [InlineData("crate")]
    [InlineData("")]
    public void Parse_NonScuUnit_IsNull(string unit) =>
        Assert.Null(ListingParser.Parse("Lindinium Q950", unit, 1000m, "sell"));

    [Fact]
    public void Parse_UnitIsCaseInsensitive() =>
        Assert.NotNull(ListingParser.Parse("Lindinium Q950", " SCU ", 1000m, "sell"));

    [Fact]
    public void Parse_FirstOreNamedInTheTitleWins() =>
        Assert.Equal("Iron", ListingParser.Parse("Iron and Gold mix Q700", "scu", 1000m, "sell")!.Ore);

    [Fact]
    public void Parse_NonPositivePrice_IsNull() =>
        Assert.Null(ListingParser.Parse("Lindinium Q950", "scu", 0m, "sell"));

    // ---- MarketBook ----

    [Fact]
    public void Typical_IsTheMedianOfSellListingsWithin100Quality()
    {
        // Lindinium sells within 950 +- 100: 2,000,000 (950), 1,900,000 (980), 2,100,000 (900).
        // Ignored: the Q500 lot (out of range), the per-unit lot, the WTB request and the sold-out lot.
        var typical = FixtureBook().TypicalPerScu("Lindinium", 950);

        Assert.Equal(2_000_000m, typical);
    }

    [Fact]
    public void Typical_ListingsBehindTheFigure_AreTheThreeUsed()
    {
        var listings = FixtureBook().ListingsFor("Lindinium", 950);

        Assert.Equal([1_900_000m, 2_000_000m, 2_100_000m], listings.Select(l => l.PricePerScu).Order().ToArray());
        Assert.All(listings, l => Assert.True(l.IsSell));
        Assert.Contains(listings, l => l.Title == "Lindinium Q950 refined");
    }

    [Fact]
    public void Typical_WithTwoListings_IsNull()
    {
        var book = MarketBook.FromUexJson(Listings("Lindinium", 950, 2_000_000m, 2_100_000m), Catalog);

        Assert.Null(book.TypicalPerScu("Lindinium", 950));
        Assert.Empty(book.ListingsFor("Lindinium", 950));
    }

    [Fact]
    public void Typical_EvenCount_AveragesTheMiddleTwo()
    {
        var book = MarketBook.FromUexJson(Listings("Gold", 800, 100m, 200m, 300m, 400m), Catalog);

        Assert.Equal(250m, book.TypicalPerScu("Gold", 800));
    }

    [Fact]
    public void Typical_SpreadOverFiveTimes_IsNull()
    {
        // Exactly 5x is still one market; anything over is unrelated lots (per SCU mixed with whole-lot prices).
        var atFive = MarketBook.FromUexJson(Listings("Gold", 800, 100m, 300m, 500m), Catalog);
        var overFive = MarketBook.FromUexJson(Listings("Gold", 800, 100m, 300m, 501m), Catalog);

        Assert.Equal(300m, atFive.TypicalPerScu("Gold", 800));
        Assert.Null(overFive.TypicalPerScu("Gold", 800));
        Assert.Empty(overFive.ListingsFor("Gold", 800));
    }

    [Fact]
    public void Typical_OutsideTheQualityWindow_IsNull()
    {
        var book = MarketBook.FromUexJson(Listings("Lindinium", 950, 1m, 2m, 3m), Catalog);

        Assert.Equal(2m, book.TypicalPerScu("Lindinium", 850));
        Assert.Null(book.TypicalPerScu("Lindinium", 849));
    }

    [Fact]
    public void Typical_RowWithNoQuality_UsesAnyQuality()
    {
        var book = MarketBook.FromUexJson(Listings("Gold", 300, 100m, 110m, 120m, 130m), Catalog);

        Assert.Equal(115m, book.TypicalPerScu("Gold", 0));
        Assert.Null(book.TypicalPerScu("Gold", 900));
    }

    [Fact]
    public void Typical_FixtureAtAnyQuality_SpreadsTooWide_AndOneListingIsNotEnough()
    {
        // Lindinium at any quality takes in the Q500 lot: 300,000 .. 2,100,000 is 7x, over the 5x limit.
        // Laranite has only one listing.
        var book = FixtureBook();

        Assert.Null(book.TypicalPerScu("Lindinium", 0));
        Assert.Null(book.TypicalPerScu("Laranite", 0));
    }

    [Fact]
    public void Typical_BuyRequestsAreIgnored()
    {
        var json = """
            {"status":"ok","data":[
              {"operation":"buy","title":"WTB Gold Q800","unit":"scu","price":"900","quality":800},
              {"operation":"buy","title":"WTB Gold Q810","unit":"scu","price":"950","quality":810},
              {"operation":"sell","title":"Gold Q800","unit":"scu","price":"100","quality":800},
              {"operation":"sell","title":"Gold Q805","unit":"scu","price":"110","quality":805}
            ]}
            """;

        Assert.Null(MarketBook.FromUexJson(json, Catalog).TypicalPerScu("Gold", 800));
    }

    [Fact]
    public void FromUexJson_UsesTheQualityField_WhenTheTitleHasNone()
    {
        var json = """
            {"status":"ok","data":[
              {"operation":"sell","title":"Gold for sale","unit":"scu","price":"100","quality":800},
              {"operation":"sell","title":"Gold, pickup Levski","unit":"scu","price":"200","quality":810},
              {"operation":"sell","title":"Gold lot","unit":"scu","price":300,"quality":790}
            ]}
            """;

        Assert.Equal(200m, MarketBook.FromUexJson(json, Catalog).TypicalPerScu("Gold", 800));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"status":"error","data":[]}""")]
    [InlineData("""{"status":"ok"}""")]
    [InlineData("[]")]
    public void FromUexJson_Malformed_Throws(string json) =>
        Assert.Throws<FormatException>(() => MarketBook.FromUexJson(json, Catalog));

    // ---- Pipeline ----

    private const string LindiniumPrice = """{"status":"ok","data":[{"name":"Lindinium","price_sell":46915}]}""";

    // 10 SCU total, 20 % Lindinium Q950 = 2 SCU. No station data: best default yield 93 %.
    private static PanelReading LindiniumRock() =>
        new(new PixelRect(100, 100, 400, 500), 9000, 0.0, 0.0, Badge.Other, new PixelRect(400, 120, 80, 20), 10.0,
        [
            new CompositionRow(20, "LINDINIUM (ORE)", 950, new PixelRect(110, 300, 380, 24)),
            new CompositionRow(80, "INERT MATERIALS", 0, new PixelRect(110, 330, 380, 24)),
        ], 0.95);

    private PanelView Tick(Settings settings, PriceBook? prices, Func<MarketBook?> market, PanelReading? rock = null,
        SellBook? sell = null, LearnedYields? learned = null)
    {
        using var log = new SessionLog(Path.Combine(_dir, Guid.NewGuid().ToString("N")), () => Now.DateTime);
        var pipeline = new ReadingPipeline(new OneFrame(), new NoPings(), new OnePanel(rock ?? LindiniumRock()), new Focused(), Catalog,
            () => settings, () => prices, () => null, new AlertEngine(() => settings, Catalog), log, new ReaderHealth(),
            () => Now.DateTime, market, null, sell is null ? null : () => sell, learned is null ? null : () => learned);
        pipeline.Tick(); // a valid panel is shown when a second read agrees
        var state = pipeline.Tick();
        Assert.Equal(EngineStatus.Active, state.Status);
        return state.Panel!;
    }

    [Fact]
    public void Pipeline_TopIsTheMostProfitableOre_NotTheBiggest()
    {
        // 10 SCU: 60 % Iron (6 SCU, 3,392 per SCU) and 20 % Lindinium (2 SCU, 46,915 per SCU): Lindinium is worth far more.
        var rock = new PanelReading(new PixelRect(100, 100, 400, 500), 9000, 0.0, 0.0, Badge.Other, new PixelRect(400, 120, 80, 20), 10.0,
        [
            new CompositionRow(60, "IRON (ORE)", 500, new PixelRect(110, 270, 380, 24)),
            new CompositionRow(20, "LINDINIUM (ORE)", 950, new PixelRect(110, 300, 380, 24)),
            new CompositionRow(20, "INERT MATERIALS", 0, new PixelRect(110, 330, 380, 24)),
        ], 0.95);
        var book = PriceBook.FromUexJson("""{"status":"ok","data":[{"name":"Lindinium","price_sell":46915},{"name":"Iron","price_sell":3392}]}""", Now);

        Assert.Equal("Lindinium", Tick(new Settings(), book, () => null, rock).Summary!.Top!.OreName, ignoreCase: true);
        // With no prices at all the largest-SCU ore stays on top.
        Assert.Equal("Iron", Tick(new Settings(), null, () => null, rock).Summary!.Top!.OreName, ignoreCase: true);
    }

    private static PriceBook InGame() => PriceBook.FromUexJson(LindiniumPrice, Now);

    [Fact]
    public void Pipeline_ValueUsesTheBestRecentBuyerAndSaysWhoIt_Is()
    {
        // 2 SCU Lindinium at the default 93 % yield: 2 x 0.93 x 51,000 = 94,860, not the 46,915 average (87,262).
        var sell = SellBook.FromUexJson($$"""
            {"status":"ok","data":[
              {"commodity_name":"Lindinium","terminal_name":"TDD Area 18","price_sell":51000,"date_modified":{{Now.AddDays(-1).ToUnixTimeSeconds()}}},
              {"commodity_name":"Lindinium","terminal_name":"Stale Outpost","price_sell":90000,"date_modified":{{Now.AddDays(-20).ToUnixTimeSeconds()}}}]}
            """, Catalog, Now);

        var panel = Tick(new Settings(), InGame(), () => null, sell: sell);

        Assert.Equal("95k", panel.RowValues[0]);
        var sale = panel.RowSales![0]!;
        Assert.Equal("TDD Area 18", sale.Terminal);
        Assert.Equal(51000m, sale.PricePerScu);
        Assert.Equal(YieldSource.Formula, sale.YieldSource);
    }

    [Fact]
    public void Pipeline_ValueUsesTheYieldYourOrdersReturned()
    {
        // The player's orders returned 50 % of Lindinium: 2 x 0.5 x 46,915 = 46,915.
        var learned = LearnedYields.From([new LedgerEntry("a", "2026-12-12", "Levski", "Ferron Exchange", "Lindinium", 900, 10.0, 5.0, null, null, 10, false)]);

        var panel = Tick(new Settings(), InGame(), () => null, learned: learned);

        Assert.Equal("47k", panel.RowValues[0]);
        Assert.Equal(50.0, panel.RowSales![0]!.YieldPercent, 6);
        Assert.Equal(YieldSource.Orders, panel.RowSales![0]!.YieldSource);
        Assert.Equal("", panel.RowSales![0]!.Terminal); // no terminal report: UEX's general price
    }

    // Three Lindinium Q950 sell listings: median - 10,000, median, median + 10,000 (well inside the 5x spread).
    private static MarketBook Market(decimal median) =>
        MarketBook.FromUexJson(Listings("Lindinium", 950, median - 10_000m, median, median + 10_000m), Catalog);

    [Fact]
    public void Pipeline_MarketBetweenTwoAndTwentyTimesInGame_ShowsTheMarketFigure()
    {
        // 500,000 is 10.7x the in-game 46,915.
        var panel = Tick(new Settings(), InGame(), () => Market(500_000m));

        // In game: 2 x 0.93 x 46,915 = 87,262. Market: 2 x 0.93 x 500,000 = 930,000.
        Assert.Equal("87k", panel.RowValues[0]);
        Assert.NotNull(panel.RowMarkets);
        var market = panel.RowMarkets[0];
        Assert.NotNull(market);
        Assert.Equal("930k", market.Text);
        Assert.Equal(500_000m, market.PerScu);
        Assert.Equal(3, market.Listings.Count);
        Assert.False(market.ReplacesInGame);
        Assert.Equal("≈ 87k · ≈ market 930k", panel.ValueText(0));
        Assert.Null(panel.ValueText(1));
    }

    [Theory]
    [InlineData(93_830, true)]   // exactly 2 x 46,915
    [InlineData(93_829, false)]  // just under 2x
    public void Pipeline_TwoTimesBoundary(int median, bool shows)
    {
        var panel = Tick(new Settings(), InGame(), () => Market(median));

        Assert.Equal(shows, panel.MarketAt(0) is not null);
        Assert.Equal("87k", panel.RowValues[0]);
    }

    [Theory]
    [InlineData(938_300, true)]  // exactly 20 x 46,915
    [InlineData(938_301, false)] // just over 20x
    public void Pipeline_TwentyTimesBoundary(int median, bool shows) =>
        Assert.Equal(shows, Tick(new Settings(), InGame(), () => Market(median)).MarketAt(0) is not null);

    [Fact]
    public void Pipeline_MarketOver20TimesInGame_ShowsNoMarketFigure_InAnyMode()
    {
        // 2,000,000 is 42.6x the in-game 46,915: far more likely a whole-lot price than a market.
        var normal = Tick(new Settings(), InGame(), () => Market(2_000_000m));
        Assert.Null(normal.MarketAt(0));
        Assert.Equal("≈ 87k", normal.ValueText(0));

        var marketOnly = Tick(new Settings { PriceMode = PriceMode.MarketOnly }, InGame(), () => Market(2_000_000m));
        Assert.Null(marketOnly.MarketAt(0));
        Assert.Equal("87k", marketOnly.RowValues[0]);
        Assert.Equal("≈ 87k", marketOnly.ValueText(0));
    }

    [Fact]
    public void Pipeline_ListingsSpreadOverFiveTimes_ShowNoMarketFigure()
    {
        // 100,000 / 300,000 / 600,000: the median (300k, 6.4x) would pass both price gates, but the spread is 6x.
        var panel = Tick(new Settings(), InGame(),
            () => MarketBook.FromUexJson(Listings("Lindinium", 950, 100_000m, 300_000m, 600_000m), Catalog));

        Assert.Null(panel.MarketAt(0));
        Assert.Equal("≈ 87k", panel.ValueText(0));
    }

    [Fact]
    public void Pipeline_MarketUnderTwiceInGame_ShowsNone()
    {
        var panel = Tick(new Settings(), InGame(), () => Market(60_000m));

        Assert.Equal("87k", panel.RowValues[0]);
        Assert.Null(panel.RowMarkets?[0]);
        Assert.Equal("≈ 87k", panel.ValueText(0));
    }

    [Fact]
    public void Pipeline_InGameMode_NeverShowsTheMarket()
    {
        var calls = 0;
        var panel = Tick(new Settings { PriceMode = PriceMode.InGame }, InGame(), () => { calls++; return Market(500_000m); });

        Assert.Equal("≈ 87k", panel.ValueText(0));
        Assert.Null(panel.RowMarkets?[0]);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Pipeline_MarketOnly_ReplacesTheInGameFigure_WhenOneExists()
    {
        var withMarket = Tick(new Settings { PriceMode = PriceMode.MarketOnly }, InGame(), () => Market(60_000m));
        // Under 2x still counts in MarketOnly: 2 x 0.93 x 60,000 = 111,600.
        Assert.Equal("112k", withMarket.RowValues[0]);
        Assert.True(withMarket.RowMarkets![0]!.ReplacesInGame);
        Assert.Equal("≈ market 112k", withMarket.ValueText(0));

        var without = Tick(new Settings { PriceMode = PriceMode.MarketOnly }, InGame(),
            () => MarketBook.FromUexJson(Listings("Lindinium", 950, 1m, 2m), Catalog));
        Assert.Equal("87k", without.RowValues[0]);
        Assert.Equal("≈ 87k", without.ValueText(0));
    }

    [Fact]
    public void Pipeline_MarketOnly_NoInGamePrice_ShowsTheMarketFigure_The20xCapCannotApply()
    {
        // No in-game book at all: nothing to cap against, so only the listing guards (3+, 5x spread) apply.
        var panel = Tick(new Settings { PriceMode = PriceMode.MarketOnly }, null, () => Market(2_000_000m));

        Assert.Equal("3.7M", panel.RowValues[0]);
        Assert.True(panel.MarketAt(0)!.ReplacesInGame);
        Assert.Equal("≈ market 3.7M", panel.ValueText(0));

        // The spread guard still holds without an in-game price.
        var spread = Tick(new Settings { PriceMode = PriceMode.MarketOnly }, null,
            () => MarketBook.FromUexJson(Listings("Lindinium", 950, 100_000m, 300_000m, 600_000m), Catalog));
        Assert.Null(spread.MarketAt(0));
        Assert.Null(spread.ValueText(0));
    }

    [Fact]
    public void Pipeline_DefaultMode_NoInGamePrice_ShowsNoMarketFigure()
    {
        var panel = Tick(new Settings(), null, () => Market(500_000m));

        Assert.Null(panel.MarketAt(0));
        Assert.Null(panel.ValueText(0));
    }


    [Fact]
    public void Pipeline_DefaultModeIsInGamePlusMarketWhenHigher() =>
        Assert.Equal(PriceMode.InGamePlusMarketWhenHigher, new Settings().PriceMode);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pipeline_NoMarketData_OrAThrowingProvider_LeavesTheInGameFigureAlone(bool throws)
    {
        var panel = Tick(new Settings(), InGame(), () => throws ? throw new InvalidOperationException("boom") : null);

        Assert.Equal("87k", panel.RowValues[0]);
        Assert.Null(panel.RowMarkets?[0]);
        Assert.Equal("≈ 87k", panel.ValueText(0));
    }

    // ---- PriceService: listings fetch ----

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private Task<HttpResponseMessage>? _gate;

        public List<HttpRequestMessage> Requests { get; } = [];

        /// <summary>Answers every request when <paramref name="gate"/> completes.</summary>
        public static FakeHandler Gated(Task<HttpResponseMessage> gate) =>
            new(_ => throw new InvalidOperationException("gated")) { _gate = gate };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests)
                Requests.Add(request);
            ct.ThrowIfCancellationRequested();
            return _gate is { } gate ? await gate : respond(request);
        }
    }

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private string PricePath => Path.Combine(_dir, "prices.json");
    private string MarketPath => Path.Combine(_dir, "listings.json");

    private PriceService Service(FakeHandler handler) =>
        new(new HttpClient(handler), PricePath, () => Now, MarketPath, Catalog);

    [Fact]
    public async Task RefreshMarket_Success_ReturnsBook_WritesCache_AndSendsAPlainGet()
    {
        var handler = new FakeHandler(_ => Ok(FixtureJson()));
        var service = Service(handler);

        var book = await service.RefreshMarketAsync(CancellationToken.None);

        Assert.NotNull(book);
        Assert.Same(book, service.MarketCached);
        Assert.Equal(Now, book.FetchedAt);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(PriceService.MarketplaceListingsUri, request.RequestUri);
        Assert.Null(request.Content);
        Assert.Equal("MiningOverlay", request.Headers.UserAgent.ToString());
        Assert.True(File.Exists(MarketPath));

        var reloaded = Service(new FakeHandler(_ => throw new HttpRequestException("offline")));
        Assert.Equal(2_000_000m, reloaded.MarketCached?.TypicalPerScu("Lindinium", 950));
    }

    [Fact]
    public async Task RefreshMarket_Failures_KeepTheOldBook_AndNeverThrow()
    {
        var good = Service(new FakeHandler(_ => Ok(FixtureJson())));
        var first = await good.RefreshMarketAsync(CancellationToken.None);
        Assert.NotNull(first);

        foreach (var respond in new Func<HttpRequestMessage, HttpResponseMessage>[]
                 {
                     _ => throw new HttpRequestException("offline"),
                     _ => throw new TaskCanceledException("timeout"),
                     _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                     _ => Ok("{ not json"),
                     _ => Ok("""{"status":"ok","data":[]}"""),
                     _ => Ok("""{"status":"ok","data":[{"operation":"sell","title":"Medal","unit":"unit","price":"5"}]}"""),
                 })
        {
            var service = Service(new FakeHandler(respond));
            var book = await service.RefreshMarketAsync(CancellationToken.None);
            Assert.NotNull(book);
            Assert.Equal(2_000_000m, book.TypicalPerScu("Lindinium", 950));
        }
    }

    [Fact]
    public async Task RefreshMarket_NoCache_FailureIsNull()
    {
        var service = Service(new FakeHandler(_ => throw new HttpRequestException("offline")));

        Assert.Null(await service.RefreshMarketAsync(CancellationToken.None));
        Assert.Null(service.MarketCached);
    }

    [Fact]
    public async Task RefreshMarket_DoesNotTouchTheInGamePrices()
    {
        var service = Service(new FakeHandler(_ => throw new HttpRequestException("offline")));
        await service.RefreshMarketAsync(CancellationToken.None);

        Assert.Null(service.Cached);
        Assert.False(File.Exists(PricePath));
    }

    // ---- Carry-forward fixes from Task 8 ----

    [Fact]
    public void Construct_CacheWithNoUsablePrices_HasNoCachedBook()
    {
        File.WriteAllText(PricePath, """{"fetchedAt":"2026-12-03T18:30:00+00:00","uex":{"status":"ok","data":[]}}""");

        Assert.Null(Service(new FakeHandler(_ => Ok(FixtureJson()))).Cached);
    }

    [Fact]
    public async Task Refresh_WhileOneIsRunning_DoesNotStartASecondRequest()
    {
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = FakeHandler.Gated(gate.Task);
        var service = Service(handler);

        var first = service.RefreshMarketAsync(CancellationToken.None);
        var second = await service.RefreshMarketAsync(CancellationToken.None);

        Assert.Null(second);                 // returned the (empty) cache at once
        gate.SetResult(Ok(FixtureJson()));
        Assert.NotNull(await first);
        Assert.Single(handler.Requests);
    }

    // ---- fakes ----

    private sealed class OneFrame : IFrameSource
    {
        public Frame? Capture() => new(3840, 2160, new byte[16]);
    }

    private sealed class NoPings : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => [];
    }

    private sealed class OnePanel(PanelReading reading) : IPanelReader
    {
        public PanelReading? Read(Frame f) => reading;
    }

    private sealed class Focused : IForegroundProbe
    {
        public bool GameIsForeground => true;
    }
}
