using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Providers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline regressions for the ThePornDB logo fallback on native site image handlers.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class MovieImageProviderLogoTests
{
    private const string VixenGraphql = "https://www.vixen.com/graphql";
    private const string VixenSiteSearch = "https://api.theporndb.net/sites?q=Vixen";
    private const string VixenLogoSite = "https://cdn.theporndb.net/sites/2/logo/vixen.png";
    private const string VixenPoster = "https://images.example.test/vixen/scene.jpg";

    [Fact]
    public async Task GetImages_SiteWithoutLogo_AddsThePornDbLogo()
    {
        TestInitializer.Init();
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            [VixenGraphql] = """
                {
                  "data": {
                    "findOneVideo": {
                      "carousel": [ { "listing": [ { "highdpi": { "triple": "https://images.example.test/vixen/scene.jpg" } } ] } ]
                    }
                  }
                }
                """,
            [VixenSiteSearch] = """
                {
                  "data": [ { "id": 2, "name": "Vixen", "short_name": "vixen", "logo": "https://cdn.theporndb.net/sites/2/logo/vixen.png" } ]
                }
                """,
        });
        using var client = new HttpClientTestScope(handler);
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousToken = configuration.MetadataAPIToken;
        var previousFlare = configuration.FlareSolverrURL;
        var previousValidation = configuration.DisableImageValidation;
        configuration.MetadataAPIToken = "synthetic-token";
        configuration.FlareSolverrURL = string.Empty;
        configuration.DisableImageValidation = true;
        try
        {
            var movie = new Movie();
            movie.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name] = "44#2#" + Helper.Encode("synthetic-vixen-slug");

            var images = (await new MovieImageProvider().GetImages(movie, CancellationToken.None)).ToList();

            Assert.Contains(images, image => image.Type == ImageType.Primary && image.Url == VixenPoster);
            var logo = Assert.Single(images, image => image.Type == ImageType.Logo);
            Assert.Equal(VixenLogoSite, logo.Url);
            Assert.Equal(new[] { VixenGraphql, VixenSiteSearch }, handler.Requests);
        }
        finally
        {
            configuration.MetadataAPIToken = previousToken;
            configuration.FlareSolverrURL = previousFlare;
            configuration.DisableImageValidation = previousValidation;
        }
    }

    [Fact]
    public async Task GetImages_WithoutToken_SkipsThePornDbLookup()
    {
        TestInitializer.Init();
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            [VixenGraphql] = """
                {
                  "data": {
                    "findOneVideo": {
                      "carousel": [ { "listing": [ { "highdpi": { "triple": "https://images.example.test/vixen/scene.jpg" } } ] } ]
                    }
                  }
                }
                """,
        });
        using var client = new HttpClientTestScope(handler);
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousToken = configuration.MetadataAPIToken;
        var previousFlare = configuration.FlareSolverrURL;
        var previousValidation = configuration.DisableImageValidation;
        configuration.MetadataAPIToken = string.Empty;
        configuration.FlareSolverrURL = string.Empty;
        configuration.DisableImageValidation = true;
        try
        {
            var movie = new Movie();
            movie.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name] = "44#2#" + Helper.Encode("synthetic-vixen-slug");

            var images = (await new MovieImageProvider().GetImages(movie, CancellationToken.None)).ToList();

            Assert.DoesNotContain(images, image => image.Type == ImageType.Logo);
            Assert.Equal(new[] { VixenGraphql }, handler.Requests);
        }
        finally
        {
            configuration.MetadataAPIToken = previousToken;
            configuration.FlareSolverrURL = previousFlare;
            configuration.DisableImageValidation = previousValidation;
        }
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> fixtures;

        public FixtureHandler(Dictionary<string, string> fixtures)
        {
            this.fixtures = fixtures;
        }

        public List<string> Requests { get; } = new List<string>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            var body = fixtures.TryGetValue(url, out var expected) ? expected : string.Empty;
            var response = new HttpResponseMessage(body.Length == 0 ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
