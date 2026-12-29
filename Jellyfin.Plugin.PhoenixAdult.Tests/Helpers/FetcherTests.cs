using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

/// <summary>
/// Offline request-header regressions for the shared HTML fetcher.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class FetcherTests
{
    private const string BrowserAccept = "text/html,application/xhtml+xml,application/xml; q=0.9,*/*; q=0.8";

    private static readonly MethodInfo FetchHtmlMethod = typeof(Fetcher).GetMethod(nameof(Fetcher.Html), BindingFlags.Public | BindingFlags.Static)
        ?? throw new InvalidOperationException("Fetcher.Html was not found.");

    [Theory]
    [InlineData(null, null, BrowserAccept)]
    [InlineData("Referer", "https://referer.test/", BrowserAccept)]
    [InlineData("Accept", "application/json", "application/json")]
    [InlineData("accept", "application/xml", "application/xml")]
    public async Task Html_SetsBrowserAcceptOnlyWhenCallerOmitsIt(string? headerName, string? headerValue, string expected)
    {
        Dictionary<string, string>? headers = headerName == null
            ? null
            : new Dictionary<string, string> { [headerName] = headerValue! };
        using var handler = new RecordingHandler();
        using var client = new HttpClientTestScope(handler);

        var bodyText = await FetchBodyText("https://example.test/page", headers);

        Assert.Equal("fixture", bodyText);
        Assert.Equal(expected, handler.Accept);
        Assert.Equal(1, handler.CallCount);
        if (headerName == "Referer")
        {
            Assert.Equal(headerValue, handler.Referer);
        }

        if (headers != null)
        {
            Assert.Equal(headerName, Assert.Single(headers).Key);
        }
    }

    [Fact]
    public async Task Request_CallerUserAgentReplacesTheDefault()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClientTestScope(handler);

        using (await HTTP.Request("https://example.test/api", CancellationToken.None, new Dictionary<string, string> { ["User-Agent"] = "PhoenixAdult/1.0" }))
        {
        }

        Assert.Equal("PhoenixAdult/1.0", handler.UserAgent);

        using (await HTTP.Request("https://example.test/api", CancellationToken.None))
        {
        }

        Assert.Equal(HTTP.GetUserAgent(), handler.UserAgent);
    }

    private static async Task<string> FetchBodyText(string url, IDictionary<string, string>? headers)
    {
        // Release builds merge HtmlAgilityPack into the plugin assembly, so reflection avoids
        // binding the test assembly to the standalone HtmlNode type.
        // params HttpStatusCode[] is bound explicitly because reflection does not expand it.
        var fetchTask = (Task)FetchHtmlMethod.Invoke(null, new object?[] { url, CancellationToken.None, headers, null, Array.Empty<System.Net.HttpStatusCode>() })!;
        await fetchTask;
        var document = fetchTask.GetType().GetProperty("Result")!.GetValue(fetchTask)!;
        var body = document.GetType().GetMethod("SelectSingleNode", new[] { typeof(string) })!
            .Invoke(document, new object[] { "//body" });

        return body == null ? string.Empty : ((string)body.GetType().GetProperty("InnerText")!.GetValue(body)!).Trim();
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public string? Accept { get; private set; }

        public string? Referer { get; private set; }

        public string? UserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            Accept = string.Join(',', request.Headers.Accept.Select(value => value.ToString()));
            Referer = request.Headers.TryGetValues("Referer", out var values) ? values.Single() : null;
            UserAgent = request.Headers.UserAgent.ToString();
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><body>fixture</body></html>", Encoding.UTF8, "text/html"),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
