using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Mining.Core.Updates;

namespace Mining.Core.Tests;

public sealed class SemVersionTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("V10.0.7", "10.0.7")]
    [InlineData("1.0.0+3c2e3d3", "1.0.0")]
    [InlineData("1.0.0+3c2e3d3a1b2c.dirty", "1.0.0")]
    [InlineData("v2.0.0-beta.1", "2.0.0-beta.1")]
    [InlineData("2.0.0-rc.1+build.5", "2.0.0-rc.1")]
    public void Parses_tags_and_informational_versions(string text, string expected) =>
        Assert.Equal(expected, SemVersion.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-beta..1")]
    [InlineData("1.2.3-01")]
    [InlineData("1.2.3+")]
    [InlineData("release-1")]
    [InlineData("vv1.2.3")]
    [InlineData("1.2.x")]
    public void Refuses_what_is_not_semver(string? text) => Assert.Null(SemVersion.Parse(text));

    [Theory]
    // SemVer 2.0's own precedence example, in order.
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-alpha.beta", "1.0.0-beta")]
    [InlineData("1.0.0-beta", "1.0.0-beta.2")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11")]
    [InlineData("1.0.0-beta.11", "1.0.0-rc.1")]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    [InlineData("1.0.0", "1.0.1")]
    [InlineData("1.0.9", "1.1.0")]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("1.10.0", "2.0.0")]
    public void Orders_by_semver_precedence(string lower, string higher)
    {
        var a = SemVersion.Parse(lower)!;
        var b = SemVersion.Parse(higher)!;
        Assert.True(a < b);
        Assert.True(b > a);
        Assert.Equal(-1, a.CompareTo(b));
        Assert.Equal(1, b.CompareTo(a));
    }

    [Fact]
    public void Build_metadata_does_not_count()
    {
        Assert.Equal(SemVersion.Parse("1.2.3+aaa"), SemVersion.Parse("v1.2.3+bbb"));
        Assert.Equal(0, SemVersion.Parse("1.2.3")!.CompareTo(SemVersion.Parse("1.2.3+abc")));
    }

    [Fact]
    public void Prerelease_flag() =>
        Assert.True(SemVersion.Parse("1.0.0-beta")!.IsPrerelease && !SemVersion.Parse("1.0.0")!.IsPrerelease);
}

public sealed class UpdateDecisionTests
{
    internal static ReleaseInfo Release(string tag, bool prerelease = false, bool draft = false, bool assets = true, string notes = "") =>
        new(tag, tag, notes, prerelease, draft, assets
            ? [Asset($"MiningOverlay-{tag.TrimStart('v')}-win-x64.zip"), Asset("checksums.txt")]
            : []);

    internal static ReleaseAsset Asset(string name, long size = 0) => new(name, $"https://example.test/dl/{name}", size);

    [Fact]
    public void Offers_the_newest_newer_release()
    {
        var d = UpdateDecider.Decide([Release("v1.0.0"), Release("v1.2.0"), Release("v1.1.0")], "1.0.0+abc", includePrereleases: false);
        Assert.Equal(UpdateOutcome.Available, d.Outcome);
        Assert.Equal("1.2.0", d.Latest?.ToString());
        Assert.Equal("1.0.0", d.Current?.ToString());
        Assert.Equal("MiningOverlay-1.2.0-win-x64.zip", d.Zip?.Name);
        Assert.Equal("checksums.txt", d.Checksums?.Name);
    }

    [Theory]
    [InlineData("1.2.0+abc")]
    [InlineData("1.3.0")]
    public void Up_to_date_when_nothing_is_newer(string running)
    {
        var d = UpdateDecider.Decide([Release("v1.2.0"), Release("v1.1.0")], running, includePrereleases: false);
        Assert.Equal(UpdateOutcome.UpToDate, d.Outcome);
        Assert.Null(d.Zip);
    }

    [Fact]
    public void Up_to_date_when_there_are_no_releases() =>
        Assert.Equal(UpdateOutcome.UpToDate, UpdateDecider.Decide([], "1.0.0", false).Outcome);

