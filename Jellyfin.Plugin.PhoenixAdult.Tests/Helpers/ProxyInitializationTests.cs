using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using PhoenixAdult.Configuration;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

[Collection(HttpSafetyTestCollection.Name)]
public class ProxyInitializationTests
{
    [Fact]
    public void CreateProxy_WithoutCloudflareHandler_AppliesProxyToActualHttpHandler()
    {
        TestInitializer.Init();
        var configuration = new PluginConfiguration
        {
            FlareSolverrURL = string.Empty,
            ProxyEnable = true,
            ProxyHost = "127.0.0.1",
            ProxyPort = 1080,
            ProxyLogin = "proxy-user",
            ProxyPassword = "proxy-password",
        };

        var proxy = HTTP.CreateProxy(configuration);
        var cookieContainer = new CookieContainer();
        using var handler = HTTP.CreateHttpHandler(configuration, cookieContainer, proxy, allowAutoRedirect: false);

        Assert.NotNull(proxy);
        Assert.Same(proxy, handler.Proxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Same(cookieContainer, handler.CookieContainer);
    }

    [Fact]
    public void ImageProxyHandler_PinsPublicConnectionsWithoutResolvingAgainInHttpClient()
    {
        TestInitializer.Init();

        var handler = Assert.IsType<SocketsHttpHandler>(GetImageProxyHandler());

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("localhost")]
    public async Task ImageProxyHandler_RejectsNonPublicConnectTargetBeforeDialing(string host)
    {
        TestInitializer.Init();
        var handler = Assert.IsType<SocketsHttpHandler>(GetImageProxyHandler());
        var callback = Assert.IsType<Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>>(handler.ConnectCallback);
        var context = (SocketsHttpConnectionContext)Activator.CreateInstance(
            typeof(SocketsHttpConnectionContext),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { new DnsEndPoint(host, 80), new HttpRequestMessage(HttpMethod.Get, "https://example.com/") },
            culture: null)!;

        await Assert.ThrowsAsync<UnsafeUrlException>(async () => await callback(context, CancellationToken.None));
    }

    private static HttpMessageHandler GetImageProxyHandler()
    {
        var property = typeof(HTTP).GetProperty("ImageProxyHandler", BindingFlags.Static | BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<HttpMessageHandler>(property?.GetValue(null));
    }
}
