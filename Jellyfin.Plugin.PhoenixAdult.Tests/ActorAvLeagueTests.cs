using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline AV-LEAGUE parsing regressions using captured page structures.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class ActorAvLeagueTests
{
    [Fact]
    public async Task Search_ReadsOnlyArticleCardsAndAnchorImages()
    {
        const string ActressPath = "/actor/123/";
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            ["/search/search.php"] = LoadFixture("ActorAvLeague.search.html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new ActorAvLeague();

        var results = await provider.Search(new[] { 232, 0 }, "八神七々実", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal("八神七々実", result.Name);
        Assert.Equal("https://www.av-league.com/images/actor.jpg", result.ImageUrl);
        Assert.Equal(ActressPath, Helper.Decode(result.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]));
    }

    [Theory]
    [InlineData("不明")]
    [InlineData("-")]
    public async Task Update_IgnoresUnknownProfileValues(string unknown)
    {
        const string BirthplaceCell = "<td id=\"birthplace\">-</td>";
        var fixture = LoadFixture("ActorAvLeague.update.html")
            .Replace(BirthplaceCell, $"<td id=\"birthplace\">{unknown}</td>", StringComparison.Ordinal);
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            ["/actor/123/"] = fixture,
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new ActorAvLeague();

        var result = await provider.Update(new[] { 232, 0 }, new[] { Helper.Encode("/actor/123/") }, CancellationToken.None);

        Assert.NotNull(result.Item);
        Assert.Equal("八神七々実", result.Item.Name);
        Assert.Equal("八神七々実, やがみ ななみ", result.Item.OriginalTitle);
        Assert.Equal(new DateTime(1999, 5, 4), result.Item.PremiereDate);
        Assert.Equal(string.Empty, Assert.Single(result.Item.ProductionLocations));
    }

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(ActorAvLeagueTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> fixtures;

        public FixtureHandler(Dictionary<string, string> fixtures)
        {
            this.fixtures = fixtures;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var fixture = fixtures.TryGetValue(path, out var expected)
                ? expected
                : "<html><body>unexpected fixture request</body></html>";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(fixture, Encoding.UTF8, "text/html"),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
