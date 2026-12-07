using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Mining.Core.Training;

public enum UploadOutcome
{
    /// <summary>The server stored the file (201).</summary>
    Accepted,

    /// <summary>The file itself was refused (size, type, name, checksum). Keep it locally; it will not go on its own.</summary>
    Rejected,

    /// <summary>The invite code is not accepted or has been switched off. Stop sending.</summary>
    Refused,

    /// <summary>The owner has paused uploads. Stop sending.</summary>
    Paused,

    /// <summary>The daily limit was reached. Wait for <see cref="UploadResult.RetryAfter"/>.</summary>
    RateLimited,

    /// <summary>Network trouble or a server error. Back off and try again.</summary>
    Retry,
}

/// <summary>What one PUT came to. <see cref="Key"/> is where the server stored it, when it did.</summary>
public sealed record UploadResult(UploadOutcome Outcome, string Message, string? Key = null, TimeSpan? RetryAfter = null);

/// <summary>One PUT of one file. The real implementation is <see cref="FrameUploader"/>; tests supply their own.</summary>
public interface IFrameTransport
{
    Task<UploadResult> PutAsync(string path, byte[] body, string contentType, string sha256, CancellationToken cancel);
}

/// <summary>
/// Sends a file to the upload Worker: PUT v1/frames/&lt;session&gt;/&lt;file&gt;, with the invite code as a bearer token and the
/// file's SHA-256 so the server rejects a damaged body. Maps every answer to an <see cref="UploadOutcome"/>; never throws
/// for network or server trouble. The HttpClient's timeout bounds each request.
/// </summary>
public sealed class FrameUploader : IFrameTransport
{
    private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromHours(1);

    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly string _code;

    public FrameUploader(HttpClient http, Uri baseUri, string inviteCode)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _base = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
        _code = string.IsNullOrWhiteSpace(inviteCode) ? throw new ArgumentException("An invite code is needed.", nameof(inviteCode)) : inviteCode.Trim();
    }

    public async Task<UploadResult> PutAsync(string path, byte[] body, string contentType, string sha256, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(_base, path))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        request.Content.Headers.ContentLength = body.Length;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _code);
        request.Headers.Add("X-Content-SHA256", sha256);

        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            return Map(response.StatusCode, response.Headers.RetryAfter, text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return new UploadResult(UploadOutcome.Retry, "no answer from the server: " + ex.Message);
        }
    }

    internal static UploadResult Map(HttpStatusCode status, RetryConditionHeaderValue? retryAfter, string body)
    {
        var error = ErrorOf(body);
        switch ((int)status)
        {
            case 201:
                return new UploadResult(UploadOutcome.Accepted, "stored", KeyOf(body));
            case 401:
                return new UploadResult(UploadOutcome.Refused, "invite code not accepted");
            case 403:
                return new UploadResult(UploadOutcome.Refused, "invite code switched off");
            case 503 when error == "paused":
                return new UploadResult(UploadOutcome.Paused, "the developer paused uploads");
            case 429:
                return new UploadResult(UploadOutcome.RateLimited, "daily limit reached", RetryAfter: RetryWait(retryAfter));
            case 400 or 411 or 413 or 415 or 404 or 405:
                return new UploadResult(UploadOutcome.Rejected, error ?? $"refused ({(int)status})");
            default:
                return new UploadResult(UploadOutcome.Retry, error ?? $"server answered {(int)status}");
        }
    }

    private static TimeSpan RetryWait(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta && delta > TimeSpan.Zero) return delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) return wait;
        }
        return DefaultRetryAfter;
    }

    private static string? ErrorOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? KeyOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("stored", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
