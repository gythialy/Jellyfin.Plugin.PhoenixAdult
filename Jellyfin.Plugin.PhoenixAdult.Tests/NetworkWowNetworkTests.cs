using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline WowNetwork regressions for the theme's path search, scene parsing and image lists.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkWowNetworkTests
{
    private const string SearchUrl = "https://www.wowgirlsblog.com/search/Tatum%20Toys%20For%20All/";
    private const string SearchPage2Url = "https://www.wowgirlsblog.com/search/another/page/2/";
    private const string SceneUrl = "https://www.wowgirlsblog.com/die-another-day-4-2/";
    private const string UploadDateSceneUrl = "https://www.wowgirlsblog.com/upload-date-entry/";
    private const string FallbackCover = "https://www.wowgirlsblog.com/wp-content/uploads/2026/06/entry-one.jpg";

    [Fact]
    public async Task Search_UsesPathSearchAndFollowsPaginationOnce()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SearchUrl] = Html(LoadFixture("NetworkWowNetwork.search.html")),
            [SearchPage2Url] = Html(LoadFixture("NetworkWowNetwork.search.page2.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var results = await provider.Search(new[] { 123, 0 }, "Liz Ocean And Tiffany Tatum Toys For All", null, CancellationToken.None);

        Assert.Equal(new[] { SearchUrl, SearchPage2Url }, handler.Requests);
        Assert.Equal(3, results.Count);
        Assert.Equal("Die Another Day 4 [WowGirls]", results[0].Name);
        Assert.Equal("https://www.wowgirlsblog.com/wp-content/uploads/2026/06/entry-one.jpg", results[0].ImageUrl);
        Assert.Equal("Gallery Entry [WowGirls]", results[1].Name);
        Assert.Equal("https://www.wowgirlsblog.com/wp-content/uploads/2026/06/entry-two.jpg", results[1].ImageUrl);
        Assert.Equal("Second Page Entry [WowGirls]", results[2].Name);

        var sceneIds = results[0].ProviderIds[global::PhoenixAdult.Plugin.Instance.Name].Split('|');
        Assert.Equal("https://www.wowgirlsblog.com/die-another-day-4-2/", Helper.Decode(sceneIds[0]));
        Assert.Equal(results[0].ImageUrl, Helper.Decode(sceneIds[1]));
    }

    [Fact]
    public async Task Search_UnreachablePage_ReturnsNoResults()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var results = await provider.Search(new[] { 123, 0 }, "Liz Ocean And Tiffany Tatum Toys For All", null, CancellationToken.None);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Update_ParsesTitleDateCastAndGenres()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SceneUrl] = Html(LoadFixture("NetworkWowNetwork.detail.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var result = await provider.Update(new[] { 123, 0 }, new[] { Helper.Encode(SceneUrl) }, CancellationToken.None);

        Assert.Equal("Die Another Day 4", result.Item.Name);
        Assert.Equal(new DateTime(2026, 5, 30), result.Item.PremiereDate.GetValueOrDefault().Date);
        Assert.Equal(2026, result.Item.ProductionYear);
        Assert.Equal(new[] { "Evelin Elle", "Kiara Night" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Lesbian", "4K" }, result.Item.Genres);
        Assert.Equal(new[] { "WowNetwork", "WowGirls" }, result.Item.Studios);
        Assert.Equal(SceneUrl, result.Item.ExternalId);
    }

    [Fact]
    public async Task Update_FallsBackToUploadDateMeta()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [UploadDateSceneUrl] = Html(LoadFixture("NetworkWowNetwork.detail.uploaddate.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var result = await provider.Update(new[] { 123, 0 }, new[] { Helper.Encode(UploadDateSceneUrl) }, CancellationToken.None);

        Assert.Equal("Upload Date Entry", result.Item.Name);
        Assert.Equal(new DateTime(2026, 7, 4), result.Item.PremiereDate.GetValueOrDefault().Date);
        Assert.Empty(result.People);
    }

    [Fact]
    public async Task Update_UnreachableScene_KeepsEmptyMetadata()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var result = await provider.Update(new[] { 123, 0 }, new[] { Helper.Encode(SceneUrl) }, CancellationToken.None);

        Assert.Null(result.Item.Name);
        Assert.Null(result.Item.PremiereDate);
    }

    [Fact]
    public async Task GetImages_GalleryLinksBecomePrimaryAndBackdrops()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SceneUrl] = Html(LoadFixture("NetworkWowNetwork.detail.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var images = (await provider.GetImages(new[] { 123, 0 }, new[] { Helper.Encode(SceneUrl) }, null, CancellationToken.None)).ToList();

        Assert.Equal(
            "https://www.wowgirlsblog.com/wp-content/gallery/2026/die-another-day-4/001.jpg",
            images.Single(image => image.Type == ImageType.Primary).Url);
        Assert.Equal(
            new[]
            {
                "https://www.wowgirlsblog.com/wp-content/gallery/2026/die-another-day-4/001.jpg",
                "https://www.wowgirlsblog.com/wp-content/gallery/2026/die-another-day-4/002.jpg",
            },
            images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url));
    }

    [Fact]
    public async Task GetImages_MoviePost_FallsBackToSplashImage()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [UploadDateSceneUrl] = Html(LoadFixture("NetworkWowNetwork.detail.uploaddate.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();

        var images = (await provider.GetImages(new[] { 123, 0 }, new[] { Helper.Encode(UploadDateSceneUrl) }, null, CancellationToken.None)).ToList();

        Assert.All(images, image => Assert.Equal("https://www.wowgirlsblog.com/wp-content/uploads/2026/07/upload-date-entry.jpg", image.Url));
        Assert.Contains(images, image => image.Type == ImageType.Primary);
        Assert.Contains(images, image => image.Type == ImageType.Backdrop);
    }

    [Fact]
    public async Task GetImages_UnreachableScene_UsesSearchCover()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkWowNetwork();
        var sceneId = $"{Helper.Encode(SceneUrl)}|{Helper.Encode(FallbackCover)}";

        var images = (await provider.GetImages(new[] { 123, 0 }, new[] { sceneId }, null, CancellationToken.None)).ToList();

        var image = Assert.Single(images);
        Assert.Equal(FallbackCover, image.Url);
        Assert.Equal(ImageType.Primary, image.Type);
    }

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(NetworkWowNetworkTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static FixtureResponse Html(string body) => new(HttpStatusCode.OK, body, "text/html");

    private sealed record FixtureResponse(HttpStatusCode Status, string Body, string ContentType);

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, FixtureResponse> fixtures;

        public FixtureHandler(Dictionary<string, FixtureResponse> fixtures)
        {
            this.fixtures = fixtures;
        }

        public List<string> Requests { get; } = new List<string>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            var fixture = fixtures.TryGetValue(url, out var expected)
                ? expected
                : new FixtureResponse(HttpStatusCode.NotFound, string.Empty, "text/plain");
            var response = new HttpResponseMessage(fixture.Status)
            {
                Content = new StringContent(fixture.Body, Encoding.UTF8, fixture.ContentType),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
