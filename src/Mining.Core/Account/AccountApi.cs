using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mining.Core.Account;

/// <summary>How one account call to the Worker went.</summary>
public enum ApiResult
{
    /// <summary>Done (200 or 204).</summary>
    Ok,

    /// <summary>Nothing stored there (404): no cloud save yet.</summary>
    NotFound,

    /// <summary>The request itself was refused (400). Sending it again will not help.</summary>
    Rejected,

    /// <summary>The token is not known (signed out elsewhere or unlinked), or Discord refused the code.</summary>
    Unauthorized,

    /// <summary>The save is over <see cref="CloudSave.MaxBytes"/> (413, or caught before sending).</summary>
    TooLarge,

    /// <summary>Today's limit was reached (429). Try again tomorrow.</summary>
    RateLimited,

    /// <summary>The owner has paused the server.</summary>
    Paused,

    /// <summary>Network trouble, a timeout, a server error or an answer that could not be read. Try again later.</summary>
    Retry,
}

/// <summary>The outcome of a call that returns something, and the value when it was <see cref="ApiResult.Ok"/>.</summary>
public sealed record ApiReply<T>(ApiResult Outcome, T? Value = default);

/// <summary>What linking gave: the account token and the profile, both set only when it was <see cref="ApiResult.Ok"/>.</summary>
public sealed record LinkResult(ApiResult Outcome, string? Token = null, DiscordProfile? Profile = null);

/// <summary>The linked account as the Worker has it: the profile, and the cloud save's size and UTC day (null when there is none).</summary>
public sealed record AccountInfo(DiscordProfile Profile, long? SaveBytes, string? SaveDay);

/// <summary>The account routes of the upload Worker. The real one is <see cref="AccountApi"/>; tests supply their own.</summary>
public interface IAccountApi
{
    Task<LinkResult> LinkAsync(string code, string verifier, string redirectUri, string? installId, CancellationToken cancel);

    Task<ApiReply<AccountInfo>> GetAsync(string token, CancellationToken cancel);

    Task<ApiResult> PutSaveAsync(string token, string json, CancellationToken cancel);

    /// <summary>The cloud save's JSON, or <see cref="ApiResult.NotFound"/> when there is none.</summary>
    Task<ApiReply<string>> GetSaveAsync(string token, CancellationToken cancel);

    /// <summary>Revokes this token only; the cloud save stays.</summary>
    Task<ApiResult> SignOutAsync(string token, CancellationToken cancel);

    /// <summary>Unlinks: the Worker deletes the profile, the saves, every token and the install links.</summary>
    Task<ApiResult> DeleteAsync(string token, CancellationToken cancel);
}

/// <summary>
/// Talks to the upload Worker's /v1/account routes with the account token as a bearer token. Network trouble, timeouts and
/// answers it cannot read are <see cref="ApiResult.Retry"/>, never a throw; only cancelling throws.
/// </summary>
public sealed class AccountApi : IAccountApi
{
    private readonly HttpClient _http;
    private readonly Uri _base;

    public AccountApi(HttpClient http, Uri baseUri)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _base = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
    }

    public async Task<LinkResult> LinkAsync(string code, string verifier, string redirectUri, string? installId, CancellationToken cancel)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        ArgumentException.ThrowIfNullOrEmpty(verifier);
        ArgumentException.ThrowIfNullOrEmpty(redirectUri);
        var body = new JsonObject { ["code"] = code, ["verifier"] = verifier, ["redirectUri"] = redirectUri };
        if (!string.IsNullOrEmpty(installId)) body["installId"] = installId;
        var (outcome, text) = await SendAsync(HttpMethod.Post, "v1/account/link", null, body.ToJsonString(), cancel).ConfigureAwait(false);
        if (outcome != ApiResult.Ok) return new LinkResult(outcome);
        var root = ParseObject(text);
        if (root?["token"] is not JsonValue t || !t.TryGetValue<string>(out var token) || token.Length == 0
            || ProfileOf(root["account"]) is not { } profile)
            return new LinkResult(ApiResult.Retry);
        return new LinkResult(ApiResult.Ok, token, profile);
    }

    public async Task<ApiReply<AccountInfo>> GetAsync(string token, CancellationToken cancel)
    {
        var (outcome, text) = await SendAsync(HttpMethod.Get, "v1/account", token, null, cancel).ConfigureAwait(false);
        if (outcome != ApiResult.Ok) return new ApiReply<AccountInfo>(outcome);
        var root = ParseObject(text);
        if (ProfileOf(root?["account"]) is not { } profile) return new ApiReply<AccountInfo>(ApiResult.Retry);
        long? bytes = null;
        string? day = null;
        if (root!["save"] is JsonObject save)
        {
            if (save["bytes"] is JsonValue b && b.TryGetValue<long>(out var n)) bytes = n;
            if (save["day"] is JsonValue d && d.TryGetValue<string>(out var s)) day = s;
        }
        return new ApiReply<AccountInfo>(ApiResult.Ok, new AccountInfo(profile, bytes, day));
    }

    public async Task<ApiResult> PutSaveAsync(string token, string json, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > CloudSave.MaxBytes) return ApiResult.TooLarge;
        return (await SendAsync(HttpMethod.Put, "v1/account/save", token, json, cancel).ConfigureAwait(false)).Outcome;
    }

    public async Task<ApiReply<string>> GetSaveAsync(string token, CancellationToken cancel)
    {
        var (outcome, text) = await SendAsync(HttpMethod.Get, "v1/account/save", token, null, cancel).ConfigureAwait(false);
        return outcome == ApiResult.Ok ? new ApiReply<string>(ApiResult.Ok, text) : new ApiReply<string>(outcome);
    }

    public async Task<ApiResult> SignOutAsync(string token, CancellationToken cancel) =>
        (await SendAsync(HttpMethod.Post, "v1/account/signout", token, null, cancel).ConfigureAwait(false)).Outcome;

    public async Task<ApiResult> DeleteAsync(string token, CancellationToken cancel) =>
        (await SendAsync(HttpMethod.Delete, "v1/account", token, null, cancel).ConfigureAwait(false)).Outcome;

    private async Task<(ApiResult Outcome, string Text)> SendAsync(HttpMethod method, string path, string? token, string? json, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (token is not null) ArgumentException.ThrowIfNullOrEmpty(token);
        using var request = new HttpRequestMessage(method, new Uri(_base, path));
        if (json is not null) request.Content = new StringContent(json, new UTF8Encoding(false), "application/json");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            return (Map((int)response.StatusCode, text), text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (ApiResult.Retry, "");
        }
    }

    private static ApiResult Map(int status, string body) => status switch
    {
        200 or 201 or 204 => ApiResult.Ok,
        400 or 405 or 411 or 415 => ApiResult.Rejected,
        401 or 403 => ApiResult.Unauthorized,
        404 => ApiResult.NotFound,
        413 => ApiResult.TooLarge,
        429 => ApiResult.RateLimited,
        503 when ParseObject(body)?["error"] is JsonValue e && e.TryGetValue<string>(out var error) && error == "paused" => ApiResult.Paused,
        _ => ApiResult.Retry,
    };

    private static DiscordProfile? ProfileOf(JsonNode? node)
    {
        if (node is not JsonObject account) return null;
        string? Text(string key) => account[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        if (Text("id") is not { } id || Text("username") is not { } username) return null;
        return new DiscordProfile(id, username, Text("displayName") ?? username, Text("avatar"));
    }

    private static JsonObject? ParseObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
