using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline Nubiles regressions for the image list of a Nubile Films scene.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkNubilesTests
{
    private const string CookiePageUrl = "https://nubilefilms.com/video/gallery";
    private const string SceneUrl = "https://nubilefilms.com/video/watch/204566";
    private const string GalleryUrl = "https://nubilefilms.com/photo/gallery/204560/finally-alone-s47e23";
    private const string PosterUrl = "https://images.nubilefilms.com/videos/finally_alone_with_stacy_cruz/samples/cover1280.jpg?st=3P_xGN_iWy69ZkzjF8o3TQ&e=1798689600";
    private const string GalleryPhotoUrl1 = "https://content2a.nubilefilms.com/exclusive/finally_alone_with_stacy_cruz/photos/sm/finally_alone_002.jpg?st=shJL_P4sMOZLbHyvFQlCQQ&e=1798689600";
    private const string GalleryPhotoUrl2 = "https://content2a.nubilefilms.com/exclusive/finally_alone_with_stacy_cruz/photos/sm/finally_alone_006.jpg?st=fDXOtK268ZPBwSGK6H8fTA&e=1798689600";

    [Fact]
    public async Task GetImages_ResolvesGalleryOnSceneHost_AndDecodesSignedPoster()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [CookiePageUrl] = Html("<html><body>ok</body></html>"),
            [SceneUrl] = Html(LoadFixture("NetworkNubiles.scene.html")),
            [GalleryUrl] = Html(LoadFixture("NetworkNubiles.gallery.html")),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new NetworkNubiles();

        var images = (await provider.GetImages(new[] { 28, 0 }, new[] { Helper.Encode(SceneUrl) }, null, CancellationToken.None)).ToList();

        var primaries = images.Where(image => image.Type == ImageType.Primary).Select(image => image.Url).ToList();
        var backdrops = images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url).ToList();

        Assert.Equal(
            new[]
            {
                PosterUrl,
                GalleryPhotoUrl1,
                GalleryPhotoUrl2,
            },
            primaries);
        Assert.Equal(primaries, backdrops);
        Assert.Contains(GalleryUrl, handler.Requests);
        Assert.DoesNotContain(handler.Requests, url => url.Contains("nubiles-porn.com", StringComparison.OrdinalIgnoreCase));
    }

    private static string LoadFixture(string name)
    {
        var resourceName = $"Jellyfin.Plugin.PhoenixAdult.Tests.Fixtures.{name}";
        using var stream = typeof(NetworkNubilesTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Fixture '{resourceName}' was not embedded.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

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