    [Fact]
    public void Skips_drafts_and_tags_that_are_not_semver()
    {
        var d = UpdateDecider.Decide([Release("v9.0.0", draft: true), Release("nightly"), Release("v2"), Release("v1.1.0")], "1.0.0", false);
        Assert.Equal("1.1.0", d.Latest?.ToString());
    }

    [Theory]
    [InlineData(false, "1.1.0")]
    [InlineData(true, "1.2.0-beta.1")]
    public void Prereleases_only_when_opted_in(bool include, string expected)
    {
        var d = UpdateDecider.Decide([Release("v1.1.0"), Release("v1.2.0-beta.1", prerelease: true)], "1.0.0", include);
        Assert.Equal(expected, d.Latest?.ToString());
    }

    [Fact]
    public void A_dash_tag_counts_as_a_prerelease_even_without_the_github_flag()
    {
        var d = UpdateDecider.Decide([Release("v1.2.0-rc.1", prerelease: false)], "1.0.0", includePrereleases: false);
        Assert.Equal(UpdateOutcome.UpToDate, d.Outcome);
    }

    [Fact]
    public void The_github_prerelease_flag_counts_even_on_a_plain_tag()
    {
        var d = UpdateDecider.Decide([Release("v1.2.0", prerelease: true)], "1.0.0", includePrereleases: false);
        Assert.Equal(UpdateOutcome.UpToDate, d.Outcome);
    }

    [Fact]
    public void A_newer_release_without_assets_falls_back_to_an_older_newer_one()
    {
        var d = UpdateDecider.Decide([Release("v1.3.0", assets: false), Release("v1.2.0")], "1.0.0", false);
        Assert.Equal(UpdateOutcome.Available, d.Outcome);
        Assert.Equal("1.2.0", d.Latest?.ToString());
    }

    [Fact]
    public void No_package_when_no_newer_release_has_both_assets()
    {
        var onlyZip = new ReleaseInfo("v1.3.0", "", "", false, false, [Asset("MiningOverlay-1.3.0-win-x64.zip")]);
        var d = UpdateDecider.Decide([onlyZip, Release("v1.0.0")], "1.0.0", false);
        Assert.Equal(UpdateOutcome.NoPackage, d.Outcome);
        Assert.Equal("1.3.0", d.Latest?.ToString());
        Assert.Contains("checksums.txt", d.Message);
    }

    [Fact]
    public void Unknown_running_version_fails_plainly()
    {
        var d = UpdateDecider.Decide([Release("v1.3.0")], "dev", false);
        Assert.Equal(UpdateOutcome.Failed, d.Outcome);
        Assert.Contains("dev", d.Message);
    }

    [Fact]
    public void Release_running_ahead_of_its_prerelease_is_up_to_date() =>
        Assert.Equal(UpdateOutcome.UpToDate, UpdateDecider.Decide([Release("v1.2.0-beta.3", prerelease: true)], "1.2.0", true).Outcome);

    [Fact]
    public void Zip_choice_prefers_the_substrate_name()
    {
        var r = new ReleaseInfo("v1.5.0", "", "", false, false,
            [Asset("source.zip"), Asset("Other-win-x64.zip"), Asset("Substrate-1.5.0-win-x64.zip"), Asset("checksums.txt")]);
        Assert.Equal("Substrate-1.5.0-win-x64.zip", UpdatePackage.PickZip(r)?.Name);
        Assert.Equal("Substrate-1.5.0-win-x64.zip", UpdatePackage.ZipName(SemVersion.Parse("1.5.0")!));
    }

    [Fact]
    public void Zip_choice_prefers_the_conventional_name()
    {
        var r = new ReleaseInfo("v1.2.0", "", "", false, false,
            [Asset("source.zip"), Asset("Other-win-x64.zip"), Asset("MiningOverlay-1.2.0-win-x64.zip"), Asset("checksums.txt")]);
        Assert.Equal("MiningOverlay-1.2.0-win-x64.zip", UpdatePackage.PickZip(r)?.Name);
    }

