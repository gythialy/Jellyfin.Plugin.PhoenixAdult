using System.Net;
using System.Net.Http;
using System.Text;
using Jellyfin.Data.Enums;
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
            ["https://api.theporndb.net/sites?q=Reality%20Kings"] = Json("""
                {
                  "data": [
                    { "id": 5, "name": "Reality Kings Network", "short_name": "realitykingsnetwork", "logo": "https://cdn.theporndb.net/sites/5/logo/network.png" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var logo = await NetworkThePornDB.GetSiteLogo("Reality Kings", CancellationToken.None);

            Assert.Null(logo);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task GetSiteLogo_SecondCallIsServedFromCache()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            ["https://api.theporndb.net/sites?q=Blacked"] = Json("""
                {
                  "data": [
                    { "id": 6, "name": "Blacked", "short_name": "blacked", "logo": "https://cdn.theporndb.net/sites/6/logo/blacked.png" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var first = await NetworkThePornDB.GetSiteLogo("Blacked", CancellationToken.None);
            var second = await NetworkThePornDB.GetSiteLogo("Blacked", CancellationToken.None);

            Assert.Equal("https://cdn.theporndb.net/sites/6/logo/blacked.png", first);
            Assert.Equal(first, second);
            Assert.Equal(new[] { "https://api.theporndb.net/sites?q=Blacked" }, handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task Search_EncodesTitleAndDate()
    {
        const string searchUrl = "https://api.theporndb.net/scenes?parse=Two%20Babes%202026-12-13&orderBy=most_relevant";
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [searchUrl] = Json("""
                {
                  "data": [
                    { "_id": 123, "title": "Two Babes", "date": "2026-12-13", "poster": "https://cdn.theporndb.net/poster.jpg" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var results = await provider.Search(new[] { 48, 0 }, "Two Babes", new DateTime(2026, 12, 13), CancellationToken.None);

        var hit = Assert.Single(results);
        Assert.Equal("Two Babes", hit.Name);
        Assert.Equal(new DateTime(2026, 12, 13), hit.PremiereDate);
        Assert.Equal("123", hit.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]);
        Assert.Equal(new[] { searchUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_MapsDurationDirectorsAndExtendedImages()
    {
        const string scene = """
            {
              "data": {
                "title": "Synthetic Scene",
                "description": "Synthetic description.",
                "date": "2026-12-13",
                "duration": 1921,
                "poster": "https://cdn.theporndb.net/poster.jpg",
                "image": "https://cdn.example.test/image.jpg",
                "background": { "full": "https://cdn.theporndb.net/bg.jpg" },
                "background_back": { "full": "https://cdn.theporndb.net/bg-back.jpg" },
                "site": { "id": 10, "network_id": 10, "name": "Synthetic Site", "logo": "https://cdn.theporndb.net/sites/10/logo/site-logo.png" },
                "directors": [ { "id": 1, "name": "Synthetic Director" } ],
                "tags": [ { "name": "Synthetic Tag" } ],
                "performers": [ { "name": "Synthetic Actor", "image": "https://cdn.theporndb.net/actor.jpg" } ]
              }
            }
            """;
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ScenePath] = Json(scene),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var metadata = await provider.Update(new[] { 48, 0 }, new[] { "synthetic-scene" }, CancellationToken.None);

        Assert.Equal("Synthetic Scene", metadata.Item.Name);
        Assert.Equal(new DateTime(2026, 12, 13), metadata.Item.PremiereDate);
        Assert.Equal(TimeSpan.FromSeconds(1921).Ticks, metadata.Item.RunTimeTicks);
        var director = Assert.Single(metadata.People, person => person.Type == PersonKind.Director);
        Assert.Equal("Synthetic Director", director.Name);
        var actor = Assert.Single(metadata.People, person => person.Type == PersonKind.Actor);
        Assert.Equal("Synthetic Actor", actor.Name);

        var images = (await provider.GetImages(new[] { 48, 0 }, new[] { "synthetic-scene" }, metadata.Item, CancellationToken.None)).ToList();

        Assert.Equal("https://cdn.theporndb.net/poster.jpg", Assert.Single(images, image => image.Type == ImageType.Primary && image.Url.Contains("poster.jpg")).Url);
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == "https://cdn.theporndb.net/bg.jpg");
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == "https://cdn.example.test/image.jpg");
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == "https://cdn.theporndb.net/bg-back.jpg");
        Assert.Equal(SiteLogoUrl, Assert.Single(images, image => image.Type == ImageType.Logo).Url);
    }

    [Fact]
    public async Task GetImages_WithoutScenePoster_FallsBackToSitePoster()
    {
        const string scene = """
            {
              "data": {
                "poster": null,
                "posters": { "full": null },
                "background": { "full": null },
                "image": null,
                "background_back": { "full": null },
                "site": { "id": 10, "network_id": 10, "logo": null, "poster": "https://cdn.theporndb.net/sites/10/poster/site-poster.jpg" }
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

        Assert.Equal("https://cdn.theporndb.net/sites/10/poster/site-poster.jpg", Assert.Single(images, image => image.Type == ImageType.Primary).Url);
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

    [Fact]
    public async Task SearchJav_ExternalId_KeepsExactCodeMatch()
    {
        const string searchUrl = "https://api.theporndb.net/jav?external_id=ssis-500";
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [searchUrl] = Json("""
                {
                  "data": [
                    { "_id": 1, "external_id": "ssis-501", "title": "SSIS-501 - Another Title", "date": "2022-09-01", "poster": "https://cdn.theporndb.net/other.jpg" },
                    { "_id": 2, "external_id": "ssis-500", "title": "SSIS-500 - Koyoi Konan's Rich Saliva", "date": "2022-08-19", "poster": "https://cdn.theporndb.net/jav.jpg" }
                  ]
                }
                """),
        });
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(TestToken);
        try
        {
            var provider = new NetworkThePornDB();

            var results = await provider.Search(new[] { 48, 3 }, "SSIS-500", new DateTime(2022, 8, 19), CancellationToken.None);

            var hit = Assert.Single(results);
            Assert.Equal("SSIS-500 Koyoi Konan's Rich Saliva", hit.Name);
            Assert.Equal(new DateTime(2022, 8, 19), hit.PremiereDate);
            Assert.Equal("2", hit.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]);
            Assert.Equal(new[] { searchUrl }, handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task SearchJav_WithoutToken_SkipsRequest()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var previousToken = SetToken(string.Empty);
        try
        {
            var provider = new NetworkThePornDB();

            var results = await provider.Search(new[] { 48, 3 }, "SSIS-500", null, CancellationToken.None);

            Assert.Empty(results);
            Assert.Empty(handler.Requests);
        }
        finally
        {
            SetToken(previousToken);
        }
    }

    [Fact]
    public async Task JavUpdateAndImages_UseJavEndpoint()
    {
        const string javPath = "https://api.theporndb.net/jav/5933495";
        const string networkPath = "https://api.theporndb.net/sites/20";
        const string detail = """
            {
              "data": {
                "title": "SSIS-500 - Koyoi Konan's Rich Saliva",
                "external_id": "ssis-500",
                "url": "https://javdatabase.com/movies/ssis-500/",
                "date": "2022-08-19",
                "duration": 9360,
                "poster": "https://cdn.theporndb.net/jav-poster.jpg",
                "image": "https://cdn.example.test/jav-cover.webp",
                "background": { "full": "https://cdn.theporndb.net/jav-bg.jpg" },
                "site": { "id": 10, "network_id": 20, "name": "Synthetic JAV Site", "logo": "https://cdn.theporndb.net/sites/10/jav-logo.png" },
                "directors": [ { "name": "Synthetic Director" } ],
                "tags": [ { "name": "Blowjob" } ],
                "performers": [ { "name": "Synthetic Performer", "image": "https://cdn.theporndb.net/performer.jpg" } ]
              }
            }
            """;
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [javPath] = Json(detail),
            [networkPath] = Json("""{ "data": { "name": "Synthetic JAV Network" } }"""),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkThePornDB();

        var metadata = await provider.Update(new[] { 48, 3 }, new[] { "5933495" }, CancellationToken.None);

        Assert.Equal("SSIS-500 Koyoi Konan's Rich Saliva", metadata.Item.Name);
        Assert.Equal("https://javdatabase.com/movies/ssis-500/", metadata.Item.ExternalId);
        Assert.Equal(new DateTime(2022, 8, 19), metadata.Item.PremiereDate);
        Assert.Equal(TimeSpan.FromSeconds(9360).Ticks, metadata.Item.RunTimeTicks);
        Assert.Contains("Synthetic JAV Site", metadata.Item.Studios);
        Assert.Contains("Synthetic JAV Network", metadata.Item.Studios);
        Assert.Contains("Blowjob", metadata.Item.Genres);
        Assert.Contains(metadata.People, person => person.Type == PersonKind.Director && person.Name == "Synthetic Director");
        Assert.Contains(metadata.People, person => person.Type == PersonKind.Actor && person.Name == "Synthetic Performer");

        var images = (await provider.GetImages(new[] { 48, 3 }, new[] { "5933495" }, metadata.Item, CancellationToken.None)).ToList();

        Assert.Contains(images, image => image.Type == ImageType.Primary && image.Url == "https://cdn.theporndb.net/jav-poster.jpg");
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == "https://cdn.theporndb.net/jav-bg.jpg");
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == "https://cdn.example.test/jav-cover.webp");
        Assert.Contains(images, image => image.Type == ImageType.Logo && image.Url == "https://cdn.theporndb.net/sites/10/jav-logo.png");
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
