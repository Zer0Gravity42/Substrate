using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Mining.Core.Stats;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public class StatsSendingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "stats-sending-tests-" + Guid.NewGuid().ToString("N"));

    public StatsSendingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return answer(request);
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body = "", RetryConditionHeaderValue? retryAfter = null)
    {
        var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfter is not null) r.Headers.RetryAfter = retryAfter;
        return r;
    }

    private sealed class FakeTransport(params UploadOutcome[] outcomes) : IStatsTransport
    {
        private int _next;
        public List<string> Sent { get; } = [];

        public Task<UploadResult> PostAsync(string json, CancellationToken cancel)
        {
            Sent.Add(json);
            var outcome = _next < outcomes.Length ? outcomes[_next++] : UploadOutcome.Accepted;
            return Task.FromResult(new UploadResult(outcome, outcome.ToString(), RetryAfter: outcome == UploadOutcome.RateLimited ? TimeSpan.FromHours(2) : null));
        }
    }

    [Fact]
    public async Task A_summary_is_posted_as_json_to_the_stats_path_with_the_schema_header_and_no_invite_code()
    {
        var handler = new FakeHandler(_ => Reply(HttpStatusCode.Created, """{"stored":"stats/2026-12-07/ab-1.json"}"""));
        var uploader = new StatsUploader(new HttpClient(handler), new Uri("https://up.example/"));

        var result = await uploader.PostAsync("""{"schema":1}""", default);

        Assert.Equal(UploadOutcome.Accepted, result.Outcome);
        var sent = handler.Last!;
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://up.example/v1/stats", sent.RequestUri!.ToString());
        Assert.Equal(StatsSummary.SchemaVersion.ToString(), sent.Headers.GetValues("X-Stats-Schema").Single());
        Assert.Equal("application/json", sent.Content!.Headers.ContentType!.MediaType);
        Assert.Null(sent.Headers.Authorization);
        Assert.Equal("""{"schema":1}""", handler.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "bad summary", UploadOutcome.Rejected)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "too large", UploadOutcome.Rejected)]
    [InlineData(HttpStatusCode.TooManyRequests, "daily limit reached", UploadOutcome.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "paused", UploadOutcome.Paused)]
    [InlineData(HttpStatusCode.InternalServerError, "server error", UploadOutcome.Retry)]
    public async Task Each_answer_maps_to_an_outcome(HttpStatusCode status, string error, UploadOutcome want)
    {
        var handler = new FakeHandler(_ => Reply(status, $$"""{"error":"{{error}}"}""", status == HttpStatusCode.TooManyRequests ? new RetryConditionHeaderValue(TimeSpan.FromMinutes(90)) : null));
        var result = await new StatsUploader(new HttpClient(handler), new Uri("https://up.example/")).PostAsync("{}", default);
        Assert.Equal(want, result.Outcome);
        if (want == UploadOutcome.RateLimited) Assert.Equal(TimeSpan.FromMinutes(90), result.RetryAfter);
    }

    [Fact]
    public async Task No_answer_is_a_retry_not_a_throw()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("offline"));
        var result = await new StatsUploader(new HttpClient(handler), new Uri("https://up.example/")).PostAsync("{}", default);
        Assert.Equal(UploadOutcome.Retry, result.Outcome);
    }

    [Fact]
    public void The_outbox_keeps_the_newest_few_oldest_first_and_can_be_emptied()
    {
        var outbox = new StatsOutbox(Path.Combine(_dir, "outbox"));
        var t = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < StatsPolicy.MaxQueued + 3; i++) outbox.Add($$"""{"n":{{i}}}""", t.AddMinutes(i));

        var waiting = outbox.Pending();
        Assert.Equal(StatsPolicy.MaxQueued, waiting.Count);
        Assert.Equal("""{"n":3}""", File.ReadAllText(waiting[0]));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "outbox"), "*.tmp"));

        outbox.Clear();
        Assert.Empty(outbox.Pending());
        Assert.Empty(new StatsOutbox(Path.Combine(_dir, "nowhere")).Pending());
    }

    [Fact]
    public async Task Sending_goes_oldest_first_and_stops_at_trouble_keeping_the_rest()
    {
        var outbox = new StatsOutbox(Path.Combine(_dir, "outbox"));
        var t = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        outbox.Add("""{"n":1}""", t);
        outbox.Add("""{"n":2}""", t.AddMinutes(1));
        outbox.Add("""{"n":3}""", t.AddMinutes(2));
        var transport = new FakeTransport(UploadOutcome.Accepted, UploadOutcome.Retry);

        var result = await StatsSender.SendAsync(outbox, transport, () => true, default);

        Assert.Equal(1, result.Sent);
        Assert.Equal(UploadOutcome.Retry, result.Stopped!.Outcome);
        Assert.Equal(["""{"n":1}""", """{"n":2}"""], transport.Sent);
        Assert.Equal(2, outbox.Pending().Count);
    }

    [Fact]
    public async Task A_refused_summary_is_dropped_and_the_rest_still_go()
    {
        var outbox = new StatsOutbox(Path.Combine(_dir, "outbox"));
        var t = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        outbox.Add("""{"n":1}""", t);
        outbox.Add("""{"n":2}""", t.AddMinutes(1));
        var result = await StatsSender.SendAsync(outbox, new FakeTransport(UploadOutcome.Rejected, UploadOutcome.Accepted), () => true, default);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Dropped);
        Assert.Null(result.Stopped);
        Assert.Empty(outbox.Pending());
    }

    [Fact]
    public async Task Nothing_goes_once_sharing_is_off()
    {
        var outbox = new StatsOutbox(Path.Combine(_dir, "outbox"));
        outbox.Add("{}", DateTime.UtcNow);
        var transport = new FakeTransport();
        var result = await StatsSender.SendAsync(outbox, transport, () => false, default);
        Assert.Empty(transport.Sent);
        Assert.Equal(0, result.Sent);
    }
}
