using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Mining.Core.Pricing;

/// <summary>
/// Fetches UEX refinery yield modifiers and keeps the last good response on disk. Same contract as
/// <see cref="PriceService"/>: a plain GET with only a generic User-Agent, nothing user-specific sent
/// or logged; the cache file is <c>{"fetchedAt": "&lt;ISO 8601&gt;", "uex": &lt;UEX response&gt;}</c>,
/// written via a temp file. A cache file with no usable rows loads as null.
/// </summary>
public sealed class StationModifierService
{
    public static readonly Uri YieldsUri = new("https://api.uexcorp.space/2.0/refineries_yields");

    private const string UserAgent = "MiningOverlay";

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly Func<DateTimeOffset> _clock;
    private volatile StationModifiers? _cached;

    public StationModifierService(HttpClient http, string cachePath, Func<DateTimeOffset> clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        ArgumentNullException.ThrowIfNull(clock);

        _http = http;
        _cachePath = Path.GetFullPath(cachePath);
        _clock = clock;
        _cached = LoadCache(_cachePath);
    }

    /// <summary>The most recent good data: loaded from the cache file at construction, replaced by each successful refresh.</summary>
    public StationModifiers? Cached => _cached;

    /// <summary>
    /// Downloads fresh modifiers. Never throws: on any failure (network, non-success status, malformed
    /// body, a body with no usable rows, cancellation) it returns <see cref="Cached"/>, which may be null.
    /// </summary>
    public async Task<StationModifiers?> RefreshAsync(CancellationToken ct)
    {
        string body;
        StationModifiers modifiers;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, YieldsUri);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, null));

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return _cached;

            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            modifiers = StationModifiers.FromUexJson(body, _clock());
            if (modifiers.IsEmpty)
                return _cached; // A valid but empty response must not replace good data.
        }
        catch (Exception)
        {
            // Offline, timed out, cancelled, bad status or bad body: keep what we have.
            return _cached;
        }

        _cached = modifiers;
        TryWriteCache(body, modifiers.FetchedAt);
        return modifiers;
    }

    private static StationModifiers? LoadCache(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("fetchedAt", out var at)
                || at.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(at.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var fetchedAt)
                || !root.TryGetProperty("uex", out var uex))
            {
                return null;
            }

            var modifiers = StationModifiers.FromUexJson(uex.GetRawText(), fetchedAt);
            return modifiers.IsEmpty ? null : modifiers;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or InvalidDataException)
        {
            return null;
        }
    }

    private void TryWriteCache(string body, DateTimeOffset fetchedAt)
    {
        var dir = Path.GetDirectoryName(_cachePath)!;
        var temp = Path.Combine(dir, $"{Path.GetFileName(_cachePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(dir);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("fetchedAt", fetchedAt.ToString("O", CultureInfo.InvariantCulture));
                writer.WritePropertyName("uex");
                writer.WriteRawValue(body);
                writer.WriteEndObject();
            }
            File.Move(temp, _cachePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or ArgumentException)
        {
            // The in-memory data is still good; the cache is only a convenience for the next start.
            TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
