using System.Net;
using System.Net.Http;
using System.Text;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline Turnstile regression: the verify POST must carry the page's fetch() headers,
/// otherwise the gate answers 429 and the handler gets no cookies.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class CaptchaHelperTests
{
    private const string GalleryUrl = "https://nubiles.net/video/gallery";
    private const string VerifyUrl = "https://nubiles.net/turnstile/verify";
    private const string ChallengePage = "<html><head><title>Security Check</title></head><body><script>var turnstileConfig = {\"challenge\":\"abc123\",\"difficulty\":1,\"timestamp\":1798681916,\"returnTo\":\"\\/video\\/gallery\"};</script></body></html>";
    private const string VerifyResponse = "{\"success\":true,\"redirectTo\":\"\\/video\\/gallery\"}";

    [Fact]
    public async Task NCookies_VerifyRequestLooksLikeThePageFetch()
    {
        using var handler = new FixtureHandler(new Dictionary<string, FixtureResponse>
        {
            [GalleryUrl] = new(HttpStatusCode.OK, ChallengePage, "text/html"),
            [VerifyUrl] = new(HttpStatusCode.OK, VerifyResponse, "application/json"),
        });
        using var client = new HttpClientTestScope(handler);

        var cookies = await CaptchaHelper.NCookies(new[] { 28, 1 }, CancellationToken.None);

        Assert.NotNull(cookies);
        var verify = Assert.Single(handler.Requests, request => request.Method == HttpMethod.Post);
        Assert.Equal(VerifyUrl, verify.Uri);
        Assert.Equal("*/*", verify.Header("Accept"));
        Assert.Equal("cors", verify.Header("Sec-Fetch-Mode"));
        Assert.Equal("empty", verify.Header("Sec-Fetch-Dest"));
        Assert.Equal("same-origin", verify.Header("Sec-Fetch-Site"));
        Assert.Equal("en-US,en; q=0.9", verify.Header("Accept-Language"));
        Assert.Equal("https://nubiles.net", verify.Header("Origin"));
        Assert.Equal(GalleryUrl, verify.Header("Referer"));
    }

    private sealed record FixtureResponse(HttpStatusCode Status, string Body, string ContentType);

    private sealed record RequestRecord(string Uri, HttpMethod Method, HttpRequestMessage Request)
    {
        public string Header(string name)
            => Request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, FixtureResponse> fixtures;

        public FixtureHandler(Dictionary<string, FixtureResponse> fixtures)
        {
            this.fixtures = fixtures;
        }

        public List<RequestRecord> Requests { get; } = new List<RequestRecord>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(new RequestRecord(url, request.Method, request));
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