    [Fact]
    public void Zip_choice_takes_the_only_win_x64_zip_or_the_only_zip()
    {
        Assert.Equal("Renamed-win-x64.zip",
            UpdatePackage.PickZip(new ReleaseInfo("v1.2.0", "", "", false, false, [Asset("notes.zip"), Asset("Renamed-win-x64.zip")]))?.Name);
        Assert.Equal("app.zip", UpdatePackage.PickZip(new ReleaseInfo("v1.2.0", "", "", false, false, [Asset("app.zip"), Asset("checksums.txt")]))?.Name);
    }

    [Fact]
    public void Zip_choice_refuses_to_guess_between_several()
    {
        var r = new ReleaseInfo("v1.2.0", "", "", false, false, [Asset("a-win-x64.zip"), Asset("b-win-x64.zip")]);
        Assert.Null(UpdatePackage.PickZip(r));
    }

    [Fact]
    public void Short_notes_drop_headings_and_markup_and_cut_long_text()
    {
        var notes = "## What's new\r\n\r\n- **Faster** panel reads\n- Fixed `Gatac` tags\n* New sounds\n- Four\n- Five";
        Assert.Equal("Faster panel reads\nFixed Gatac tags\nNew sounds\nFour …", UpdateDecider.ShortNotes(notes));
        Assert.Equal("", UpdateDecider.ShortNotes(null));
        Assert.EndsWith(" …", UpdateDecider.ShortNotes(new string('x', 500)));
    }
}

public sealed class UpdateSourceTests
{
    [Fact]
    public void Placeholder_is_not_configured()
    {
        Assert.False(UpdateSource.FromText(UpdateSource.Placeholder).IsConfigured);
        Assert.False(UpdateSource.FromText("").IsConfigured);
        Assert.False(UpdateSource.FromText("just-a-name").IsConfigured);
        Assert.False(UpdateSource.FromText("a/b/c").IsConfigured);
        Assert.False(UpdateSource.FromText("bad name/repo").IsConfigured);
    }

    [Fact]
    public void A_real_repository_is_configured()
    {
        var s = UpdateSource.FromText("someone/mining-overlay");
        Assert.True(s.IsConfigured);
        Assert.Equal("https://api.github.com/repos/someone/mining-overlay/releases?per_page=30", s.ReleasesApi.ToString());
    }

    [Fact]
    public async Task Checker_makes_no_request_while_not_configured()
    {
        var feed = new FakeFeed([UpdateDecisionTests.Release("v9.0.0")]);
        var d = await new UpdateChecker(feed, UpdateSource.FromText(UpdateSource.Placeholder)).CheckAsync("1.0.0", false);
        Assert.Equal(UpdateOutcome.NotConfigured, d.Outcome);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task Checker_turns_failures_into_a_plain_message()
    {
        var feed = new FakeFeed([]) { Throw = new HttpRequestException("dns") };
        var d = await new UpdateChecker(feed, UpdateSource.FromText("a/b")).CheckAsync("1.0.0", false);
        Assert.Equal(UpdateOutcome.Failed, d.Outcome);
        Assert.Contains("no connection", d.Message);
    }

    [Fact]
    public async Task Checker_decides_from_the_feed()
    {
        var feed = new FakeFeed([UpdateDecisionTests.Release("v1.1.0")]);
        var d = await new UpdateChecker(feed, UpdateSource.FromText("a/b")).CheckAsync("1.0.0+abc", false);
        Assert.Equal(UpdateOutcome.Available, d.Outcome);
        Assert.Equal(1, feed.Calls);
    }

    internal sealed class FakeFeed(IReadOnlyList<ReleaseInfo> releases) : IReleaseFeed
    {
        public int Calls { get; private set; }
        public Exception? Throw { get; init; }

        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(UpdateSource source, CancellationToken cancel)
        {
            Calls++;
            return Throw is null ? Task.FromResult(releases) : Task.FromException<IReadOnlyList<ReleaseInfo>>(Throw);
        }
    }
}

public sealed class GitHubReleaseFeedTests
{
    private const string Json = """
        [
          { "tag_name": "v1.2.0", "name": "1.2.0", "body": "Notes", "prerelease": false, "draft": false,
            "html_url": "https://github.com/a/b/releases/tag/v1.2.0",
            "assets": [ { "name": "MiningOverlay-1.2.0-win-x64.zip", "size": 1234, "browser_download_url": "https://example.test/z" },
                        { "name": "checksums.txt", "size": 99, "browser_download_url": "https://example.test/c" } ] },
          { "tag_name": "v1.3.0-beta.1", "prerelease": true, "draft": false, "body": null, "assets": [] },
          "not an object"
        ]
        """;

