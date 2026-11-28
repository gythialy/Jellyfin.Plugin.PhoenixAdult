using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline HEYZO regressions for API precedence, legacy HTML and guest gallery rules.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkHeyzoTests
{
    private const string ApiUrl = "https://www.heyzo.com/api/v1/movie?movieId=0841";
    private const string MovieUrl = "https://www.heyzo.com/movie/0841";
    private const string LegacyUrl = "https://en.heyzo.com/moviepages/0841/index.html";
    private const string PosterUrl = "https://images.example.test/heyzo/0841/poster.jpg";

    [Fact]
    public async Task Update_ValidApi_MapsMetadataWithoutFetchingHtml()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = Json(LoadFixture("NetworkHeyzo.movie.json")),
            [MovieUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
            [LegacyUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var result = await provider.Update(new[] { 40, 0 }, new[] { Helper.Encode(LegacyUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Archive Entry", result.Item.Name);
        Assert.Equal("Synthetic first line.\nSecond line.", result.Item.Overview);
        Assert.Equal(new DateTime(2024, 4, 5), result.Item.PremiereDate);
        Assert.Equal(2024, result.Item.ProductionYear);
        Assert.Equal(new[] { "Synthetic Actor One", "Synthetic Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Synthetic Category" }, result.Item.Genres);
        Assert.Equal(new[] { "Synthetic Series", "synthetic-tag", "shared-tag" }, result.Item.Tags);
        Assert.Equal(TimeSpan.FromSeconds(3723).Ticks, result.Item.RunTimeTicks);
        Assert.Equal(4.5f, result.Item.CommunityRating);
        Assert.Equal(new[] { "HEYZO" }, result.Item.Studios);
        Assert.Equal(MovieUrl, result.Item.ExternalId);
        Assert.Equal(new[] { ApiUrl }, handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}")]
    [InlineData(HttpStatusCode.OK, "not-json")]
    [InlineData(HttpStatusCode.OK, "{\"error\":\"Movie not found\"}")]
    public async Task Update_UnusableApi_FallsBackToLegacyHtml(HttpStatusCode status, string body)
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = new FixtureResponse(status, body, "application/json"),
            [LegacyUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var result = await provider.Update(new[] { 40, 0 }, new[] { Helper.Encode("/moviepages/0841/index.html") }, CancellationToken.None);

        Assert.Equal("Synthetic HTML Fallback", result.Item.Name);
        Assert.Equal("Synthetic HTML fallback summary.", result.Item.Overview);
        Assert.Equal(new DateTime(2024, 4, 5), result.Item.PremiereDate);
        Assert.Equal(2024, result.Item.ProductionYear);
        Assert.Equal(new[] { "Synthetic HTML Actor" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Synthetic HTML Category" }, result.Item.Genres);
        Assert.Equal(MovieUrl, result.Item.ExternalId);
        Assert.Equal(new[] { ApiUrl, LegacyUrl }, handler.Requests);
    }

    [Theory]
    [InlineData(MovieUrl)]
    [InlineData(LegacyUrl)]
    public async Task Update_NewAndLegacyUrls_UseTheSameApiId(string sceneUrl)
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = Json(LoadFixture("NetworkHeyzo.movie.json")),
            [MovieUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
            [LegacyUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var result = await provider.Update(new[] { 40, 0 }, new[] { Helper.Encode(sceneUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Archive Entry", result.Item.Name);
        Assert.Equal(new[] { ApiUrl }, handler.Requests);
    }

    [Fact]
    public async Task Search_Number_KeepsLegacyProviderIdEncoding()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = Json(LoadFixture("NetworkHeyzo.movie.json")),
            [MovieUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
            [LegacyUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var results = await provider.Search(new[] { 40, 0 }, "0841", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal("Synthetic Archive Entry", result.Name);
        Assert.Equal("/moviepages/0841/index.html", Helper.Decode(result.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]));
        Assert.Equal(PosterUrl, result.ImageUrl);
    }

    [Fact]
    public async Task GetImages_GuestGallery_HasThreeFullImagesEighteenThumbnailsAndOnePoster()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = Json(LoadFixture("NetworkHeyzo.movie.json")),
            [MovieUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var images = (await provider.GetImages(new[] { 40, 0 }, new[] { Helper.Encode(MovieUrl) }, new Movie(), CancellationToken.None)).ToList();

        var primary = images.Where(image => image.Type == ImageType.Primary).ToList();
        var backdrops = images.Where(image => image.Type == ImageType.Backdrop).ToList();
        Assert.Equal(PosterUrl, Assert.Single(primary).Url);
        Assert.Equal(21, backdrops.Count);
        Assert.Equal(
            new[]
            {
                "https://www.heyzo.com/contents/3000/0841/gallery/001.jpg",
                "https://www.heyzo.com/contents/3000/0841/gallery/002.jpg",
                "https://www.heyzo.com/contents/3000/0841/gallery/003.jpg",
            },
            backdrops.Take(3).Select(image => image.Url));
        Assert.Equal("https://www.heyzo.com/contents/3000/0841/gallery/thumbnail_004.jpg", backdrops[3].Url);
        Assert.Equal("https://www.heyzo.com/contents/3000/0841/gallery/thumbnail_021.jpg", backdrops[^1].Url);
        Assert.DoesNotContain(images, image => image.Url.Contains("/gallery/000.jpg", StringComparison.Ordinal));
        Assert.DoesNotContain(images, image => image.Url.Contains("/gallery/022.jpg", StringComparison.Ordinal));
        Assert.Equal(new[] { ApiUrl, MovieUrl }, handler.Requests);
    }

    [Theory]
    [InlineData("isBonus")]
    [InlineData("isLimited")]
    public async Task GetImages_RestrictedMovie_KeepsPosterWithoutGuestGallery(string flag)
    {
        var json = LoadFixture("NetworkHeyzo.movie.json")
            .Replace($"\"{flag}\": false", $"\"{flag}\": true", StringComparison.Ordinal);
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [ApiUrl] = Json(json),
            [MovieUrl] = Html(LoadFixture("NetworkHeyzo.movie.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkHeyzo();

        var images = (await provider.GetImages(new[] { 40, 0 }, new[] { Helper.Encode(MovieUrl) }, new Movie(), CancellationToken.None)).ToList();

        Assert.Equal(PosterUrl, Assert.Single(images).Url);
        Assert.Equal(ImageType.Primary, images[0].Type);
    }

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(NetworkHeyzoTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static FixtureResponse Json(string body) => new(HttpStatusCode.OK, body, "application/json");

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
