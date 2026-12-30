using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

/// <summary>
/// A request whose caller pinned its own User-Agent must bypass the clearance branch, because
/// FlareSolverrSharp swaps that agent for the solver's browser agent once it has solved a
/// challenge, and r18.dev answers browser agents with a challenge it never clears.
/// </summary>
public class ClearanceRouterTests
{
    private const string Url = "https://r18.dev/videos/vod/movies/detail/-/dvd_id=IPX-118/json";

    [Fact]
    public async Task SendAsync_WithoutSkipFlag_GoesThroughClearanceBranch()
    {
        var clearance = new StubHandler("cleared");
        var direct = new StubHandler("direct");
        using var invoker = new HttpMessageInvoker(new ClearanceRouter(clearance, direct));
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal("cleared", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, clearance.Calls);
        Assert.Equal(0, direct.Calls);
    }

    [Fact]
    public async Task SendAsync_PinnedUserAgent_SkipsClearanceBranch()
    {
        var clearance = new StubHandler("cleared");
        var direct = new StubHandler("direct");
        using var invoker = new HttpMessageInvoker(new ClearanceRouter(clearance, direct));
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Options.Set(ClearanceRouter.SkipClearance, true);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal("direct", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, clearance.Calls);
        Assert.Equal(1, direct.Calls);
    }

    [Fact]
    public async Task SendAsync_SkipFlagFalse_GoesThroughClearanceBranch()
    {
        var clearance = new StubHandler("cleared");
        var direct = new StubHandler("direct");
        using var invoker = new HttpMessageInvoker(new ClearanceRouter(clearance, direct));
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Options.Set(ClearanceRouter.SkipClearance, false);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal("cleared", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, clearance.Calls);
        Assert.Equal(0, direct.Calls);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string body;

        public StubHandler(string body)
        {
            this.body = body;
        }

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            });
        }
    }
}
