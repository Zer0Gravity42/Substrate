using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Mining.Core.Ores;

namespace Mining.Core.Pricing;

/// <summary>
/// Fetches UEX commodity prices and player-market listings and keeps the last good response of each
/// on disk. Each request is a plain GET with only a generic User-Agent; nothing user-specific is sent
/// or logged. Each cache file is <c>{"fetchedAt": "&lt;ISO 8601&gt;", "uex": &lt;UEX response&gt;}</c>,
/// written via a temp file. The two fetches are independent: a failed listings fetch never touches
/// the in-game prices, and the reverse.
/// </summary>
/// <remarks>
/// Both UEX 2.0 endpoints wrap their data as <c>{"status":"ok","http_code":200,"data":[...]}</c>:
/// checked against the live <c>marketplace_listings</c> response on 2026-12-03. The <c>commodities</c>
/// envelope is assumed to match (same API version); it was not re-fetched.
/// </remarks>
public sealed class PriceService
{
    public static readonly Uri CommoditiesUri = new("https://api.uexcorp.space/2.0/commodities");
    public static readonly Uri MarketplaceListingsUri = new("https://api.uexcorp.space/2.0/marketplace_listings");
    public static readonly Uri SellPricesUri = new("https://api.uexcorp.space/2.0/commodities_prices_all");

    /// <summary>The sell-point cache file name used when none is given: beside the price cache.</summary>
    public const string DefaultSellCacheName = "uex-sell-prices.json";

    /// <summary>The listings cache file name used when none is given: beside the price cache.</summary>
    public const string DefaultMarketCacheName = "uex-marketplace-listings.json";

    private const string UserAgent = "MiningOverlay";

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly string _marketCachePath;
    private readonly OreCatalog _catalog;
    private readonly Func<DateTimeOffset> _clock;
    private volatile PriceBook? _cached;
    private volatile MarketBook? _marketCached;
    private volatile SellBook? _sellCached;
    private int _sellRefreshing;
    private readonly string _sellCachePath;
    private int _refreshing;
    private int _marketRefreshing;

    public PriceService(HttpClient http, string cachePath, Func<DateTimeOffset> clock,
        string? marketCachePath = null, OreCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        ArgumentNullException.ThrowIfNull(clock);

        _http = http;
        _cachePath = Path.GetFullPath(cachePath);
        _marketCachePath = Path.GetFullPath(string.IsNullOrWhiteSpace(marketCachePath)
            ? Path.Combine(Path.GetDirectoryName(_cachePath)!, DefaultMarketCacheName)
            : marketCachePath);
        _catalog = catalog ?? OreCatalog.Default;
        _sellCachePath = Path.Combine(Path.GetDirectoryName(_cachePath)!, DefaultSellCacheName);
        _clock = clock;
        _cached = LoadCache(_cachePath, (json, at) => PriceBook.FromUexJson(json, at), b => b.IsEmpty);
        _marketCached = LoadCache(_marketCachePath, (json, at) => MarketBook.FromUexJson(json, _catalog, at), b => b.IsEmpty);
        _sellCached = LoadCache(_sellCachePath, (json, at) => SellBook.FromUexJson(json, _catalog, at), b => b.IsEmpty);
    }

    /// <summary>The most recent good book: loaded from the cache file at construction, replaced by each successful refresh.</summary>
    public PriceBook? Cached => _cached;

    /// <summary>The most recent good player-market listings, like <see cref="Cached"/>; null when there are none.</summary>
    public MarketBook? MarketCached => _marketCached;

    /// <summary>The most recent good sell points (where each ore sells), like <see cref="Cached"/>; null when there are none.</summary>
    public SellBook? SellCached => _sellCached;

