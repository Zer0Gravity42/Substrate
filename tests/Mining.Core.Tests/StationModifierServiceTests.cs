using System.Net;
using System.Text;
using Mining.Core.Pricing;

namespace Mining.Core.Tests;

public sealed class StationModifierServiceTests : IDisposable
{
    private const string Levski = "Refinement Center - Levski";

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);
    private static readonly Uri UexUri = new("https://api.uexcorp.space/2.0/refineries_yields");

    private readonly string _dir;
    private readonly string _cachePath;

    public StationModifierServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _cachePath = Path.Combine(_dir, "refinery-yields.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static string FixtureJson() => RefineryYieldTests.FixtureJson();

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

    private StationModifierService Service(FakeHandler handler, DateTimeOffset? at = null) =>
        new(new HttpClient(handler), _cachePath, () => at ?? Now);

    private async Task SeedCacheAsync()
    {
        var seeded = Service(new FakeHandler(_ => Ok(FixtureJson())));
        Assert.NotNull(await seeded.RefreshAsync(CancellationToken.None));
    }

    [Fact]
    public void YieldsUri_IsTheUexEndpoint()
    {
        Assert.Equal(UexUri, StationModifierService.YieldsUri);
    }

    [Fact]
    public async Task Refresh_Success_ReturnsModifiersAndWritesCache()
    {
        var service = Service(new FakeHandler(_ => Ok(FixtureJson())));
        Assert.Null(service.Cached);

        var m = await service.RefreshAsync(CancellationToken.None);

        Assert.NotNull(m);
        Assert.Equal(8, m.ModifierFor(Levski, "Bexalite"));
        Assert.Equal(Now, m.FetchedAt);
        Assert.Same(m, service.Cached);
        Assert.True(File.Exists(_cachePath));
        Assert.Equal(new[] { _cachePath }, Directory.GetFiles(_dir)); // no temp file left behind

        var reloaded = Service(new FakeHandler(_ => throw new InvalidOperationException("no network")));
        Assert.NotNull(reloaded.Cached);
        Assert.Equal(10, reloaded.Cached.ModifierFor(Levski, "Ice"));
        Assert.Equal(Now, reloaded.Cached.FetchedAt);
        Assert.Equal(3, reloaded.Cached.Stations.Count);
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
    public async Task Refresh_Http500_KeepsTheCache()
    {
        await SeedCacheAsync();
        var before = File.ReadAllText(_cachePath);
        var service = Service(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)),
            Now.AddHours(1));
        var cached = service.Cached;
        Assert.NotNull(cached);

        var m = await service.RefreshAsync(CancellationToken.None);

        Assert.Same(cached, m);
        Assert.Equal(Now, m!.FetchedAt);
        Assert.Equal(before, File.ReadAllText(_cachePath));
    }

    [Fact]
    public async Task Refresh_EmptyList_IsAFailure_AndKeepsTheCache()
    {
        await SeedCacheAsync();
        var before = File.ReadAllText(_cachePath);
        var service = Service(new FakeHandler(_ => Ok("""{"status":"ok","data":[]}""")), Now.AddHours(1));
        var cached = service.Cached;
        Assert.NotNull(cached);

        var m = await service.RefreshAsync(CancellationToken.None);

        Assert.Same(cached, m);
        Assert.Same(cached, service.Cached);
        Assert.Equal(before, File.ReadAllText(_cachePath));
    }

    [Fact]
    public async Task Refresh_EmptyList_NoCache_ReturnsNullAndWritesNothing()
    {
        var service = Service(new FakeHandler(_ => Ok("""{"status":"ok","data":[]}""")));

        Assert.Null(await service.RefreshAsync(CancellationToken.None));
        Assert.False(File.Exists(_cachePath));
    }

    [Fact]
    public async Task Refresh_MalformedJson_KeepsTheCache()
    {
        await SeedCacheAsync();
        var before = File.ReadAllText(_cachePath);
        var service = Service(new FakeHandler(_ => Ok("{ not json")), Now.AddHours(1));

        var m = await service.RefreshAsync(CancellationToken.None);

        Assert.NotNull(m);
        Assert.Equal(Now, m.FetchedAt);
        Assert.Equal(before, File.ReadAllText(_cachePath));
    }

    [Fact]
    public async Task Refresh_NetworkError_NoCache_ReturnsNullWithoutThrowing()
    {
        var service = Service(new FakeHandler(_ => throw new HttpRequestException("offline")));

        Assert.Null(await service.RefreshAsync(CancellationToken.None));
        Assert.Null(service.Cached);
        Assert.False(File.Exists(_cachePath));
    }

    [Fact]
    public async Task Refresh_Cancelled_ReturnsCachedWithoutThrowing()
    {
        await SeedCacheAsync();
        var service = Service(new FakeHandler(_ => Ok(FixtureJson())), Now.AddHours(1));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var m = await service.RefreshAsync(cts.Token);

        Assert.NotNull(m);
        Assert.Equal(Now, m.FetchedAt);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("""{"fetchedAt":"2026-12-03T18:30:00+00:00"}""")]
    [InlineData("""{"fetchedAt":"not a date","uex":{"status":"ok","data":[]}}""")]
    [InlineData("""{"fetchedAt":"2026-12-03T18:30:00+00:00","uex":{"status":"error","data":[]}}""")]
    [InlineData("""{"fetchedAt":"2026-12-03T18:30:00+00:00","uex":{"status":"ok","data":[]}}""")]
    [InlineData("""{"fetchedAt":"2026-12-03T18:30:00+00:00","uex":{"status":"ok","data":[{"commodity_name":"Gold (Ore)"}]}}""")]
    public void Construct_CorruptOrEmptyCacheFile_HasNoCachedModifiers(string content)
    {
        File.WriteAllText(_cachePath, content);

        var service = Service(new FakeHandler(_ => Ok(FixtureJson())));

        Assert.Null(service.Cached);
    }
}
