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
    private const string TushyGraphql = "https://www.tushy.com/graphql";
    private const string TushySiteSearch = "https://api.theporndb.net/sites?q=Tushy";
    private const string TushyLogoSite = "https://cdn.theporndb.net/sites/3/logo/tushy.png";
    private const string TushyPoster = "https://images.example.test/tushy/scene.jpg";
    private const string SlayedGraphql = "https://www.slayed.com/graphql";
    private const string SlayedSiteSearch = "https://api.theporndb.net/sites?q=Slayed";
    private const string SlayedPoster = "https://images.example.test/slayed/scene.jpg";

    [Fact]
    public async Task GetImages_SiteWithoutLogo_AddsThePornDbLogo()
    {
        TestInitializer.Init();
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            [TushyGraphql] = """
                {
                  "data": {
                    "findOneVideo": {
                      "carousel": [ { "listing": [ { "highdpi": { "triple": "https://images.example.test/tushy/scene.jpg" } } ] } ]
                    }
                  }
                }
                """,
            [TushySiteSearch] = """
                {
                  "data": [ { "id": 3, "name": "Tushy", "short_name": "tushy", "logo": "https://cdn.theporndb.net/sites/3/logo/tushy.png" } ]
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
            movie.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name] = "44#3#" + Helper.Encode("synthetic-tushy-slug");

            var images = (await new MovieImageProvider().GetImages(movie, CancellationToken.None)).ToList();

            Assert.Contains(images, image => image.Type == ImageType.Primary && image.Url == TushyPoster);
            var logo = Assert.Single(images, image => image.Type == ImageType.Logo);
            Assert.Equal(TushyLogoSite, logo.Url);
            Assert.Equal(new[] { TushyGraphql, TushySiteSearch }, handler.Requests);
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
            [TushyGraphql] = """
                {
                  "data": {
                    "findOneVideo": {
                      "carousel": [ { "listing": [ { "highdpi": { "triple": "https://images.example.test/tushy/scene.jpg" } } ] } ]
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
            movie.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name] = "44#3#" + Helper.Encode("synthetic-tushy-slug");

            var images = (await new MovieImageProvider().GetImages(movie, CancellationToken.None)).ToList();

            Assert.DoesNotContain(images, image => image.Type == ImageType.Logo);
            Assert.Equal(new[] { TushyGraphql }, handler.Requests);
        }
        finally
        {
            configuration.MetadataAPIToken = previousToken;
            configuration.FlareSolverrURL = previousFlare;
            configuration.DisableImageValidation = previousValidation;
        }
    }

    [Fact]
    public async Task GetImages_LogoLookupFailure_KeepsSiteImages()
    {
        TestInitializer.Init();
        using var handler = new FixtureHandler(new Dictionary<string, string>
        {
            [SlayedGraphql] = """
                {
                  "data": {
                    "findOneVideo": {
                      "carousel": [ { "listing": [ { "highdpi": { "triple": "https://images.example.test/slayed/scene.jpg" } } ] } ]
                    }
                  }
                }
                """,
            [SlayedSiteSearch] = "not-json",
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
            movie.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name] = "44#6#" + Helper.Encode("synthetic-slayed-slug");

            var images = (await new MovieImageProvider().GetImages(movie, CancellationToken.None)).ToList();

            Assert.Contains(images, image => image.Type == ImageType.Primary && image.Url == SlayedPoster);
            Assert.DoesNotContain(images, image => image.Type == ImageType.Logo);
            Assert.Equal(new[] { SlayedGraphql, SlayedSiteSearch }, handler.Requests);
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
