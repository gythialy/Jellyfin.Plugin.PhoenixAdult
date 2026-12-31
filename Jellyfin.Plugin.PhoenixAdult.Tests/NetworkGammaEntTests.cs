using System.Net;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Algolia responses without hits: JToken.First returns null on an empty array,
/// and the old code indexed it, so the whole image lookup threw.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class NetworkGammaEntTests
{
    private const string HomeUrl = "https://www.adulttime.com/en";
    private const string AlgoliaUrl = "https://tsmkfa364q-3.algolianet.com/1/indexes/*/queries?x-algolia-application-id=TSMKFA364Q&x-algolia-api-key=test-key";

    [Fact]
    public void GetHits_IsEmptyWhenTheQueryMatchedNothing()
    {
        Assert.Empty(NetworkGammaEnt.GetHits(null));
        Assert.Empty(NetworkGammaEnt.GetHits(JObject.Parse("{\"results\":[]}")));
        Assert.Empty(NetworkGammaEnt.GetHits(JObject.Parse("{\"results\":[{\"hits\":[]}]}")));
        Assert.Null(NetworkGammaEnt.GetFirstHit(JObject.Parse("{\"results\":[{\"hits\":[]}]}")));
    }

    [Fact]
    public void GetHits_ReturnsTheHits()
    {
        var response = JObject.Parse("{\"results\":[{\"hits\":[{\"clip_id\":1},{\"clip_id\":2}]}]}");

        Assert.Equal(2, NetworkGammaEnt.GetHits(response).Count);
        var first = NetworkGammaEnt.GetFirstHit(response);
        Assert.NotNull(first);
        Assert.Equal(1, (int)first!["clip_id"]);
    }

    [Fact]
    public async Task GetImages_ReturnsEmptyWhenTheSceneIsMissing()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [HomeUrl] = Json("{\"apiKey\":\"test-key\"}"),
            [AlgoliaUrl] = Json("{\"results\":[{\"hits\":[]}]}"),
        });
        using var client = new HttpClientTestScope(handler);
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousTokenStorage = configuration.TokenStorage;
        configuration.TokenStorage = string.Empty;
        try
        {
            var provider = new NetworkGammaEnt();

            var images = await provider.GetImages(new[] { 11, 0 }, new[] { "999999", "scenes", "2024-01-01" }, null, CancellationToken.None);

            Assert.Empty(images);
        }
        finally
        {
            configuration.TokenStorage = previousTokenStorage;
        }
    }

    private static FixtureResponse Json(string body) => new(HttpStatusCode.OK, body, "application/json");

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
