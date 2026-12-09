using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mining.Core.Stats;

/// <summary>One POST of the boot ping. The real one is <see cref="BootUploader"/>; tests supply their own. True when the server took it.</summary>
public interface IBootTransport
{
    Task<bool> PostAsync(string json, CancellationToken cancel);
}

/// <summary>Posts the boot ping to the upload Worker (POST v1/boot). Never throws: no answer is false.</summary>
public sealed class BootUploader(HttpClient http, Uri baseUri) : IBootTransport
{
    private readonly HttpClient _http = http ?? throw new ArgumentNullException(nameof(http));
    private readonly Uri _base = baseUri ?? throw new ArgumentNullException(nameof(baseUri));

    public async Task<bool> PostAsync(string json, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, "v1/boot"))
            {
                Content = new StringContent(json, new UTF8Encoding(false), "application/json"),
            };
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// The small ping the app sends each time it starts, so boots can be counted at once instead of waiting for the daily summary.
/// It holds the random install ID, the app version and the UTC day, and nothing else (no clock time). It is sent only while
/// sharing is on, once per start, with a short timeout and no retry; a failure is ignored.
/// </summary>
public static partial class BootPing
{
    /// <summary>The longest a ping may take before it is given up.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    [GeneratedRegex(@"^[0-9a-f]{32}$")]
    private static partial Regex IdText();

    [GeneratedRegex(@"^[A-Za-z0-9 ._()+-]{1,64}$")]
    private static partial Regex SafeText();

    /// <summary>The ping's JSON body. A version that is not plain text is sent as "unknown".</summary>
    public static string Json(string installId, string appVersion, DateTime nowUtc) =>
        new JsonObject
        {
            ["installId"] = installId,
            ["version"] = appVersion is not null && SafeText().IsMatch(appVersion) ? appVersion : "unknown",
            ["day"] = nowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        }.ToJsonString();

    /// <summary>
    /// Sends one ping when <paramref name="sharing"/> says sharing is on and the ID is a real random ID. Swallows every failure,
    /// does not retry, and gives up after <paramref name="timeout"/> (default <see cref="DefaultTimeout"/>).
    /// </summary>
    public static async Task SendAsync(IBootTransport transport, Func<bool> sharing, string? installId, string appVersion, DateTime nowUtc,
        CancellationToken cancel, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(sharing);
        try
        {
            if (!sharing() || installId is null || !IdText().IsMatch(installId)) return;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(timeout ?? DefaultTimeout);
            await transport.PostAsync(Json(installId, appVersion, nowUtc), limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A ping that did not go is not worth a message or a retry.
        }
    }
}
