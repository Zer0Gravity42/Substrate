using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mining.App.ViewModels;

namespace Mining.App.Services;

/// <summary>
/// A blueprint's picture from the Star Citizen Wiki (starcitizen.tools). Found by a search for the blueprint's name, then the page's
/// main image. The picture is kept in the app's data folder, so each one is fetched once. Only the blueprint's own name is sent.
/// Nothing is committed to the repo, and a blueprint the wiki has no picture for is remembered so it is not asked for again.
/// </summary>
public sealed class BlueprintImages
{
    private const string Api = "https://starcitizen.tools/api.php";
    private const string UserAgent = "MiningOverlay";
    private static readonly HashSet<string> Extensions = [".png", ".jpg", ".jpeg", ".webp", ".gif"];

    private readonly HttpClient _http;
    private readonly string _folder;

    public BlueprintImages(string folder, HttpClient? http = null)
    {
        _folder = Path.GetFullPath(folder ?? throw new ArgumentNullException(nameof(folder)));
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        if (http is null) _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, null));
    }

    /// <summary>The picture's file on this machine, fetched now if needed; null when the wiki has none, or it cannot be reached.</summary>
    public async Task<string?> PathForAsync(string id, string name, CancellationToken ct = default)
    {
        var key = Sanitize(id);
        if (key.Length == 0 || string.IsNullOrWhiteSpace(name)) return null;
        if (Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, key + ".*").FirstOrDefault(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())) is { } kept)
            return kept;
        if (File.Exists(Path.Combine(_folder, key + ".none"))) return null;

        try
        {
            var titles = ParseSearchTitles(await _http.GetStringAsync(SearchUrl(name), ct));
            var title = PickTitle(name, titles);
            if (title is null) return Remember(key);

            var url = ParseImageUrl(await _http.GetStringAsync(ImageUrl(title), ct));
            if (url is null) return Remember(key);

            var ext = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
            if (!Extensions.Contains(ext)) ext = ".png";
            var bytes = await _http.GetByteArrayAsync(url, ct);
            Directory.CreateDirectory(_folder);
            var file = Path.Combine(_folder, key + ext);
            var temp = file + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes, ct);
            File.Move(temp, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or UriFormatException or UnauthorizedAccessException)
        {
            return null; // offline or the wiki is down: try again next time, and remember nothing
        }
    }

    private string? Remember(string key)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, key + ".none"), "");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public static string SearchUrl(string name) =>
        $"{Api}?action=query&list=search&srsearch={Uri.EscapeDataString(name)}&srlimit=10&format=json";

    public static string ImageUrl(string title) =>
        $"{Api}?action=query&titles={Uri.EscapeDataString(title)}&prop=pageimages&piprop=original&format=json";

    /// <summary>The page titles in a search response, in the order the wiki gives them.</summary>
    public static IReadOnlyList<string> ParseSearchTitles(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var titles = new List<string>();
        if (doc.RootElement.TryGetProperty("query", out var query) && query.TryGetProperty("search", out var results))
            foreach (var r in results.EnumerateArray())
                if (r.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title) titles.Add(title);
        return titles;
    }

    /// <summary>The main image's address in a page-image response, or null when the page has none.</summary>
    public static string? ParseImageUrl(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages)) return null;
        foreach (var page in pages.EnumerateObject())
            if (page.Value.TryGetProperty("original", out var original) && original.TryGetProperty("source", out var source)
                && source.GetString() is { Length: > 0 } url)
                return url;
        return null;
    }

    /// <summary>
    /// The wiki page for a blueprint name: the same title (ignoring case, spaces, dashes and accents), or a title with exactly one word
    /// more than the name when the name has at least three words ("Antium Arms Jet" finds "Antium Armor Arms Jet"). Shorter names must
    /// match exactly, so "Antium Arms" does not find "Antium Arms Jet". Null when no title fits.
    /// </summary>
    public static string? PickTitle(string name, IReadOnlyList<string> titles)
    {
        var key = Key(name);
        if (key.Length == 0) return null;
        foreach (var t in titles)
            if (Key(t) == key) return t;

        var words = Words(name);
        if (words.Count < 3) return null;
        foreach (var t in titles)
        {
            var titleWords = Words(t);
            if (titleWords.Count != words.Count + 1) continue;
            if (words.All(titleWords.Contains)) return t;
        }
        return null;
    }

    private static string Key(string text) => BlueprintsViewModel.SearchKey(text);

    /// <summary>The words of a title, lower case with accents dropped, in order.</summary>
    private static List<string> Words(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                plain.Append(char.ToLowerInvariant(c));
        return Regex.Split(plain.ToString(), "[^a-z0-9]+").Where(w => w.Length > 0).ToList();
    }

    private static string Sanitize(string id)
    {
        var chars = (id ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray();
        return new string(chars);
    }
}