    [Fact]
    public void Parses_the_github_release_list()
    {
        var list = GitHubReleaseJson.Parse(Json);
        Assert.Equal(2, list.Count);
        Assert.Equal("v1.2.0", list[0].Tag);
        Assert.Equal(1234, list[0].Assets[0].Size);
        Assert.Equal("https://example.test/c", list[0].Assets[1].DownloadUrl);
        Assert.True(list[1].Prerelease);
        Assert.Equal("", list[1].Notes);
    }

    [Fact]
    public void Refuses_a_non_array() => Assert.Throws<FormatException>(() => GitHubReleaseJson.Parse("{\"message\":\"x\"}"));

    [Fact]
    public async Task Asks_the_releases_api_with_a_user_agent()
    {
        var handler = new FakeHttp(_ => FakeHttp.Text(Json));
        var list = await new GitHubReleaseFeed(new HttpClient(handler)).GetReleasesAsync(UpdateSource.FromText("a/b"), default);
        Assert.Equal(2, list.Count);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/repos/a/b/releases?per_page=30", request.RequestUri!.ToString());
        Assert.Contains("MiningOverlay-Updater", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Not_found_is_a_plain_update_error()
    {
        var handler = new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            new GitHubReleaseFeed(new HttpClient(handler)).GetReleasesAsync(UpdateSource.FromText("a/b"), default));
        Assert.Contains("public", ex.Message);
    }
}

public sealed class ChecksumTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"; // sha256("test")

    [Fact]
    public void Parses_sha256sum_lines()
    {
        var map = Checksums.Parse($"# made by Package-Release.ps1\r\n{Hash.ToUpperInvariant()}  app.zip\n{Hash} *other.zip\n\nnonsense line\n{Hash[..10]}  short.zip");
        Assert.Equal(2, map.Count);
        Assert.Equal(Hash, map["APP.zip"]);
        Assert.Equal(Hash, map["other.zip"]);
    }

    [Fact]
    public void Conflicting_lines_are_refused() =>
        Assert.Throws<UpdateException>(() => Checksums.Parse($"{Hash}  a.zip\n{new string('0', 64)}  a.zip"));

    [Fact]
    public void Hashes_like_sha256sum() =>
        Assert.Equal(Hash, Checksums.Sha256Hex(new MemoryStream(Encoding.ASCII.GetBytes("test"))));

    [Fact]
    public void Verify_accepts_a_match_and_refuses_a_mismatch_or_a_missing_line()
    {
        var file = Path.Combine(TestDir.Make(), "a.zip");
        File.WriteAllText(file, "test");
        Checksums.Verify(file, "a.zip", $"{Hash}  a.zip");

        var bad = Assert.Throws<UpdateException>(() => Checksums.Verify(file, "a.zip", $"{new string('0', 64)}  a.zip"));
        Assert.Contains("does not match", bad.Message);
        var missing = Assert.Throws<UpdateException>(() => Checksums.Verify(file, "a.zip", $"{Hash}  b.zip"));
        Assert.Contains("no line", missing.Message);
    }
}

public sealed class UpdateDownloaderTests
{
    [Fact]
    public async Task Downloads_verifies_and_unpacks()
    {
        var (zip, sums) = Package();
        var work = TestDir.Make();
        var staged = await new UpdateDownloader(new HttpClient(Serve(zip, sums))).DownloadAndStageAsync(Decision(zip.Length), work);
        Assert.True(File.Exists(Path.Combine(staged, "Mining.App.exe")));
        Assert.Equal("new models", File.ReadAllText(Path.Combine(staged, "models", "glyphnet.bin")));
        Assert.False(Directory.Exists(Path.Combine(work, "download")), "the zip is not kept");
    }

