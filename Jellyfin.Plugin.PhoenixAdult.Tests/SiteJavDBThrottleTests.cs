using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline JavDB licence rules: an HTTP 429 pauses the site, a fetched page is reused,
/// and the suspension notice on the login page is told apart from an expired cookie.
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

        var results = await WithFastThrottle(() => provider.Search(new[] { 255, 0 }, "SSIS-354", null, CancellationToken.None));

        Assert.Equal(2, handler.CallCount);
        var hit = Assert.Single(results);
        Assert.Equal("SSIS-354", hit.Name);
    }

    [Fact]
    public async Task Search_ReusesTheFetchedPage()
    {
        var handler = new StatusSequenceHandler((HttpStatusCode.OK, SearchPage));
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteJavDB();

        await WithFastThrottle(async () =>
        {
            await provider.Search(new[] { 255, 0 }, "SSIS-354", null, CancellationToken.None);
            return await provider.Search(new[] { 255, 0 }, "SSIS-354", null, CancellationToken.None);
        });

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public void SuspensionNotice_IsRecognised()
    {
        Assert.True(IsAccountSuspended("<html><body><p>Your account has been temporarily suspended: it was browsing far faster than a normal user, which was identified as abnormal data scraping.</p></body></html>"));
        Assert.False(IsAccountSuspended("<html><head><title>登入 | JavDB</title></head><body>sign in</body></html>"));
    }

    // Release builds merge HtmlAgilityPack into the plugin assembly, so the HtmlNode argument
    // is passed by reflection instead of binding the test assembly to the standalone type.
    private static bool IsAccountSuspended(string html)
    {
        var document = typeof(HTML).GetMethod("ElementFromString", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, new object[] { html });
        var method = typeof(SiteJavDB).GetMethod("IsAccountSuspended", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        return (bool)method.Invoke(null, new[] { document })!;
    }

    private static async Task<T> WithFastThrottle<T>(Func<Task<T>> action)
    {
        var interval = SiteJavDB.MinRequestIntervalMs;
        var cooldown = SiteJavDB.TooManyRequestsCooldownSeconds;
        SiteJavDB.MinRequestIntervalMs = 0;
        SiteJavDB.TooManyRequestsCooldownSeconds = 0;
        SiteJavDB.ResetPageCache();
        try
        {
            return await action();
        }
        finally
        {
            SiteJavDB.MinRequestIntervalMs = interval;
            SiteJavDB.TooManyRequestsCooldownSeconds = cooldown;
            SiteJavDB.ResetPageCache();
        }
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
