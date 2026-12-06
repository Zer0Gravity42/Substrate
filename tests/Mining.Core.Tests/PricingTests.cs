using System.Net;
using System.Text;
using Mining.Core.Pricing;

namespace Mining.Core.Tests;

public sealed class PricingTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);
    private static readonly Uri UexUri = new("https://api.uexcorp.space/2.0/commodities");

    private readonly string _dir;
    private readonly string _cachePath;

    public PricingTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _cachePath = Path.Combine(_dir, "prices.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static string FixtureJson() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "uex-commodities.json"));

    private static PriceBook FixtureBook() => PriceBook.FromUexJson(FixtureJson(), Now);

    // ---- PriceBook ----

    [Fact]
    public void RefinedPrice_ReadsTheRefinedEntries()
    {
        var book = FixtureBook();

        Assert.Equal(28567m, book.RefinedPricePerScu("Bexalite"));
        Assert.Equal(28629m, book.RefinedPricePerScu("Gold"));
        Assert.Equal(27211m, book.RefinedPricePerScu("Borase"));
        Assert.Equal(46915m, book.RefinedPricePerScu("Lindinium"));
        Assert.Equal(Now, book.FetchedAt);
    }

    [Fact]
    public void RefinedPrice_Iron_IgnoresTheOreEntry()
    {
        Assert.Equal(3392m, FixtureBook().RefinedPricePerScu("Iron"));
    }

    [Theory]
    [InlineData("Quantanium")]
    [InlineData("")]
    [InlineData("Bexalite (Raw)")]
    [InlineData("Gold (Ore)")]
    [InlineData("Iron (Ore)")]
    public void RefinedPrice_UnknownOrRawOrOre_IsNull(string name)
    {
        Assert.Null(FixtureBook().RefinedPricePerScu(name));
    }

    [Fact]
    public void RefinedPrice_ZeroPrice_IsNull()
    {
        const string json = """{"status":"ok","data":[{"name":"Taranite","price_sell":0}]}""";

        Assert.Null(PriceBook.FromUexJson(json, Now).RefinedPricePerScu("Taranite"));
    }

    [Fact]
    public void RefinedPrice_FractionalPrice_IsKeptExactly()
    {
        const string json = """{"status":"ok","data":[{"name":"Agricium","price_sell":2571.25},{"name":"Tin","price_sell":null}]}""";

        var book = PriceBook.FromUexJson(json, Now);

        Assert.Equal(2571.25m, book.RefinedPricePerScu("Agricium"));
        Assert.Null(book.RefinedPricePerScu("Tin"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"status":"error","data":[]}""")]
    [InlineData("""{"status":"ok"}""")]
    [InlineData("[]")]
    public void FromUexJson_Malformed_Throws(string json)
    {
        Assert.ThrowsAny<FormatException>(() => PriceBook.FromUexJson(json, Now));
    }

    // ---- SellValue ----

    [Fact]
    public void Estimate_FiveAndAHalfScuOfBexalite()
    {
        var value = SellValue.Estimate(5.69, 28567);

        Assert.InRange(value, 162500m, 162599m);
        Assert.Equal(decimal.Round(value), value);
        Assert.Equal("163k", SellValue.Format(value));
    }

    [Fact]
    public void Estimate_AppliesYield()
    {
        Assert.Equal(8500m, SellValue.Estimate(10, 1000, 85));
    }

    [Fact]
    public void Estimate_YieldAboveHundred_BehavesAsHundred()
    {
        Assert.Equal(10000m, SellValue.Estimate(10, 1000, 150));
    }

    [Fact]
    public void Estimate_NegativeYield_GivesZero()
    {
        Assert.Equal(0m, SellValue.Estimate(10, 1000, -5));
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Estimate_InvalidScu_GivesZero(double scu)
    {
        Assert.Equal(0m, SellValue.Estimate(scu, 1000));
    }

    [Fact]
    public void Estimate_NegativePrice_GivesZero()
    {
        Assert.Equal(0m, SellValue.Estimate(10, -1000));
    }

    [Fact]
    public void Format_NineteenScuOfBexalite_Is556k()
    {
        Assert.Equal("556k", SellValue.Format(19.46m * 28567m));
    }

    [Theory]
    [InlineData(59826, "60k")]
    [InlineData(41633, "42k")]
    [InlineData(950, "950")]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1000, "1k")]
    [InlineData(999_499, "999k")]
    [InlineData(999_600, "1.0M")]
    [InlineData(1_250_000, "1.3M")]
    [InlineData(12_340_000, "12.3M")]
    public void Format_Examples(int aUec, string expected)
    {
        Assert.Equal(expected, SellValue.Format(aUec));
    }

    [Fact]
    public void Format_RoundsSubThousandToWhole()
    {
        Assert.Equal("950", SellValue.Format(949.5m));
        Assert.Equal("1k", SellValue.Format(999.5m));
    }

    // ---- PriceService ----

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private PriceService Service(FakeHandler handler, DateTimeOffset? at = null) =>
        new(new HttpClient(handler), _cachePath, () => at ?? Now);

    private async Task SeedCacheAsync()
    {
        var seeded = Service(new FakeHandler(_ => Ok(FixtureJson())));
        Assert.NotNull(await seeded.RefreshAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Refresh_Success_ReturnsBookAndWritesCache()
    {
        var handler = new FakeHandler(_ => Ok(FixtureJson()));
        var service = Service(handler);
        Assert.Null(service.Cached);

        var book = await service.RefreshAsync(CancellationToken.None);

        Assert.NotNull(book);
        Assert.Equal(28567m, book.RefinedPricePerScu("Bexalite"));
        Assert.Equal(Now, book.FetchedAt);
        Assert.Same(book, service.Cached);
        Assert.True(File.Exists(_cachePath));

        var reloaded = Service(new FakeHandler(_ => throw new InvalidOperationException("no network")));
        Assert.NotNull(reloaded.Cached);
        Assert.Equal(3392m, reloaded.Cached.RefinedPricePerScu("Iron"));
        Assert.Equal(Now, reloaded.Cached.FetchedAt);
    }

    [Fact]
    public async Task Refresh_SendsPlainGetWithGenericUserAgentOnly()
    {
        var handler = new FakeHandler(_ => Ok(FixtureJson()));

        await Service(handler).RefreshAsync(CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(UexUri, request.RequestUri);
        Assert.Null(request.Content);
        var header = Assert.Single(request.Headers);
        Assert.Equal("User-Agent", header.Key);
        Assert.Equal("MiningOverlay", Assert.Single(header.Value));
    }

    [Fact]
    public async Task Refresh_Http500_ReturnsCachedBook()
    {
        await SeedCacheAsync();
        var service = Service(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)),
            Now.AddHours(1));
        Assert.NotNull(service.Cached);

        var book = await service.RefreshAsync(CancellationToken.None);

        Assert.NotNull(book);
        Assert.Same(service.Cached, book);
        Assert.Equal(28567m, book.RefinedPricePerScu("Bexalite"));
        Assert.Equal(Now, book.FetchedAt);
    }

    [Fact]
    public async Task Refresh_NetworkError_NoCache_ReturnsNullWithoutThrowing()
    {
        var service = Service(new FakeHandler(_ => throw new HttpRequestException("offline")));

        var book = await service.RefreshAsync(CancellationToken.None);

        Assert.Null(book);
        Assert.Null(service.Cached);
        Assert.False(File.Exists(_cachePath));
    }

    [Fact]
    public async Task Refresh_MalformedJson_ReturnsCachedAndKeepsCacheFile()
    {
        await SeedCacheAsync();
        var before = File.ReadAllText(_cachePath);
        var service = Service(new FakeHandler(_ => Ok("{ not json")), Now.AddHours(1));

        var book = await service.RefreshAsync(CancellationToken.None);

        Assert.NotNull(book);
        Assert.Equal(Now, book.FetchedAt);
        Assert.Equal(before, File.ReadAllText(_cachePath));
    }

    [Fact]
    public async Task Refresh_EmptyData_ReturnsCachedAndKeepsCacheFile()
    {
        await SeedCacheAsync();
        var before = File.ReadAllText(_cachePath);
        var service = Service(new FakeHandler(_ => Ok("""{"status":"ok","data":[]}""")), Now.AddHours(1));
        var cached = service.Cached;
        Assert.NotNull(cached);

        var book = await service.RefreshAsync(CancellationToken.None);

        Assert.Same(cached, book);
        Assert.Same(cached, service.Cached);
        Assert.Equal(Now, book!.FetchedAt);
        Assert.Equal(28567m, book.RefinedPricePerScu("Bexalite"));
        Assert.Equal(before, File.ReadAllText(_cachePath));
    }

    [Fact]
    public async Task Refresh_MalformedJson_NoCache_ReturnsNull()
    {
        var service = Service(new FakeHandler(_ => Ok("""{"status":"error","data":[]}""")));

        Assert.Null(await service.RefreshAsync(CancellationToken.None));
        Assert.False(File.Exists(_cachePath));
    }

    [Fact]
    public async Task Refresh_Cancelled_ReturnsCachedWithoutThrowing()
    {
        await SeedCacheAsync();
        var service = Service(new FakeHandler(_ => Ok(FixtureJson())), Now.AddHours(1));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var book = await service.RefreshAsync(cts.Token);

        Assert.NotNull(book);
        Assert.Equal(Now, book.FetchedAt);
    }

    [Fact]
    public void Construct_CorruptCacheFile_HasNoCachedBook()
    {
        File.WriteAllText(_cachePath, "garbage");

        var service = Service(new FakeHandler(_ => Ok(FixtureJson())));

        Assert.Null(service.Cached);
    }
}