    [Fact]
    public async Task A_checksum_mismatch_installs_nothing()
    {
        var (zip, _) = Package();
        var wrong = Encoding.ASCII.GetBytes($"{new string('a', 64)}  {ZipName}\n");
        var work = TestDir.Make();
        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(Serve(zip, wrong))).DownloadAndStageAsync(Decision(zip.Length), work));
        Assert.Contains("does not match", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(work, "staged")));
    }

    [Fact]
    public async Task A_tampered_zip_installs_nothing()
    {
        var (zip, sums) = Package();
        zip[^10] ^= 0xFF;
        var work = TestDir.Make();
        await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(Serve(zip, sums))).DownloadAndStageAsync(Decision(zip.Length), work));
        Assert.False(Directory.Exists(Path.Combine(work, "staged")));
    }

    [Fact]
    public async Task A_short_download_installs_nothing()
    {
        var (zip, sums) = Package();
        var work = TestDir.Make();
        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(Serve(zip, sums))).DownloadAndStageAsync(Decision(zip.Length + 5), work));
        Assert.Contains("incomplete", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(work, "staged")));
    }

    [Fact]
    public async Task A_zip_without_the_app_installs_nothing()
    {
        var (zip, sums) = Package(withExe: false);
        var work = TestDir.Make();
        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(Serve(zip, sums))).DownloadAndStageAsync(Decision(zip.Length), work));
        Assert.Contains("Mining.App.exe", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(work, "staged")));
    }

    [Fact]
    public async Task A_server_error_is_a_plain_failure()
    {
        var work = TestDir.Make();
        var ex = await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))))
                .DownloadAndStageAsync(Decision(10), work));
        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async Task Only_an_available_update_downloads() =>
        await Assert.ThrowsAsync<UpdateException>(() =>
            new UpdateDownloader(new HttpClient(new FakeHttp(_ => throw new InvalidOperationException("no request expected"))))
                .DownloadAndStageAsync(new UpdateDecision(UpdateOutcome.UpToDate, ""), TestDir.Make()));

    private const string ZipName = "MiningOverlay-1.2.0-win-x64.zip";

    internal static UpdateDecision Decision(long zipSize) =>
        new(UpdateOutcome.Available, "", SemVersion.Parse("1.0.0"),
            new ReleaseInfo("v1.2.0", "", "", false, false, []),
            new ReleaseAsset(ZipName, "https://example.test/zip", zipSize),
            new ReleaseAsset("checksums.txt", "https://example.test/sums", 0));

    internal static (byte[] Zip, byte[] Sums) Package(bool withExe = true)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (withExe)
                Write(archive, "Mining.App.exe", "new app");
            Write(archive, "models/glyphnet.bin", "new models");
        }
        var zip = buffer.ToArray();
        var sums = Encoding.ASCII.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(zip))}  {ZipName}\n");
        return (zip, sums);
    }

    private static void Write(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    private static FakeHttp Serve(byte[] zip, byte[] sums) => new(request => request.RequestUri!.AbsolutePath switch
    {
        "/zip" => FakeHttp.Bytes(zip),
        "/sums" => FakeHttp.Bytes(sums),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    });
}

/// <summary>An HttpMessageHandler that answers from a function: no network in tests.</summary>
internal sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(answer(request));
    }

    public static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    public static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
}

internal static class TestDir
{
    public static string Make()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mining-update-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
