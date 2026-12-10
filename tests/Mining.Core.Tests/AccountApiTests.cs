using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Mining.Core.Account;

namespace Mining.Core.Tests;

public sealed class AccountApiTests
{
    private static readonly Uri Base = new("https://up.example/");

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return answer(request);
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body = "") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static (AccountApi Api, FakeHandler Handler) Make(HttpStatusCode status, string body = "")
    {
        var handler = new FakeHandler(_ => Reply(status, body));
        return (new AccountApi(new HttpClient(handler), Base), handler);
    }

    private const string Linked = """
        {"token":"abc123","account":{"id":"80351110224678912","username":"nelly","displayName":"Nelly","avatar":"8342729096ea3675442027381ff50dfe"}}
        """;

    [Fact]
    public async Task Link_posts_the_code_and_verifier_and_returns_the_token_and_profile()
    {
        var (api, handler) = Make(HttpStatusCode.OK, Linked);

        var result = await api.LinkAsync("the-code", "the-verifier", "http://127.0.0.1:53134/callback", "install-1", default);

        Assert.Equal(ApiResult.Ok, result.Outcome);
        Assert.Equal("abc123", result.Token);
        Assert.Equal(new DiscordProfile("80351110224678912", "nelly", "Nelly", "8342729096ea3675442027381ff50dfe"), result.Profile);
        var sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://up.example/v1/account/link", sent.RequestUri!.ToString());
        Assert.Null(sent.Headers.Authorization);
        Assert.Equal("application/json", sent.Content!.Headers.ContentType!.MediaType);
        var body = JsonNode.Parse(handler.LastBody!)!.AsObject();
        Assert.Equal("the-code", (string)body["code"]!);
        Assert.Equal("the-verifier", (string)body["verifier"]!);
        Assert.Equal("http://127.0.0.1:53134/callback", (string)body["redirectUri"]!);
        Assert.Equal("install-1", (string)body["installId"]!);
    }

    [Fact]
    public async Task Link_with_no_install_id_leaves_it_out()
    {
        var (api, handler) = Make(HttpStatusCode.OK, Linked);

        await api.LinkAsync("c", "v", "http://127.0.0.1:53134/callback", null, default);

        Assert.False(JsonNode.Parse(handler.LastBody!)!.AsObject().ContainsKey("installId"));
    }

    [Fact]
    public async Task A_missing_display_name_or_avatar_falls_back_to_the_username_and_no_picture()
    {
        var (api, _) = Make(HttpStatusCode.OK, """{"token":"t","account":{"id":"1","username":"nelly","displayName":null,"avatar":null}}""");

        var result = await api.LinkAsync("c", "v", "r", null, default);

        Assert.Equal(new DiscordProfile("1", "nelly", "nelly", null), result.Profile);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"discord refused"}""", ApiResult.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":"limit"}""", ApiResult.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"error":"paused"}""", ApiResult.Paused)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", ApiResult.Retry)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"bad body"}""", ApiResult.Rejected)]
    [InlineData(HttpStatusCode.InternalServerError, "", ApiResult.Retry)]
    [InlineData(HttpStatusCode.OK, """{"token":"t"}""", ApiResult.Retry)]
    [InlineData(HttpStatusCode.OK, "not json", ApiResult.Retry)]
    public async Task Link_answers_map_to_an_outcome_with_no_token(HttpStatusCode status, string body, ApiResult want)
    {
        var (api, _) = Make(status, body);

        var result = await api.LinkAsync("c", "v", "r", null, default);

        Assert.Equal(want, result.Outcome);
        Assert.Null(result.Token);
        Assert.Null(result.Profile);
    }

    [Fact]
    public async Task No_answer_is_a_retry_never_a_throw()
    {
        var api = new AccountApi(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("no route"))), Base);

        Assert.Equal(ApiResult.Retry, (await api.LinkAsync("c", "v", "r", null, default)).Outcome);
        Assert.Equal(ApiResult.Retry, (await api.GetAsync("t", default)).Outcome);
        Assert.Equal(ApiResult.Retry, await api.PutSaveAsync("t", "{}", default));
        Assert.Equal(ApiResult.Retry, (await api.GetSaveAsync("t", default)).Outcome);
        Assert.Equal(ApiResult.Retry, await api.SignOutAsync("t", default));
        Assert.Equal(ApiResult.Retry, await api.DeleteAsync("t", default));
    }

    [Fact]
    public async Task A_timeout_is_a_retry()
    {
        var api = new AccountApi(new HttpClient(new FakeHandler(_ => throw new TaskCanceledException("timed out"))), Base);

        Assert.Equal(ApiResult.Retry, await api.PutSaveAsync("t", "{}", default));
    }

    [Fact]
    public async Task Cancelling_throws()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var (api, _) = Make(HttpStatusCode.OK, Linked);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.LinkAsync("c", "v", "r", null, cancel.Token));
    }

    [Fact]
    public async Task Get_sends_the_bearer_token_and_reads_the_profile_and_save()
    {
        var (api, handler) = Make(HttpStatusCode.OK,
            """{"account":{"id":"1","username":"nelly","displayName":"Nelly","avatar":null},"save":{"bytes":2048,"day":"2026-12-10"}}""");

        var reply = await api.GetAsync("tok", default);

        Assert.Equal(ApiResult.Ok, reply.Outcome);
        Assert.Equal(new AccountInfo(new DiscordProfile("1", "nelly", "Nelly", null), 2048, "2026-12-10"), reply.Value);
        var sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("https://up.example/v1/account", sent.RequestUri!.ToString());
        Assert.Equal("Bearer", sent.Headers.Authorization!.Scheme);
        Assert.Equal("tok", sent.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task Get_with_no_save_yet_has_no_size_or_day()
    {
        var (api, _) = Make(HttpStatusCode.OK, """{"account":{"id":"1","username":"nelly","displayName":"Nelly","avatar":null},"save":null}""");

        var reply = await api.GetAsync("tok", default);

        Assert.Null(reply.Value!.SaveBytes);
        Assert.Null(reply.Value.SaveDay);
    }

    [Fact]
    public async Task Get_with_an_unknown_token_is_unauthorized()
    {
        var (api, _) = Make(HttpStatusCode.Unauthorized, """{"error":"unknown token"}""");

        var reply = await api.GetAsync("tok", default);

        Assert.Equal(ApiResult.Unauthorized, reply.Outcome);
        Assert.Null(reply.Value);
    }

    [Fact]
    public async Task Put_save_sends_the_json_with_the_bearer_token()
    {
        var (api, handler) = Make(HttpStatusCode.NoContent);

        var result = await api.PutSaveAsync("tok", """{"version":1}""", default);

        Assert.Equal(ApiResult.Ok, result);
        var sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.Equal("https://up.example/v1/account/save", sent.RequestUri!.ToString());
        Assert.Equal("tok", sent.Headers.Authorization!.Parameter);
        Assert.Equal("application/json", sent.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("""{"version":1}""", handler.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, ApiResult.TooLarge)]
    [InlineData(HttpStatusCode.TooManyRequests, ApiResult.RateLimited)]
    [InlineData(HttpStatusCode.Unauthorized, ApiResult.Unauthorized)]
    public async Task Put_save_answers_map_to_an_outcome(HttpStatusCode status, ApiResult want)
    {
        var (api, _) = Make(status, """{"error":"x"}""");
        Assert.Equal(want, await api.PutSaveAsync("tok", "{}", default));
    }

    [Fact]
    public async Task A_save_over_the_limit_is_not_sent()
    {
        var (api, handler) = Make(HttpStatusCode.NoContent);

        var result = await api.PutSaveAsync("tok", new string('x', CloudSave.MaxBytes + 1), default);

        Assert.Equal(ApiResult.TooLarge, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Get_save_returns_the_json()
    {
        var (api, handler) = Make(HttpStatusCode.OK, """{"version":1,"day":"2026-12-10"}""");

        var reply = await api.GetSaveAsync("tok", default);

        Assert.Equal(ApiResult.Ok, reply.Outcome);
        Assert.Equal("""{"version":1,"day":"2026-12-10"}""", reply.Value);
        Assert.Equal("https://up.example/v1/account/save", handler.Requests.Single().RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, handler.Requests.Single().Method);
    }

    [Fact]
    public async Task Get_save_with_none_stored_is_not_found()
    {
        var (api, _) = Make(HttpStatusCode.NotFound, """{"error":"no save"}""");

        var reply = await api.GetSaveAsync("tok", default);

        Assert.Equal(ApiResult.NotFound, reply.Outcome);
        Assert.Null(reply.Value);
    }

    [Fact]
    public async Task Sign_out_posts_to_the_signout_route()
    {
        var (api, handler) = Make(HttpStatusCode.NoContent);

        Assert.Equal(ApiResult.Ok, await api.SignOutAsync("tok", default));
        var sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://up.example/v1/account/signout", sent.RequestUri!.ToString());
        Assert.Equal("tok", sent.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task Delete_deletes_the_account_route()
    {
        var (api, handler) = Make(HttpStatusCode.NoContent);

        Assert.Equal(ApiResult.Ok, await api.DeleteAsync("tok", default));
        var sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Delete, sent.Method);
        Assert.Equal("https://up.example/v1/account", sent.RequestUri!.ToString());
        Assert.Equal("tok", sent.Headers.Authorization!.Parameter);
    }
}