    /// <summary>Downloads fresh sell points with the same failure rules as <see cref="RefreshAsync"/>.</summary>
    public async Task<SellBook?> RefreshSellAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _sellRefreshing, 1) == 1)
            return _sellCached;
        try
        {
            var fetched = await FetchAsync(SellPricesUri, (json, now) => SellBook.FromUexJson(json, _catalog, now), b => b.IsEmpty, ct)
                .ConfigureAwait(false);
            if (fetched is not { } result)
                return _sellCached;
            _sellCached = result.Book;
            TryWriteCache(_sellCachePath, result.Body, result.Book.FetchedAt);
            return result.Book;
        }
        finally
        {
            Volatile.Write(ref _sellRefreshing, 0);
        }
    }

    /// <summary>
    /// Downloads fresh prices. Never throws: on any failure (network, timeout, non-success status,
    /// malformed body, a body with no usable prices, cancellation) it returns <see cref="Cached"/>,
    /// which may be null. A call made while another refresh is running returns <see cref="Cached"/> at once.
    /// </summary>
    public async Task<PriceBook?> RefreshAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
            return _cached;
        try
        {
            var fetched = await FetchAsync(CommoditiesUri, (json, at) => PriceBook.FromUexJson(json, at), b => b.IsEmpty, ct)
                .ConfigureAwait(false);
            if (fetched is not { } result)
                return _cached;
            _cached = result.Book;
            TryWriteCache(_cachePath, result.Body, result.Book.FetchedAt);
            return result.Book;
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    /// <summary>
    /// Downloads fresh player-market listings, with the same failure rules as <see cref="RefreshAsync"/>:
    /// never throws, and a failed or empty fetch keeps <see cref="MarketCached"/>.
    /// </summary>
    public async Task<MarketBook?> RefreshMarketAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _marketRefreshing, 1) == 1)
            return _marketCached;
        try
        {
            var fetched = await FetchAsync(MarketplaceListingsUri,
                (json, now) => MarketBook.FromUexJson(json, _catalog, now), b => b.IsEmpty, ct)
                .ConfigureAwait(false);
            if (fetched is not { } result)
                return _marketCached;
            _marketCached = result.Book;
            TryWriteCache(_marketCachePath, result.Body, result.Book.FetchedAt ?? _clock());
            return result.Book;
        }
        finally
        {
            Volatile.Write(ref _marketRefreshing, 0);
        }
    }

    /// <summary>The parsed body, or null on any failure or when the parsed book is empty.</summary>
    /// <summary>Raised after each fetch from UEX with true when it gave usable data and false when it did not (not raised when cancelled).</summary>
    public event Action<bool>? Fetched;

    private async Task<(T Book, string Body)?> FetchAsync<T>(Uri uri, Func<string, DateTimeOffset, T> parse,
        Func<T, bool> isEmpty, CancellationToken ct) where T : class
    {
        var result = await FetchCoreAsync(uri, parse, isEmpty, ct).ConfigureAwait(false);
        if (!ct.IsCancellationRequested) Fetched?.Invoke(result is not null);
        return result;
    }

    private async Task<(T Book, string Body)?> FetchCoreAsync<T>(Uri uri, Func<string, DateTimeOffset, T> parse,
        Func<T, bool> isEmpty, CancellationToken ct) where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, null));

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var book = parse(body, _clock());
            // A valid but empty response must not replace good data.
            return isEmpty(book) ? null : (book, body);
        }
        catch (OperationCanceledException)
        {
            // Both the caller's token (shutdown) and the HttpClient timeout land here. The contract is
            // "never throws, keep what we have", so neither is rethrown; nothing is written either.
            return null;
        }
        catch (Exception)
        {
            // Offline, bad body, a client disposed on shutdown, anything else: keep what we have.
            // Deliberately broad: this runs on the app's refresh timer and must never throw.
            return null;
        }
    }

    private static T? LoadCache<T>(string path, Func<string, DateTimeOffset, T> parse, Func<T, bool> isEmpty) where T : class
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

            var book = parse(uex.GetRawText(), fetchedAt);
            return isEmpty(book) ? null : book; // valid JSON with nothing usable is no cache
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            return null;
        }
    }

    private static void TryWriteCache(string cachePath, string body, DateTimeOffset fetchedAt)
    {
        var dir = Path.GetDirectoryName(cachePath)!;
        var temp = Path.Combine(dir, $"{Path.GetFileName(cachePath)}.{Guid.NewGuid():N}.tmp");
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
            File.Move(temp, cachePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or ArgumentException)
        {
            // The in-memory book is still good; the cache is only a convenience for the next start.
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
