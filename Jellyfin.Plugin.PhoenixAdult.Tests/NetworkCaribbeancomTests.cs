using System.Net;
using System.Net.Http;
using System.Text;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline Caribbeancom regressions: a dashed code finds the movie page directly and the description
/// is read from the Japanese page, which the English page no longer carries.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkCaribbeancomTests
{
    private const string EnglishUrl = "https://en.caribbeancom.com/eng/moviepages/062015-904/index.html";
    private const string JapaneseUrl = "https://www.caribbeancom.com/moviepages/062015-904/index.html";
    private const string Title = "Masochist Wife Thirsts For Cock";
    private const string Description = "究極の美貌で海外でも大人気の波多野結衣がドMな変態人妻に挑戦！夫の出張が多く夜の生活は月に一度。欲求不満が溜まりまくった結衣は、快楽を求めて調教してくれる男を家に呼ぶようになる。男は結衣の色白なプリケツをパチンパチンと叩たきながら、さまざまな玩具を結衣のズブ濡れになったオマンコに放り込むとヨダレを垂らして気持ち良さそうに連続昇天！";

    [Fact]
    public async Task Search_DashedCode_FindsTheMovie()
    {
        using var handler = PageHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkCaribbeancom();

        var results = await provider.Search(new[] { 39, 0 }, "062015-904", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(Title, result.Name);
        Assert.Equal("https://en.caribbeancom.com/moviepages/062015-904/images/l_l.jpg", result.ImageUrl);
        Assert.Contains(EnglishUrl, handler.Requests);
        Assert.Contains(JapaneseUrl, handler.Requests);
    }

    [Fact]
    public async Task Update_ReadsTheDescriptionFromTheJapanesePage()
    {
        using var handler = PageHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkCaribbeancom();

        var result = await provider.Update(
            new[] { 39, 0 },
            new[] { Helper.Encode("/eng/moviepages/062015-904/index.html") },
            CancellationToken.None);

        Assert.Equal(Title, result.Item.Name);
        Assert.Equal(Description, result.Item.Overview);
        Assert.Contains("creampie", result.Item.Genres);
        Assert.Contains("vibrator", result.Item.Genres);
        Assert.Equal(new[] { EnglishUrl, JapaneseUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_EnglishDescriptionIsKeptWithoutTheJapanesePage()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [EnglishUrl] = new FixtureResponse(HttpStatusCode.OK, LoadFixture("NetworkCaribbeancomEn.html"), "text/html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkCaribbeancom();

        var result = await provider.Update(
            new[] { 39, 0 },
            new[] { Helper.Encode("/eng/moviepages/062015-904/index.html") },
            CancellationToken.None);

        Assert.True(string.IsNullOrEmpty(result.Item.Overview));
    }

    [Fact]
    public async Task Update_EucJpPage_DecodesDescriptionAndSplitsSharedActresses()
    {
        const string EnHtml = "<html><head><title>t</title></head><body><div class=\"heading\"><h1>Punishment Creampie Harem Christmas</h1></div><ul><li class=\"movie-detail__spec\"><span class=\"spec-title\">Starring:</span><span class=\"spec-content\"><a class=\"spec__tag\" href=\"/eng/search_act/7742/1.html\"><span itemprop=\"name\">Kurumi Kokoro Rui Miura</span></a></span></li></ul></body></html>";
        const string JpHtml = "<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=euc-jp\"></head><body><h1>お仕置き中出しハーレムクリスマス 小衣くるみ 三浦るい</h1><p itemprop=\"description\">メリークリスマス！小衣くるみちゃんと三浦るいの共演作です。</p><ul><li class=\"movie-spec\"><span class=\"spec-title\">出演</span><span class=\"spec-content\"><a class=\"spec__tag\" itemprop=\"actor\" href=\"/search/a/1.html\"><span itemprop=\"name\">小衣くるみ</span></a><a class=\"spec__tag\" itemprop=\"actor\" href=\"/search/b/1.html\"><span itemprop=\"name\">三浦るい</span></a></span></li></ul></body></html>";
        using var handler = new BytesHandler(new Dictionary<string, byte[]>
        {
            [EnglishUrl] = Encoding.UTF8.GetBytes(EnHtml),
            [JapaneseUrl] = Encoding.GetEncoding("euc-jp").GetBytes(JpHtml),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkCaribbeancom();

        var result = await provider.Update(
            new[] { 39, 0 },
            new[] { Helper.Encode("/eng/moviepages/062015-904/index.html") },
            CancellationToken.None);

        Assert.Equal("メリークリスマス！小衣くるみちゃんと三浦るいの共演作です。", result.Item.Overview);
        Assert.Equal(new[] { "小衣くるみ", "三浦るい" }, result.People.Select(o => o.Name));
    }

    private static FixtureHandler PageHandler() => new(new Dictionary<string, FixtureResponse>
    {
        [EnglishUrl] = new FixtureResponse(HttpStatusCode.OK, LoadFixture("NetworkCaribbeancomEn.html"), "text/html"),
        [JapaneseUrl] = new FixtureResponse(HttpStatusCode.OK, LoadFixture("NetworkCaribbeancomJa.html"), "text/html"),
    });

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(NetworkCaribbeancomTests).Assembly.GetManifestResourceStream(resourceName)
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

    private sealed class BytesHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> pages;

        public BytesHandler(Dictionary<string, byte[]> pages) => this.pages = pages;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            var response = pages.TryGetValue(url, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(string.Empty) };
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
