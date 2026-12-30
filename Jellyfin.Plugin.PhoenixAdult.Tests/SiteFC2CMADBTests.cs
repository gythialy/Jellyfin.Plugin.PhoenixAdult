using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline FC2CMADB regressions: the JSON article record, its field mapping and the cached page reuse.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class SiteFC2CMADBTests : IDisposable
{
    private const string ArticleUrl = "https://fc2cmadb.com/articles/5030661";
    private const string CoverUrl = "https://contents-thumbnail2.fc2.com/w780/storage202000.contents.fc2.com/file/385/38454154/1798391104.12.png";
    private const string Title = "70％OFF ２０２６年抜き納めはこれ！総収録時間約3時間に及ぶ女4人とのハーレムプレイ！**女がおじさんチンポを前に性欲爆発。金玉が空っぽになるまで出し続けました。";

    private readonly int originalIntervalMs = SiteFC2CMADB.MinRequestIntervalMs;

    public SiteFC2CMADBTests()
    {
        SiteFC2CMADB.MinRequestIntervalMs = 0;
        SiteFC2CMADB.ResetPageCache();
    }

    public void Dispose()
    {
        SiteFC2CMADB.MinRequestIntervalMs = originalIntervalMs;
        SiteFC2CMADB.ResetPageCache();
    }

    [Fact]
    public async Task Search_Code_ReadsTheArticleRecord()
    {
        using var handler = ArticleHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteFC2CMADB();

        var results = await provider.Search(new[] { 256, 0 }, "FC2-PPV-5030661", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal($"{Helper.ParseTitle(Title, new[] { 256, 0 })} [FC2CMADB]", result.Name);
        Assert.Equal(CoverUrl, result.ImageUrl);
        Assert.Equal(new DateTime(2026, 12, 29), result.PremiereDate);
        Assert.Equal(Helper.Encode(ArticleUrl), result.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]);
        Assert.Equal(new[] { ArticleUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_MapsTheArticleFields()
    {
        using var handler = ArticleHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteFC2CMADB();

        var result = await provider.Update(new[] { 256, 0 }, new[] { Helper.Encode(ArticleUrl) }, CancellationToken.None);

        Assert.Equal(Helper.ParseTitle(Title, new[] { 256, 0 }), result.Item.Name);
        Assert.Equal("FC2-5030661", result.Item.OriginalTitle);
        Assert.Equal(new DateTime(2026, 12, 29), result.Item.PremiereDate);
        Assert.Equal(2026, result.Item.ProductionYear);
        Assert.Equal(TimeSpan.FromSeconds((2 * 3600) + (14 * 60) + 55).Ticks, result.Item.RunTimeTicks);
        Assert.Equal(new[] { "推しの素人" }, result.Item.Studios);
        Assert.Equal(new[] { "ハメ撮り", "素人", "美乳", "中出し" }, result.Item.Genres);
        Assert.Equal(ArticleUrl, result.Item.ExternalId);
        Assert.Equal(new[] { ArticleUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_ThenGetImages_SharesOneRequest()
    {
        using var handler = ArticleHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteFC2CMADB();

        await provider.Update(new[] { 256, 0 }, new[] { Helper.Encode(ArticleUrl) }, CancellationToken.None);
        var images = (await provider.GetImages(new[] { 256, 0 }, new[] { Helper.Encode(ArticleUrl) }, new Movie(), CancellationToken.None)).ToList();

        Assert.Equal(CoverUrl, Assert.Single(images, image => image.Type == ImageType.Primary).Url);
        Assert.Equal(CoverUrl, Assert.Single(images, image => image.Type == ImageType.Backdrop).Url);
        Assert.Equal(new[] { ArticleUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_PageWithoutTheJsonBlock_ReturnsEmptyMetadata()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ArticleUrl] = new FixtureResponse(HttpStatusCode.OK, "<html><body><h1>nothing here</h1></body></html>", "text/html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteFC2CMADB();

        var result = await provider.Update(new[] { 256, 0 }, new[] { Helper.Encode(ArticleUrl) }, CancellationToken.None);

        Assert.Null(result.Item.Name);
    }

    [Fact]
    public async Task Search_WithoutAnFc2Number_MakesNoRequest()
    {
        using var handler = ArticleHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteFC2CMADB();

        var results = await provider.Search(new[] { 256, 0 }, "not a code", null, CancellationToken.None);

        Assert.Empty(results);
        Assert.Empty(handler.Requests);
    }

    private static FixtureHandler ArticleHandler() => new(new Dictionary<string, FixtureResponse>
    {
        [ArticleUrl] = new FixtureResponse(HttpStatusCode.OK, LoadFixture("SiteFC2CMADB.article.html"), "text/html"),
    });

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(SiteFC2CMADBTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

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
