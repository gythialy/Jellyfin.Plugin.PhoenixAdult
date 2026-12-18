using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline ThePornDB image regressions: scene logo lookup order and site logo search.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkThePornDBTests
{
    private const string ScenePath = "https://api.theporndb.net/scenes/synthetic-scene";
    private const string SiteLogoUrl = "https://cdn.theporndb.net/sites/10/logo/site-logo.png";
    private const string NetworkLogoUrl = "https://cdn.theporndb.net/sites/20/logo/network-logo.png";

    /// <summary>
    /// Test token shared across the offline cases; the API client only sends a body when one is set.
    /// </summary>
    private const string TestToken = "synthetic-token";

    [Fact]
    public async Task GetImages_SiteLogo_AddedAsLogo()
    {
        var scene = """
            {
              "data": {
                "poster": "https://cdn.theporndb.net/poster.jpg",
                "background": { "full": "https://cdn.theporndb.net/bg.jpg" },
                "site": { "id": 10, "network_id": 20, "logo": "https://cdn.theporndb.net/sites/10/logo/site-logo.png" }
              }
            }
            """;
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ScenePath] = Json(scene),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var images = (await provider.GetImages(new[] { 48, 0 }, new[] { "synthetic-scene" }, null!, CancellationToken.None)).ToList();

        var logo = Assert.Single(images, image => image.Type == ImageType.Logo);
        Assert.Equal(SiteLogoUrl, logo.Url);
        Assert.Equal(new[] { ScenePath }, handler.Requests);
    }

    [Fact]
    public async Task GetImages_SiteWithoutLogo_FallsBackToNetworkLogo()
    {
        var scene = """
            {
              "data": {
                "poster": "https://cdn.theporndb.net/poster.jpg",
                "background": { "full": "https://cdn.theporndb.net/bg.jpg" },
                "site": { "id": 10, "network_id": 20, "logo": null }
              }
            }
            """;
        var network = """
            { "data": { "id": 20, "logo": "https://cdn.theporndb.net/sites/20/logo/network-logo.png" } }
            """;
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ScenePath] = Json(scene),
            ["https://api.theporndb.net/sites/20"] = Json(network),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var images = (await provider.GetImages(new[] { 48, 0 }, new[] { "synthetic-scene" }, null!, CancellationToken.None)).ToList();

        var logo = Assert.Single(images, image => image.Type == ImageType.Logo);
        Assert.Equal(NetworkLogoUrl, logo.Url);
        Assert.Equal(new[] { ScenePath, "https://api.theporndb.net/sites/20" }, handler.Requests);
    }

    [Fact]
    public async Task GetImages_NoLogoAnywhere_ReturnsNoLogo()
    {
        var scene = """
            {
              "data": {
                "poster": "https://cdn.theporndb.net/poster.jpg",
                "background": { "full": "https://cdn.theporndb.net/bg.jpg" },
                "site": { "id": 10, "network_id": 10, "logo": null }
              }
            }
            """;
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ScenePath] = Json(scene),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var images = (await provider.GetImages(new[] { 48, 0 }, new[] { "synthetic-scene" }, null!, CancellationToken.None)).ToList();

        Assert.DoesNotContain(images, image => image.Type == ImageType.Logo);
        Assert.Equal(new[] { ScenePath }, handler.Requests);
    }

    [Fact]
    public async Task GetSiteLogo_ExactSiteName_ReturnsMatchingLogo()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            ["https://api.theporndb.net/sites?q=Vixen"] = Json("""
                {
                  "data": [
                    { "id": 1, "name": "Vixen Media Group", "short_name": "vixenmedia", "logo": "https://cdn.theporndb.net/sites/1/logo/media.png" },
                    { "id": 2, "name": "Vixen", "short_name": "vixen", "logo": "https://cdn.theporndb.net/sites/2/logo/vixen.png" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var logo = await NetworkThePornDB.GetSiteLogo("Vixen", CancellationToken.None);

            Assert.Equal("https://cdn.theporndb.net/sites/2/logo/vixen.png", logo);
            Assert.Equal(new[] { "https://api.theporndb.net/sites?q=Vixen" }, handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task GetSiteLogo_SiteWithoutOwnLogo_UsesNetworkLogo()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            ["https://api.theporndb.net/sites?q=Brazzers%20Extra"] = Json("""
                {
                  "data": [
                    { "id": 3, "name": "Brazzers Extra", "short_name": "brazzersextra", "logo": null, "network": { "logo": "https://cdn.theporndb.net/sites/4/logo/brazzers.png" } }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var logo = await NetworkThePornDB.GetSiteLogo("Brazzers Extra", CancellationToken.None);

            Assert.Equal("https://cdn.theporndb.net/sites/4/logo/brazzers.png", logo);
            Assert.Equal(new[] { "https://api.theporndb.net/sites?q=Brazzers%20Extra" }, handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task GetSiteLogo_NoExactNameMatch_ReturnsNull()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            ["https://api.theporndb.net/sites?q=Vixen"] = Json("""
                {
                  "data": [
                    { "id": 1, "name": "Vixen Media Group", "short_name": "vixenmedia", "logo": "https://cdn.theporndb.net/sites/1/logo/media.png" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var logo = await NetworkThePornDB.GetSiteLogo("Vixen", CancellationToken.None);

            Assert.Null(logo);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task GetSiteLogo_WithoutToken_ReturnsNullWithoutRequest()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(string.Empty);
        try
        {
            var logo = await NetworkThePornDB.GetSiteLogo("Vixen", CancellationToken.None);

            Assert.Null(logo);
            Assert.Empty(handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    private static string SetToken(string value)
    {
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previous = configuration.MetadataAPIToken;
        configuration.MetadataAPIToken = value;
        return previous;
    }

    private static FixtureResponse Json(string body) => new FixtureResponse(HttpStatusCode.OK, body, "application/json");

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
