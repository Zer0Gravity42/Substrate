using System.Net;
using System.Net.Http;
using System.Text;
using Mining.App.Services;

namespace Mining.App.Tests;

public class BlueprintImagesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bp-images-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>A fake wiki: search returns the given titles, the page-image call returns an image address, and the file download returns bytes.</summary>
    private sealed class FakeWiki(IReadOnlyDictionary<string, string> searchTitles, string? imageUrl) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var url = request.RequestUri!.ToString();
            if (url.Contains("list=search", StringComparison.Ordinal))
            {
                var name = Uri.UnescapeDataString(url.Split("srsearch=")[1].Split('&')[0]);
                var titles = searchTitles.TryGetValue(name, out var t) ? t : "";
                var items = string.Join(",", titles.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => $"{{\"title\":\"{x}\"}}"));
                return Json("{\"query\":{\"search\":[" + items + "]}}");
            }
            if (url.Contains("prop=pageimages", StringComparison.Ordinal))
                return Json(imageUrl is null ? "{\"query\":{\"pages\":{\"1\":{}}}}" : "{\"query\":{\"pages\":{\"1\":{\"original\":{\"source\":\"" + imageUrl + "\"}}}}}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) });
        }

        private static Task<HttpResponseMessage> Json(string body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    [Fact]
    public void An_exact_title_is_the_page()
    {
        Assert.Equal("Aves Arms", BlueprintImages.PickTitle("Aves Arms", ["Aves Arms Woodland", "Aves Arms"]));
    }

    [Fact]
    public void Three_word_names_match_a_title_with_one_extra_word_so_Antium_Arms_Jet_finds_its_wiki_page()
    {
        Assert.Equal("Antium Armor Arms Jet", BlueprintImages.PickTitle("Antium Arms Jet", ["Antium Armor Arms Jet", "Antium Armor Arms Jet Camo"]));
    }

    [Fact]
    public void A_two_word_name_does_not_take_a_longer_page_so_Antium_Arms_gets_no_picture()
    {
        Assert.Null(BlueprintImages.PickTitle("Antium Arms", ["Antium Arms Jet", "Antium Armor Arms"]));
    }

    [Fact]
    public void Dashes_spaces_and_accents_are_ignored_when_matching()
    {
        Assert.Equal("FR-66", BlueprintImages.PickTitle("fr66", ["FR-66"]));
        Assert.Equal("Hyūn Helmet", BlueprintImages.PickTitle("Hyun Helmet", ["Hyūn Helmet"]));
    }

    [Fact]
    public void Titles_that_do_not_fit_give_nothing()
    {
        Assert.Null(BlueprintImages.PickTitle("Frost-Star SL", ["Permafrost Pistol"]));
    }

    [Fact]
    public void The_search_and_page_image_responses_are_read()
    {
        const string search = "{\"query\":{\"search\":[{\"title\":\"A\"},{\"title\":\"B\"}]}}";
        Assert.Equal(["A", "B"], BlueprintImages.ParseSearchTitles(search));
        Assert.Equal("https://x/a.png", BlueprintImages.ParseImageUrl("{\"query\":{\"pages\":{\"5\":{\"original\":{\"source\":\"https://x/a.png\"}}}}}"));
        Assert.Null(BlueprintImages.ParseImageUrl("{\"query\":{\"pages\":{\"-1\":{\"missing\":\"\"}}}}"));
    }

    [Fact]
    public async Task A_picture_is_fetched_once_then_read_from_the_folder()
    {
        var wiki = new FakeWiki(new Dictionary<string, string> { ["Antium Arms Jet"] = "Antium Armor Arms Jet" }, "https://img.example/antium_arms_jet.png");
        var images = new BlueprintImages(_dir, new HttpClient(wiki));

        var first = await images.PathForAsync("bp-1", "Antium Arms Jet");
        Assert.NotNull(first);
        Assert.True(File.Exists(first));
        var callsAfterFirst = wiki.Calls;

        var second = await images.PathForAsync("bp-1", "Antium Arms Jet");
        Assert.Equal(first, second);
        Assert.Equal(callsAfterFirst, wiki.Calls); // no network the second time
    }

    [Fact]
    public async Task A_blueprint_with_no_wiki_picture_is_remembered_and_not_asked_again()
    {
        var wiki = new FakeWiki(new Dictionary<string, string>(), null);
        var images = new BlueprintImages(_dir, new HttpClient(wiki));

        Assert.Null(await images.PathForAsync("bp-2", "Nothing Here"));
        var calls = wiki.Calls;
        Assert.Null(await images.PathForAsync("bp-2", "Nothing Here"));
        Assert.Equal(calls, wiki.Calls);
    }

    [Fact]
    public async Task Being_offline_gives_nothing_and_remembers_nothing()
    {
        var offline = new HttpClient(new FailingHandler());
        var images = new BlueprintImages(_dir, offline);
        Assert.Null(await images.PathForAsync("bp-3", "Aves Arms"));
        Assert.False(File.Exists(Path.Combine(_dir, "bp-3.none")));
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("offline");
    }
}
