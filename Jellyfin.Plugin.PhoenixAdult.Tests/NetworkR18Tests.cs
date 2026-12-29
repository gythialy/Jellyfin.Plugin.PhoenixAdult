using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline r18.dev regressions: the code-only lookup, both JSON records and the id round-trip.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkR18Tests : IDisposable
{
    private const string DvdIdUrl = "https://r18.dev/videos/vod/movies/detail/-/dvd_id=IPX-118/json";
    private const string ContentIdUrl = "https://r18.dev/videos/vod/movies/detail/-/id=ipx00118/json";
    private const string Title = "An Obedient Pissing Maid Trainee Minami Will Become An Obedient Pet And Will Obey Any Desire Her Master Has Minami Aizawa";
    private const string CoverUrl = "https://pics.dmm.co.jp/digital/video/ipx00118/ipx00118pl.jpg";

    private readonly int originalIntervalMs = NetworkR18.MinRequestIntervalMs;

    public NetworkR18Tests()
    {
        NetworkR18.MinRequestIntervalMs = 0;
    }

    public void Dispose()
    {
        NetworkR18.MinRequestIntervalMs = originalIntervalMs;
    }

    [Fact]
    public async Task Search_Code_ReturnsTheContentIdEntry()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var results = await provider.Search(new[] { 17, 0 }, "IPX-118", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal($"IPX-118 {Title}", result.Name);
        Assert.Equal(CoverUrl, result.ImageUrl);
        Assert.Equal(new DateTime(2018, 4, 1), result.PremiereDate);
        Assert.Equal(Helper.Encode("ipx00118"), result.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]);
        Assert.Equal(new[] { DvdIdUrl, ContentIdUrl }, handler.Requests);
    }

    [Fact]
    public async Task Search_TitleWithoutCode_ReturnsEmptyWithoutRequest()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var results = await provider.Search(new[] { 17, 0 }, "Obedient Pissing Maid", null, CancellationToken.None);

        Assert.Empty(results);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Search_ContentIdRecordMissing_KeepsTheDvdIdRecord()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [DvdIdUrl] = Json(LoadFixture("NetworkR18.dvd_id.json")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var results = await provider.Search(new[] { 17, 0 }, "IPX-118", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal($"IPX-118 {Title}", result.Name);
        Assert.Null(result.ImageUrl);
        Assert.Equal(new[] { DvdIdUrl, ContentIdUrl }, handler.Requests);
    }

    [Fact]
    public async Task Search_UnknownCode_ReturnsEmpty()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var results = await provider.Search(new[] { 17, 0 }, "ABC-123", null, CancellationToken.None);

        Assert.Empty(results);
        Assert.Equal(new[] { "https://r18.dev/videos/vod/movies/detail/-/dvd_id=ABC-123/json" }, handler.Requests);
    }

    [Fact]
    public async Task Update_MapsTheContentIdRecord()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var result = await provider.Update(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, CancellationToken.None);

        Assert.Equal(Title, result.Item.Name);
        Assert.Equal("IPX-118", result.Item.OriginalTitle);
        Assert.Equal("https://r18.dev/videos/vod/movies/detail/-/id=ipx00118/", result.Item.ExternalId);
        Assert.Equal(new DateTime(2018, 4, 1), result.Item.PremiereDate);
        Assert.Equal(2018, result.Item.ProductionYear);
        Assert.Equal(TimeSpan.FromMinutes(150).Ticks, result.Item.RunTimeTicks);
        Assert.Equal(new[] { "Idea Pocket", "Dish" }, result.Item.Studios);
        Assert.Equal(new[] { "Maid", "Beautiful Girl", "Training", "Squirting", "Facial" }, result.Item.Genres);
        var person = Assert.Single(result.People);
        Assert.Equal("Minami Aizawa", person.Name);
        Assert.Equal("https://awsimgsrc.dmm.com/dig/mono/actjpgs/aizawa_minami.jpg", person.ImageUrl);
        Assert.Equal(CoverUrl, result.Item.GetImageInfo(ImageType.Primary, 0)?.Path);
        Assert.Equal(new[] { ContentIdUrl }, handler.Requests);
    }

    [Theory]
    [InlineData("/videos/vod/movies/detail/-/id=ipx00118/")]
    [InlineData("https://www.r18.com/videos/vod/movies/detail/-/id=ipx00118/")]
    public async Task Update_LegacyR18ComSceneId_ResolvesTheSameContentId(string legacyPath)
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var result = await provider.Update(new[] { 17, 0 }, new[] { Helper.Encode(legacyPath) }, CancellationToken.None);

        Assert.Equal(Title, result.Item.Name);
        Assert.Equal(new[] { ContentIdUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_MissingEntry_ReturnsEmptyMetadata()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var result = await provider.Update(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, CancellationToken.None);

        Assert.Null(result.Item.Name);
        Assert.False(result.HasMetadata);
    }

    [Fact]
    public async Task Update_BodyIsNotJson_ReturnsEmptyMetadata()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ContentIdUrl] = new FixtureResponse(HttpStatusCode.OK, "<html>Just a moment...</html>", "text/html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var result = await provider.Update(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, CancellationToken.None);

        Assert.Null(result.Item.Name);
    }

    [Fact]
    public async Task GetImages_ReturnsCoverAndGallery()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        var images = (await provider.GetImages(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, new Movie(), CancellationToken.None)).ToList();

        var primary = Assert.Single(images, image => image.Type == ImageType.Primary);
        Assert.Equal(CoverUrl, primary.Url);
        var backdrops = images.Where(image => image.Type == ImageType.Backdrop).ToList();
        Assert.Equal(12, backdrops.Count);
        Assert.Equal("https://pics.dmm.co.jp/digital/video/ipx00118/ipx00118jp-1.jpg", backdrops[0].Url);
        Assert.Equal("https://pics.dmm.co.jp/digital/video/ipx00118/ipx00118jp-12.jpg", backdrops[^1].Url);
        Assert.Equal(new[] { ContentIdUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_SendsTheProductUserAgent()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();

        await provider.Update(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, CancellationToken.None);

        Assert.Equal(
            "PhoenixAdult/1.0 (+https://github.com/gythialy/Jellyfin.Plugin.PhoenixAdult)",
            Assert.Single(handler.UserAgents));
    }

    [Fact]
    public async Task Update_Cancelled_Throws()
    {
        using var handler = FullHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkR18();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.Update(new[] { 17, 0 }, new[] { Helper.Encode("ipx00118") }, cts.Token));
    }

    private static FixtureHandler FullHandler() => new(new Dictionary<string, FixtureResponse>
    {
        [DvdIdUrl] = Json(LoadFixture("NetworkR18.dvd_id.json")),
        [ContentIdUrl] = Json(LoadFixture("NetworkR18.content.json")),
    });

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(NetworkR18Tests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static FixtureResponse Json(string body) => new(HttpStatusCode.OK, body, "application/json");

    private sealed record FixtureResponse(HttpStatusCode Status, string Body, string ContentType);

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, FixtureResponse> fixtures;

        public FixtureHandler(Dictionary<string, FixtureResponse> fixtures)
        {
            this.fixtures = fixtures;
        }

        public List<string> Requests { get; } = new List<string>();

        public List<string> UserAgents { get; } = new List<string>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            UserAgents.Add(request.Headers.UserAgent.ToString());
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
