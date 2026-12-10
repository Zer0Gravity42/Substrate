using System.Net;
using System.Text.Json;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class BootPingTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";
    private static readonly DateTime Now = new(2026, 12, 9, 18, 45, 12, DateTimeKind.Utc);

    private sealed class FakeTransport(Func<string, CancellationToken, Task<bool>> post) : IBootTransport
    {
        public List<string> Bodies { get; } = [];

        public Task<bool> PostAsync(string json, CancellationToken cancel)
        {
            Bodies.Add(json);
            return post(json, cancel);
        }
    }

    [Fact]
    public void The_ping_body_has_only_id_version_and_day()
    {
        using var doc = JsonDocument.Parse(BootPing.Json(Id, "1.2.1+abc1234", Now));
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(["day", "installId", "version"], names);
        Assert.Equal(Id, doc.RootElement.GetProperty("installId").GetString());
        Assert.Equal("1.2.1+abc1234", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal("2026-12-09", doc.RootElement.GetProperty("day").GetString());
    }

    [Fact]
    public void The_ping_carries_no_clock_time()
    {
        Assert.DoesNotMatch(@"\d{1,2}:\d{2}", BootPing.Json(Id, "1.0.0", Now));
    }

    [Theory]
    [InlineData("me@example.com")]
    [InlineData("Player[Bob]")]
    [InlineData("")]
    public void A_version_that_is_not_plain_text_is_sent_as_unknown(string version)
    {
        using var doc = JsonDocument.Parse(BootPing.Json(Id, version, Now));
        Assert.Equal("unknown", doc.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task No_ping_is_sent_when_sharing_is_off()
    {
        var transport = new FakeTransport((_, _) => Task.FromResult(true));
        await BootPing.SendAsync(transport, () => false, Id, "1.0.0", Now, CancellationToken.None);
        Assert.Empty(transport.Bodies);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-id")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    public async Task No_ping_is_sent_without_a_real_install_id(string? id)
    {
        var transport = new FakeTransport((_, _) => Task.FromResult(true));
        await BootPing.SendAsync(transport, () => true, id, "1.0.0", Now, CancellationToken.None);
        Assert.Empty(transport.Bodies);
    }

    [Fact]
    public async Task A_ping_is_sent_once_when_sharing_is_on()
    {
        var transport = new FakeTransport((_, _) => Task.FromResult(true));
        await BootPing.SendAsync(transport, () => true, Id, "1.0.0", Now, CancellationToken.None);
        Assert.Single(transport.Bodies);
    }

    [Fact]
    public async Task A_failing_transport_does_not_throw_and_is_called_once()
    {
        var transport = new FakeTransport((_, _) => throw new HttpRequestException("no network"));
        await BootPing.SendAsync(transport, () => true, Id, "1.0.0", Now, CancellationToken.None);
        Assert.Single(transport.Bodies); // no retry loop
    }

    [Fact]
    public async Task A_transport_that_returns_false_is_not_retried()
    {
        var transport = new FakeTransport((_, _) => Task.FromResult(false));
        await BootPing.SendAsync(transport, () => true, Id, "1.0.0", Now, CancellationToken.None);
        Assert.Single(transport.Bodies);
    }

    [Fact]
    public async Task A_hung_transport_is_cancelled_by_the_timeout()
    {
        var transport = new FakeTransport(async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); return true; });
        var started = System.Diagnostics.Stopwatch.StartNew();
        await BootPing.SendAsync(transport, () => true, Id, "1.0.0", Now, CancellationToken.None, timeout: TimeSpan.FromMilliseconds(80));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Single(transport.Bodies);
    }

    [Fact]
    public async Task The_uploader_posts_to_v1_boot_and_reports_the_answer()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);
        var uploader = new BootUploader(new HttpClient(handler), new Uri("https://up.example/"));
        Assert.True(await uploader.PostAsync("{}", CancellationToken.None));
        Assert.Equal("https://up.example/v1/boot", handler.LastUri);

        var refused = new BootUploader(new HttpClient(new RecordingHandler(HttpStatusCode.BadRequest)), new Uri("https://up.example/"));
        Assert.False(await refused.PostAsync("{}", CancellationToken.None));
    }

    [Fact]
    public async Task The_uploader_returns_false_instead_of_throwing_when_there_is_no_network()
    {
        var uploader = new BootUploader(new HttpClient(new ThrowingHandler()), new Uri("https://up.example/"));
        Assert.False(await uploader.PostAsync("{}", CancellationToken.None));
    }

    private sealed class RecordingHandler(HttpStatusCode code) : HttpMessageHandler
    {
        public string? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri?.ToString();
            return Task.FromResult(new HttpResponseMessage(code));
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("no network");
    }
}
