using System.Net;
using System.Net.Http;
using System.Text;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline JavDB regression: an HTTP 429 is retried after a backoff instead of ending the lookup.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class SiteJavDBThrottleTests
{
    private const string SearchPage = """
        <html><head><title>JavDB 搜尋</title></head><body>
        <a class="box" href="/v/abc123"><strong>SSIS-354</strong><div class="meta">2023-04-25</div></a>
        </body></html>
        """;

    [Fact]
    public async Task Search_RetriesAfterTooManyRequests()
    {
        var handler = new StatusSequenceHandler(
            (HttpStatusCode.TooManyRequests, null),
            (HttpStatusCode.OK, SearchPage));
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteJavDB();

        var results = await provider.Search(new[] { 255, 0 }, "SSIS-354", null, CancellationToken.None);

        Assert.Equal(2, handler.CallCount);
        var hit = Assert.Single(results);
        Assert.Equal("SSIS-354", hit.Name);
    }

    private sealed class StatusSequenceHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string? Body)> responses;

        public StatusSequenceHandler(params (HttpStatusCode Status, string? Body)[] responses)
        {
            this.responses = new Queue<(HttpStatusCode Status, string? Body)>(responses);
        }

        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            var (status, body) = this.responses.Count > 0 ? this.responses.Dequeue() : (HttpStatusCode.OK, string.Empty);
            var message = new HttpResponseMessage(status);
            if (body != null)
            {
                message.Content = new StringContent(body, Encoding.UTF8, "text/html");
            }

            return Task.FromResult(message);
        }
    }
}
