using System.Net;
using System.Net.Http;
using System.Text;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline JAVDatabase regressions: the result page opens with a hero card that has no code link and
/// no date block, and reading those nodes unconditionally threw a NullReferenceException.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class SiteJAVDatabaseTests
{
    private const string SearchUrl = "https://www.javdatabase.com/?wpessid=391487&s=IPX-118";

    [Fact]
    public async Task Search_SkipsTheHeroCardWithoutTheCodeLink()
    {
        using var handler = SearchHandler();
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteJavDatabase();

        var results = await provider.Search(new[] { 163, 0 }, "IPX-118", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal("[IPX-118] 2018-04-01 An Obedient Pissing Maid Trainee Minami", result.Name);
        Assert.Equal(new[] { SearchUrl }, handler.Requests);
    }

    [Fact]
    public async Task Search_PageWithoutCards_ReturnsEmpty()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SearchUrl] = new FixtureResponse(HttpStatusCode.OK, "<html><body><p>No results found</p></body></html>", "text/html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteJavDatabase();

        var results = await provider.Search(new[] { 163, 0 }, "IPX-118", null, CancellationToken.None);

        Assert.Empty(results);
    }

    private static FixtureHandler SearchHandler() => new(new Dictionary<string, FixtureResponse>
    {
        [SearchUrl] = new FixtureResponse(HttpStatusCode.OK, LoadFixture("SiteJAVDatabase.search.html"), "text/html"),
    });

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(SiteJAVDatabaseTests).Assembly.GetManifestResourceStream(resourceName)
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
