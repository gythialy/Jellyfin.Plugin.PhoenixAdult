using System.Net;
using System.Net.Http;
using System.Text;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline KIN8 regressions for the redesigned RSC page and both HTML fallbacks.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class Kin8tengokuTests
{
    private const string MovieUrl = "https://www.kin8tengoku.com/movie/1234";
    private const string LegacyUrl = "https://en.kin8tengoku.com/moviepages/1234/index.html";
    private const string LegacyPath = "/moviepages/1234/index.html";
    private const string PosterUrl = "https://www.kin8tengoku.com/1234/pht/1.jpg";
    private const string SearchUrl = "https://en.kin8tengoku.com/gateway/entry.phpgw?en=1&provider_id=4034&action=list&q=Synthetic+Actor";

    [Theory]
    [InlineData(MovieUrl)]
    [InlineData(LegacyUrl)]
    [InlineData(LegacyPath)]
    [InlineData("1234")]
    [InlineData("KIN8-1234")]
    public async Task Update_NewLegacyAndStoredIds_FetchCanonicalUrlAndPreferRsc(string storedId)
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-rsc.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(storedId) }, CancellationToken.None);

        Assert.Equal("Synthetic RSC Archive Entry", result.Item.Name);
        Assert.Equal("Synthetic RSC summary.\nSecond line.", result.Item.Overview);
        Assert.Equal(new DateTime(2024, 4, 5), result.Item.PremiereDate);
        Assert.Equal(2024, result.Item.ProductionYear);
        Assert.Equal(new[] { "Synthetic Main Category" }, result.Item.Genres);
        Assert.Equal(new[] { "Synthetic RSC Actor" }, result.People.Select(person => person.Name));
        Assert.All(result.People, person => Assert.Equal(PersonKind.Actor, person.Type));
        Assert.Equal(TimeSpan.FromSeconds(3723).Ticks, result.Item.RunTimeTicks);
        Assert.Equal(new[] { "Kin8tengoku" }, result.Item.Studios);
        Assert.Equal(MovieUrl, result.Item.ExternalId);
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_ModernHtmlWithoutRsc_MapsFallbackMetadata()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-html.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Modern HTML Entry", result.Item.Name);
        Assert.Equal("Synthetic modern HTML fallback summary.", result.Item.Overview);
        Assert.Equal(new[] { "Synthetic Modern Actor One", "Synthetic Modern Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Synthetic Modern Category One", "Synthetic Modern Category Two" }, result.Item.Genres);
        Assert.Null(result.Item.PremiereDate);
        Assert.Equal(MovieUrl, result.Item.ExternalId);
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_LegacyHtml_MapsLegacySelectors()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-legacy.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(LegacyUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Legacy Archive Entry", result.Item.Name);
        Assert.Equal("Synthetic legacy HTML fallback summary.", result.Item.Overview);
        Assert.Equal(new DateTime(2023, 3, 4), result.Item.PremiereDate);
        Assert.Equal(2023, result.Item.ProductionYear);
        Assert.Equal(new[] { "Synthetic Legacy Actor One", "Synthetic Legacy Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Synthetic Legacy Category One", "Synthetic Legacy Category Two" }, result.Item.Genres);
        Assert.Equal(MovieUrl, result.Item.ExternalId);
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_UnsupportedRscExpression_FallsBackToModernHtml()
    {
        var html = LoadFixture("Kin8tengoku.movie-html.html")
            .Replace("</body>", "<script>self.__next_f.push([1, payload])</script></body>", StringComparison.Ordinal);
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(html),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Modern HTML Entry", result.Item.Name);
        Assert.Equal(new[] { "Synthetic Modern Actor One", "Synthetic Modern Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Theory]
    [InlineData("[2147483648,\"x\"]")]
    [InlineData("{}")]
    [InlineData("[1.١,\"x\"]")]
    public async Task Update_LowLevelRscFailure_FallsBackToModernHtml(string argument)
    {
        var html = LoadFixture("Kin8tengoku.movie-html.html")
            .Replace("</body>", $"<script>self.__next_f.push({argument})</script></body>", StringComparison.Ordinal);
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(html),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Modern HTML Entry", result.Item.Name);
        Assert.Equal(new[] { "Synthetic Modern Actor One", "Synthetic Modern Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_ResponseOverEightMiB_IsRejectedDuringHttpBuffering()
    {
        var bytes = new byte[Rsc.MaxPageBytes + (1024 * 1024)];
        using var stream = new NonSeekableTrackingStream(bytes);
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = new FixtureResponse(HttpStatusCode.OK, string.Empty, "text/html", new StreamContent(stream)),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, CancellationToken.None));

        Assert.Equal($"The response exceeds the {Rsc.MaxPageBytes}-byte limit.", exception.Message);
        Assert.InRange(stream.BytesRead, Rsc.MaxPageBytes + 1L, bytes.LongLength - 1);
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Update_PartialRsc_UsesHtmlOnlyForMissingFields()
    {
        const string partial = """
            {
              "movie_id": "1234",
              "name_utf8": "Synthetic Partial RSC Entry",
              "ecp_start_date": "2024-04-05",
              "detail": {
                "memo_utf8": "Synthetic partial RSC summary.",
                "duration": 120
              }
            }
            """;
        var html = CreateRscPage(partial, LoadFixture("Kin8tengoku.movie-html.html"));
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(html),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, CancellationToken.None);

        Assert.Equal("Synthetic Partial RSC Entry", result.Item.Name);
        Assert.Equal("Synthetic partial RSC summary.", result.Item.Overview);
        Assert.Equal(new DateTime(2024, 4, 5), result.Item.PremiereDate);
        Assert.Equal(TimeSpan.FromSeconds(120).Ticks, result.Item.RunTimeTicks);
        Assert.Equal(new[] { "Synthetic Modern Actor One", "Synthetic Modern Actor Two" }, result.People.Select(person => person.Name));
        Assert.Equal(new[] { "Synthetic Modern Category One", "Synthetic Modern Category Two" }, result.Item.Genres);
    }

    [Fact]
    public async Task Update_InvalidStoredId_DoesNotIssueRequest()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>());
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var result = await provider.Update(new[] { 168, 0 }, new[] { Helper.Encode("https://example.test/not-a-movie") }, CancellationToken.None);

        Assert.True(string.IsNullOrEmpty(result.Item.Name));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetImages_RscGallery_UsesFrontendPosterAndThreeGuestFullImages()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-rsc.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var images = (await provider.GetImages(new[] { 168, 0 }, new[] { Helper.Encode(LegacyUrl) }, new Movie(), CancellationToken.None)).ToList();

        var primary = Assert.Single(images, image => image.Type == ImageType.Primary);
        Assert.Equal(PosterUrl, primary.Url);
        Assert.Equal(
            new[]
            {
                "https://www.kin8tengoku.com/1234/pht/2_lg.jpg",
                "https://www.kin8tengoku.com/1234/pht/3_lg.jpg",
                "https://www.kin8tengoku.com/1234/pht/4_lg.jpg",
            },
            images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url));
        Assert.DoesNotContain(images, image => image.Url.Contains("html-", StringComparison.Ordinal));
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task GetImages_RscWithoutGalleryFlag_DoesNotGuessGalleryUrls()
    {
        var json = LoadFixture("Kin8tengoku.movie-rsc.json")
            .Replace("op_flag_gallery", "synthetic_flag", StringComparison.Ordinal);
        var html = CreateRscPage(json, LoadFixture("Kin8tengoku.movie-html.html"));
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(html),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var images = (await provider.GetImages(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, new Movie(), CancellationToken.None)).ToList();

        var image = Assert.Single(images);
        Assert.Equal(ImageType.Primary, image.Type);
        Assert.Equal(PosterUrl, image.Url);
    }

    [Fact]
    public async Task GetImages_ModernHtmlFallback_UsesOnlyExplicitGalleryUrls()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-html.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var images = (await provider.GetImages(new[] { 168, 0 }, new[] { Helper.Encode(MovieUrl) }, new Movie(), CancellationToken.None)).ToList();

        Assert.Equal("https://images.example.test/kin8/modern-poster.jpg", Assert.Single(images, image => image.Type == ImageType.Primary).Url);
        Assert.Equal(
            new[]
            {
                "https://images.example.test/kin8/modern-gallery-2_lg.jpg",
                "https://images.example.test/kin8/modern-gallery-3_lg.jpg",
                "https://images.example.test/kin8/modern-gallery-4_lg.jpg",
            },
            images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url));
        Assert.DoesNotContain(images, image => image.Url.Contains("gallery-only-member", StringComparison.Ordinal));
        Assert.DoesNotContain(images, image => image.Url == PosterUrl);
    }

    [Fact]
    public async Task GetImages_LegacyHtmlFallback_UsesExplicitLegacyGalleryLinks()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-legacy.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var images = (await provider.GetImages(new[] { 168, 0 }, new[] { Helper.Encode(LegacyPath) }, new Movie(), CancellationToken.None)).ToList();

        Assert.Equal("https://images.example.test/kin8/legacy-poster.jpg", Assert.Single(images, image => image.Type == ImageType.Primary).Url);
        Assert.Equal(
            new[]
            {
                "https://images.example.test/kin8/legacy-gallery-2_lg.jpg",
                "https://images.example.test/kin8/legacy-gallery-3_lg.jpg",
            },
            images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url));
    }

    [Theory]
    [InlineData("4074", 9)]
    [InlineData("4075", 12)]
    public void GalleryUrls_FrontendThreshold_ReturnsThreeFullImagesAndLockedThumbnails(string movieId, int thumbnailCount)
    {
        var (images, thumbnails) = SiteKin8tengoku.GetGalleryUrls(movieId);

        Assert.Equal(3, images.Count);
        Assert.Equal(thumbnailCount, thumbnails.Count);
        Assert.Equal($"https://www.kin8tengoku.com/{movieId}/pht/2_lg.jpg", images[0]);
        Assert.Equal($"https://www.kin8tengoku.com/{movieId}/pht/4_lg.jpg", images[^1]);
        Assert.Equal($"https://www.kin8tengoku.com/{movieId}/pht/5.jpg", thumbnails[0]);
    }

    [Fact]
    public async Task Search_Number_UsesCanonicalUrlRscMetadataAndPoster()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [MovieUrl] = Html(LoadFixture("Kin8tengoku.movie-rsc.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var results = await provider.Search(new[] { 168, 0 }, "1234", null, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal("Synthetic RSC Archive Entry [Kin8tengoku] 2024-04-05", result.Name);
        Assert.Equal(MovieUrl, Helper.Decode(result.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]));
        Assert.Equal(PosterUrl, result.ImageUrl);
        Assert.Equal(new[] { MovieUrl }, handler.Requests);
    }

    [Fact]
    public async Task Search_Keyword_AcceptsLegacyAndNewMovieLinks()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SearchUrl] = Html(LoadFixture("Kin8tengoku.search.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteKin8tengoku();

        var results = await provider.Search(new[] { 168, 0 }, "Synthetic Actor", null, CancellationToken.None);

        Assert.Equal(2, results.Count);
        Assert.Equal(MovieUrl, Helper.Decode(results[0].ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]));
        Assert.Equal("Synthetic Legacy Search Entry [Kin8tengoku]", results[0].Name);
        Assert.Equal("https://images.example.test/kin8/search-legacy.jpg", results[0].ImageUrl);
        Assert.Equal("https://www.kin8tengoku.com/movie/5678", Helper.Decode(results[1].ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]));
        Assert.Equal("Synthetic New Search Entry [Kin8tengoku]", results[1].Name);
        Assert.Equal("https://images.example.test/kin8/search-new.jpg", results[1].ImageUrl);
        Assert.Equal(new[] { SearchUrl }, handler.Requests);
    }

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(Kin8tengokuTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string CreateRscPage(string json, string html)
    {
        var compact = JToken.Parse(json).ToString(Formatting.None);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("0:" + compact + "\n"));
        return html.Replace(
            "</body>",
            $"<script>self.__next_f.push([3,\"{encoded}\"])</script></body>",
            StringComparison.Ordinal);
    }

    private static FixtureResponse Html(string body) => new(HttpStatusCode.OK, body, "text/html");

    private sealed record FixtureResponse(HttpStatusCode Status, string Body, string ContentType, HttpContent? Content = null);

    private sealed class NonSeekableTrackingStream : MemoryStream
    {
        public NonSeekableTrackingStream(byte[] bytes)
            : base(bytes)
        {
        }

        public long BytesRead { get; private set; }

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = base.Read(buffer.Span);
            BytesRead += read;
            return new ValueTask<int>(read);
        }
    }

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
                Content = fixture.Content ?? new StringContent(fixture.Body, Encoding.UTF8, fixture.ContentType),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
