using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public class FrameUploaderTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public byte[]? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return answer(request);
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body = "", RetryConditionHeaderValue? retryAfter = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfter is not null) response.Headers.RetryAfter = retryAfter;
        return response;
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4e, 0x47, 1, 2, 3];
    private static readonly Uri Base = new("https://up.example/");

    private static (FrameUploader Uploader, FakeHandler Handler) Make(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHandler(answer);
        return (new FrameUploader(new HttpClient(handler), Base, "  test-code  "), handler);
    }

    [Fact]
    public async Task A_stored_file_is_accepted_with_its_key()
    {
        var (uploader, _) = Make(_ => Reply(HttpStatusCode.Created, """{"stored":"luke/2026-12-07/s1/argo-fov86-0001.png","sha256":"ab"}"""));
        var result = await uploader.PutAsync("v1/frames/s1/argo-fov86-0001.png", Png, "image/png", "ab", default);
        Assert.Equal(UploadOutcome.Accepted, result.Outcome);
        Assert.Equal("luke/2026-12-07/s1/argo-fov86-0001.png", result.Key);
    }

    [Fact]
    public async Task The_request_carries_the_trimmed_code_checksum_type_and_body()
    {
        var (uploader, handler) = Make(_ => Reply(HttpStatusCode.Created, """{"stored":"k"}"""));
        await uploader.PutAsync("v1/frames/s1/argo-fov86-0001.png", Png, "image/png", "deadbeef", default);
        var sent = handler.Last!;
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.Equal("https://up.example/v1/frames/s1/argo-fov86-0001.png", sent.RequestUri!.ToString());
        Assert.Equal("Bearer", sent.Headers.Authorization!.Scheme);
        Assert.Equal("test-code", sent.Headers.Authorization!.Parameter);
        Assert.Equal("deadbeef", sent.Headers.GetValues("X-Content-SHA256").Single());
        Assert.Equal("image/png", sent.Content!.Headers.ContentType!.MediaType);
        Assert.Equal(Png.Length, sent.Content.Headers.ContentLength);
        Assert.Equal(Png, handler.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, UploadOutcome.Refused)]
    [InlineData(HttpStatusCode.Forbidden, UploadOutcome.Refused)]
    [InlineData(HttpStatusCode.BadRequest, UploadOutcome.Rejected)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, UploadOutcome.Rejected)]
    [InlineData(HttpStatusCode.UnsupportedMediaType, UploadOutcome.Rejected)]
    [InlineData(HttpStatusCode.InternalServerError, UploadOutcome.Retry)]
    [InlineData(HttpStatusCode.BadGateway, UploadOutcome.Retry)]
    public void Each_status_maps_to_its_outcome(HttpStatusCode status, UploadOutcome expected)
    {
        Assert.Equal(expected, FrameUploader.Map(status, null, "").Outcome);
    }

    [Fact]
    public void A_paused_server_is_a_stop_not_a_retry()
    {
        var paused = FrameUploader.Map(HttpStatusCode.ServiceUnavailable, null, """{"error":"paused"}""");
        Assert.Equal(UploadOutcome.Paused, paused.Outcome);
        Assert.Equal(UploadOutcome.Retry, FrameUploader.Map(HttpStatusCode.ServiceUnavailable, null, "").Outcome);
    }

    [Fact]
    public void A_daily_limit_waits_for_retry_after()
    {
        var header = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
        var result = FrameUploader.Map((HttpStatusCode)429, header, """{"error":"daily limit reached"}""");
        Assert.Equal(UploadOutcome.RateLimited, result.Outcome);
        Assert.Equal(TimeSpan.FromSeconds(120), result.RetryAfter);
    }

    [Fact]
    public void A_rate_limit_without_a_header_waits_an_hour()
    {
        Assert.Equal(TimeSpan.FromHours(1), FrameUploader.Map((HttpStatusCode)429, null, "").RetryAfter);
    }

    [Fact]
    public void The_server_message_is_kept_for_a_rejected_file()
    {
        var result = FrameUploader.Map(HttpStatusCode.RequestEntityTooLarge, null, """{"error":"file too large"}""");
        Assert.Equal("file too large", result.Message);
    }

    [Fact]
    public async Task A_network_failure_is_a_retry_not_an_exception()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("no route to host"));
        var uploader = new FrameUploader(new HttpClient(handler), Base, "code");
        var result = await uploader.PutAsync("v1/frames/s1/argo-fov86-0001.png", Png, "image/png", "ab", default);
        Assert.Equal(UploadOutcome.Retry, result.Outcome);
    }

    [Fact]
    public async Task Cancelling_is_not_swallowed()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var handler = new FakeHandler(_ => throw new TaskCanceledException());
        var uploader = new FrameUploader(new HttpClient(handler), Base, "code");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => uploader.PutAsync("v1/frames/s1/a.png", Png, "image/png", "ab", cancel.Token));
    }

    [Fact]
    public void An_empty_code_is_refused_at_construction()
    {
        Assert.Throws<ArgumentException>(() => new FrameUploader(new HttpClient(), Base, "   "));
    }
}
