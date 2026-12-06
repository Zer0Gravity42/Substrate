using System.Text.Json;

namespace Mining.Core.Updates;

/// <summary>
/// Where updates come from: one GitHub repository, <c>owner/name</c>. Set <see cref="Repository"/> once the
/// public repository exists (see docs/RELEASING.md); until then the placeholder keeps update checks off.
/// </summary>
public sealed record UpdateSource(string Owner, string Name)
{
    /// <summary>
    /// The repository whose GitHub Releases carry the app's updates. <b>Placeholder:</b> replace
    /// <c>OWNER/REPO</c> with the real <c>owner/name</c> (for example <c>someone/mining-overlay</c>).
    /// </summary>
    public const string Repository = "Zer0Gravity42/Substrate";

    public const string Placeholder = "OWNER/REPO";

    public static UpdateSource Default { get; } = FromText(Repository);

    /// <summary>False while the repository is still the placeholder or not a valid <c>owner/name</c>.</summary>
    public bool IsConfigured =>
        !string.Equals($"{Owner}/{Name}", Placeholder, StringComparison.OrdinalIgnoreCase) && Valid(Owner) && Valid(Name);

    /// <summary>The releases list, newest first (this list includes prereleases, which /releases/latest leaves out).</summary>
    public Uri ReleasesApi => new($"https://api.github.com/repos/{Owner}/{Name}/releases?per_page=30");

    public string ReleasesPage => $"https://github.com/{Owner}/{Name}/releases";

    public static UpdateSource FromText(string? text)
    {
        var parts = (text ?? "").Trim().Split('/');
        return parts.Length == 2 ? new UpdateSource(parts[0], parts[1]) : new UpdateSource("", "");
    }

    private static bool Valid(string part) =>
        part.Length > 0 && part.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.') && part is not "." and not "..";

    public override string ToString() => $"{Owner}/{Name}";
}

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size);

public sealed record ReleaseInfo(string Tag, string Title, string Notes, bool Prerelease, bool Draft, IReadOnlyList<ReleaseAsset> Assets, string PageUrl = "")
{
    public SemVersion? Version => SemVersion.Parse(Tag);
}

/// <summary>Reads the GitHub REST answer for <c>GET /repos/{owner}/{repo}/releases</c>.</summary>
public static class GitHubReleaseJson
{
    public static IReadOnlyList<ReleaseInfo> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new FormatException("The release list is not a JSON array.");
        var list = new List<ReleaseInfo>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object)
                continue;
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in a.EnumerateArray())
                {
                    var name = Text(asset, "name");
                    var url = Text(asset, "browser_download_url");
                    if (name.Length > 0 && url.Length > 0)
                        assets.Add(new ReleaseAsset(name, url, asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var n) ? n : 0));
                }
            }
            list.Add(new ReleaseInfo(Text(r, "tag_name"), Text(r, "name"), Text(r, "body"),
                Flag(r, "prerelease"), Flag(r, "draft"), assets, Text(r, "html_url")));
        }
        return list;
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>The release list, from GitHub or (in tests) a fake.</summary>
public interface IReleaseFeed
{
    Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(UpdateSource source, CancellationToken cancel);
}

/// <summary>The public GitHub REST API, no token (60 requests an hour per IP is plenty for a check at start).</summary>
public sealed class GitHubReleaseFeed(HttpClient http) : IReleaseFeed
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(UpdateSource source, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, source.ReleasesApi);
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        UpdateHttp.AddUserAgent(request);
        using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new UpdateException($"No releases found at {source} (is the repository public?).");
        if (!response.IsSuccessStatusCode)
            throw new UpdateException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return GitHubReleaseJson.Parse(json);
    }
}

internal static class UpdateHttp
{
    /// <summary>GitHub requires a User-Agent; a generic client name, nothing about the user.</summary>
    public static void AddUserAgent(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("User-Agent", "MiningOverlay-Updater");
}

/// <summary>A failure with a plain message for the app window.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);
