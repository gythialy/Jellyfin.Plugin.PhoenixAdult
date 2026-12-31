using System.Net;
using System.Net.Http;
using System.Text;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Hegre offers a 16:9 board image and a 2:3 poster; the landscape one comes first
/// so the primary is not forced to the portrait poster.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class SiteHegreTests
{
    private const string ScenePath = "/films/anna-l-and-danny-sex-on-the-beach";
    private const string SceneUrl = "https://www.hegre.com" + ScenePath;
    private const string ImageBase = "https://pp.hegre.com/films/anna-l-and-danny-sex-on-the-beach/anna-l-and-danny-sex-on-the-beach";

    [Fact]
    public async Task GetImages_PutsTheLandscapeBoardImageFirst()
    {
        var page = $"<html><head><meta name=\"twitter:image\" content=\"{ImageBase}-board-image-1600x.jpg?v=1\"></head><body></body></html>";
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [SceneUrl] = new(HttpStatusCode.OK, page, "text/html"),
        });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteHegre();

        var images = (await provider.GetImages(new[] { 37, 0 }, new[] { Helper.Encode(ScenePath) }, null, CancellationToken.None)).ToList();

        var primaries = images.Where(image => image.Type == ImageType.Primary).Select(image => image.Url).ToList();
        var backdrops = images.Where(image => image.Type == ImageType.Backdrop).Select(image => image.Url).ToList();

        Assert.Equal(
            new[]
            {
                $"{ImageBase}-board-image-1920x.jpg?v=1",
                $"{ImageBase}-poster-image-640x.jpg?v=1",
            },
            primaries);
        Assert.Equal(new[] { $"{ImageBase}-board-image-1920x.jpg?v=1" }, backdrops);
    }

    private sealed record FixtureResponse(HttpStatusCode Status, string Body, string ContentType);

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, FixtureResponse> fixtures;

        public FixtureHandler(Dictionary<string, FixtureResponse> fixtures)
        {
            this.fixtures = fixtures;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var fixture = this.fixtures.TryGetValue(request.RequestUri!.AbsoluteUri, out var expected)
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
