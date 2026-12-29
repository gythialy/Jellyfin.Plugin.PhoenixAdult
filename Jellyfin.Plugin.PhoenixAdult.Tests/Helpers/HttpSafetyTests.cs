using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using PhoenixAdult;
using PhoenixAdult.Configuration;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Web;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

[Collection(HttpSafetyTestCollection.Name)]
public class HttpSafetyTests
{
    private const string PublicImage = "https://93.184.216.34/cover.jpg";
    private const string SecondPublicImage = "https://93.184.216.35/cover.jpg";
    private const int MaxImageBytes = 20 * 1024 * 1024;

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("localhost")]
    public async Task ImageProxy_RejectsNonPublicHostBeforeSending(string host)
    {
        var address = host.Contains(':') ? $"[{host}]" : host;
        var url = $"http://{address}/cover.jpg";
        using var config = new ConfigurationScope(new[] { $"{host}=http://{address}/" });
        using var handler = new DelegateHandler((_, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(url);

        Assert.IsType<BadRequestResult>(result);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("ftp://example.com/cover.jpg")]
    [InlineData("file:///cover.jpg")]
    [InlineData("https://attacker.test/?next=example.com")]
    public void NeedsProxy_RejectsNonHttpAndUrlTextMatches(string url)
    {
        using var config = new ConfigurationScope(new[] { "example.com=https://example.com/" });

        Assert.False(ImageProxyUrl.NeedsProxy(url));
    }

    [Fact]
    public void IsPublicAddress_AllowsFakeIpRangeOnlyWhenConfigured()
    {
        var fakeIp = IPAddress.Parse("198.18.0.18");

        using (new ConfigurationScope(Array.Empty<string>()))
        {
            Assert.False(HttpSafety.IsPublicAddress(fakeIp));
        }

        using (new ConfigurationScope(Array.Empty<string>(), c => c.AllowFakeIpDns = true))
        {
            Assert.True(HttpSafety.IsPublicAddress(fakeIp));
            Assert.True(HttpSafety.IsPublicAddress(IPAddress.Parse("198.19.1.1")));
            Assert.False(HttpSafety.IsPublicAddress(IPAddress.Parse("10.0.0.1")));
        }
    }

    [Fact]
    public async Task ImageProxy_RejectsRedirectToPrivateAddress()
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(Redirect(request, "http://127.0.0.1/admin")));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        Assert.IsType<BadRequestResult>(result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ImageProxy_RejectsRedirectToHostWithoutRefererRule()
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(Redirect(request, SecondPublicImage)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        Assert.IsType<BadRequestResult>(result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ImageProxy_FollowsRedirectOnlyAfterValidatingEveryHop()
    {
        using var config = new ConfigurationScope(new[]
        {
            "93.184.216.34=https://first.test/",
            "93.184.216.35=https://second.test/",
        });
        var calls = 0;
        using var handler = new DelegateHandler((request, _) =>
        {
            calls++;
            if (calls == 1)
            {
                return Task.FromResult<HttpResponseMessage>(Redirect(request, SecondPublicImage));
            }

            Assert.Equal("https://second.test/", request.Headers.GetValues("Referer").Single());
            return Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK));
        });
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task ImageProxy_RejectsOutboundProxyModeBeforeSending()
    {
        TestInitializer.Init();
        _ = HTTP.ProxyInternal;
        using var config = new ConfigurationScope(
            new[] { "93.184.216.34=https://referer.test/" },
            configuration =>
            {
                configuration.ProxyEnable = true;
                configuration.ProxyHost = "127.0.0.1";
                configuration.ProxyPort = 1080;
            });
        using var handler = new DelegateHandler((_, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable, status.StatusCode);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ImageProxyClient_DoesNotWrapFlareSolverrClearanceHandler()
    {
        TestInitializer.Init();
        _ = HTTP.ProxyInternal;
        using var config = new ConfigurationScope(
            Array.Empty<string>(),
            configuration => configuration.FlareSolverrURL = "http://127.0.0.1:1/v1");
        using var handler = new DelegateHandler((request, _) =>
        {
            var content = new StringContent("<html><title>Just a moment...</title></html>");
            content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            var response = ImageResponse(HttpStatusCode.Forbidden, content, request);
            response.Headers.Server.Add(new ProductInfoHeaderValue("cloudflare", null));
            return Task.FromResult<HttpResponseMessage>(response);
        });
        using var client = HTTP.CreateImageProxyClient(handler);

        using var response = await client.GetAsync(PublicImage);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImageProxy_RejectsResponseLargerThanLimit(bool declareContentLength)
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var bytes = new byte[MaxImageBytes + 1];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        using var handler = new DelegateHandler((request, _) =>
        {
            HttpContent content = declareContentLength
                ? new ByteArrayContent(bytes)
                : new StreamContent(new NonSeekableStream(bytes));
            content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request));
        });
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status413PayloadTooLarge, status.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Theory]
    [InlineData("FFD8FF", "image/jpeg")]
    [InlineData("89504E470D0A1A0A", "image/png")]
    [InlineData("474946383761", "image/gif")]
    [InlineData("524946460000000057454250", "image/webp")]
    public async Task ImageProxy_AcceptsOnlySupportedMagicBytes(string hex, string contentType)
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var content = new ByteArrayContent(Convert.FromHexString(hex));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal(contentType, file.ContentType);
    }

    [Theory]
    [InlineData("89504E47")]
    [InlineData("474946")]
    public async Task ImageProxy_RejectsTruncatedMagicBytes(string hex)
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var content = new ByteArrayContent(Convert.FromHexString(hex));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request)));
        using var client = new HttpClientScope(handler);

        var (result, headers) = await GetImageWithHeaders(PublicImage);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/octet-stream", file.ContentType);
        Assert.Equal("attachment", headers["Content-Disposition"].ToString());
        Assert.Equal("nosniff", headers["X-Content-Type-Options"].ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/html")]
    [InlineData("image/bmp")]
    public async Task ImageProxy_ServesUnknownContentAsAttachment(string? declaredType)
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("<html>unknown</html>"));
        if (declaredType != null)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue(declaredType);
        }

        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request)));
        using var client = new HttpClientScope(handler);

        var (result, headers) = await GetImageWithHeaders(PublicImage);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/octet-stream", file.ContentType);
        Assert.Equal("attachment", headers["Content-Disposition"].ToString());
        Assert.Equal("nosniff", headers["X-Content-Type-Options"].ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImageProxy_RejectsSvg(bool declareSvgType)
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"));
        if (declareSvgType)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue("image/svg+xml");
        }

        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status415UnsupportedMediaType, status.StatusCode);
    }

    [Fact]
    public async Task ImageProxy_RejectsSvgAfterLongXmlPreamble()
    {
        using var config = new ConfigurationScope(new[] { "93.184.216.34=https://referer.test/" });
        var svg = new string(' ', 2048) + "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>";
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(svg));
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, content, request)));
        using var client = new HttpClientScope(handler);

        var result = await GetImage(PublicImage);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status415UnsupportedMediaType, status.StatusCode);
    }

    [Fact]
    public async Task IsUrlLoadable_ReturnsFalseForNetworkFailure()
    {
        using var config = new ConfigurationScope(Array.Empty<string>());
        using var handler = new DelegateHandler((_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("offline")));
        using var client = new HttpClientScope(handler);

        Assert.False(await HTTP.IsUrlLoadable(PublicImage, CancellationToken.None));
    }

    [Fact]
    public async Task IsUrlLoadable_ReturnsFalseForTimeout()
    {
        using var config = new ConfigurationScope(Array.Empty<string>());
        using var handler = new DelegateHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        });
        using var client = new HttpClientScope(handler, TimeSpan.FromMilliseconds(50));

        Assert.False(await HTTP.IsUrlLoadable(PublicImage, CancellationToken.None));
    }

    [Fact]
    public async Task IsUrlLoadable_PropagatesCallerCancellation()
    {
        using var config = new ConfigurationScope(Array.Empty<string>());
        using var handler = new DelegateHandler((_, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK)));
        using var client = new HttpClientScope(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HTTP.IsUrlLoadable(PublicImage, cancellation.Token));
    }

    [Fact]
    public async Task Request_PropagatesCallerCancellation()
    {
        using var handler = new DelegateHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        });
        using var client = new HttpClientScope(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HTTP.Request("https://example.com/", cancellation.Token));
    }

    [Fact]
    public async Task Request_ReportsTimeoutInsteadOfReturningEmptyResponse()
    {
        using var handler = new DelegateHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        });
        using var client = new HttpClientScope(handler, TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAsync<TimeoutException>(() => HTTP.Request("https://example.com/", CancellationToken.None));
    }

    [Fact]
    public async Task Request_PropagatesNetworkFailure()
    {
        var failure = new HttpRequestException("offline");
        using var handler = new DelegateHandler((_, _) => Task.FromException<HttpResponseMessage>(failure));
        using var client = new HttpClientScope(handler);

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => HTTP.Request("https://example.com/", CancellationToken.None));

        Assert.Same(failure, thrown);
    }

    [Fact]
    public async Task Request_BuffersContentOnceAndDisposesResponse()
    {
        using var stream = new TrackingStream(Encoding.UTF8.GetBytes("hello"));
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, new StreamContent(stream), request)));
        using var client = new HttpClientScope(handler);

        var response = await HTTP.Request("https://example.com/", CancellationToken.None);
        using var reader = new StreamReader(response.ContentStream);

        Assert.Equal("hello", response.Content);
        Assert.Equal("hello", reader.ReadToEnd());
        Assert.True(Assert.IsType<TrackingResponse>(handler.LastResponse).IsDisposed);
    }

    [Fact]
    public async Task Request_DisposesRequestContent()
    {
        using var content = new TrackingContent("{}");
        using var handler = new DelegateHandler((request, _) => Task.FromResult<HttpResponseMessage>(ImageResponse(HttpStatusCode.OK, request: request)));
        using var client = new HttpClientScope(handler);

        _ = await HTTP.Request("https://example.com/", HttpMethod.Post, content, CancellationToken.None);

        Assert.True(content.IsDisposed);
    }

    private static async Task<IActionResult> GetImage(string url)
    {
        var (result, _) = await GetImageWithHeaders(url);
        return result;
    }

    private static async Task<(IActionResult Result, Microsoft.AspNetCore.Http.IHeaderDictionary Headers)> GetImageWithHeaders(string url)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var controller = new ImageProxyController
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = context,
            },
        };

        var result = await controller.GetImage(ImageProxyUrl.Encode(url), CancellationToken.None);
        return (result, context.Response.Headers);
    }

    private static TrackingResponse ImageResponse(HttpStatusCode status, HttpContent? content = null, HttpRequestMessage? request = null)
        => new(status)
        {
            RequestMessage = request ?? new HttpRequestMessage(HttpMethod.Get, PublicImage),
            Content = content ?? new ByteArrayContent(new byte[] { 0xFF, 0xD8, 0xFF, 0x00 }),
        };

    private static HttpResponseMessage Redirect(HttpRequestMessage request, string location)
    {
        var response = ImageResponse(HttpStatusCode.Found, request: request);
        response.Headers.Location = new Uri(location, UriKind.Absolute);
        return response;
    }

    private sealed class ConfigurationScope : IDisposable
    {
        private readonly List<string>? previousRules;
        private readonly bool previousDisableAnalytics;
        private readonly string previousFlareSolverrUrl;
        private readonly bool previousProxyEnable;
        private readonly string previousProxyHost;
        private readonly int previousProxyPort;
        private readonly bool previousAllowFakeIpDns;

        public ConfigurationScope(IEnumerable<string> rules, Action<PluginConfiguration>? configure = null)
        {
            TestInitializer.Init();
            var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
            previousRules = configuration.ImageReferers;
            previousDisableAnalytics = configuration.DisableAnalytics;
            previousFlareSolverrUrl = configuration.FlareSolverrURL;
            previousProxyEnable = configuration.ProxyEnable;
            previousProxyHost = configuration.ProxyHost;
            previousProxyPort = configuration.ProxyPort;
            previousAllowFakeIpDns = configuration.AllowFakeIpDns;
            configuration.ImageReferers = rules.ToList();
            configuration.DisableAnalytics = true;
            configure?.Invoke(configuration);
        }

        public void Dispose()
        {
            var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
            configuration.ImageReferers = previousRules;
            configuration.DisableAnalytics = previousDisableAnalytics;
            configuration.FlareSolverrURL = previousFlareSolverrUrl;
            configuration.ProxyEnable = previousProxyEnable;
            configuration.ProxyHost = previousProxyHost;
            configuration.ProxyPort = previousProxyPort;
            configuration.AllowFakeIpDns = previousAllowFakeIpDns;
        }
    }

    private sealed class HttpClientScope : IDisposable
    {
        private readonly Dictionary<string, object?> previous = new();

        public HttpClientScope(HttpMessageHandler handler, TimeSpan? timeout = null)
        {
            foreach (var name in new[] { "Http", "ImageProxyClient" })
            {
                var property = typeof(HTTP).GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic);
                if (property == null)
                {
                    continue;
                }

                previous[name] = property.GetValue(null);
                property.SetValue(null, new HttpClient(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(5) });
            }
        }

        public void Dispose()
        {
            foreach (var pair in previous)
            {
                var property = typeof(HTTP).GetProperty(pair.Key, BindingFlags.Static | BindingFlags.NonPublic)!;
                var client = (HttpClient?)property.GetValue(null);
                property.SetValue(null, pair.Value);
                client?.Dispose();
            }
        }
    }

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;

        public DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        {
            this.send = send;
        }

        public int CallCount { get; private set; }

        public HttpResponseMessage? LastResponse { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastResponse = await this.send(request, cancellationToken);
            return LastResponse;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                LastResponse?.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class TrackingResponse : HttpResponseMessage
    {
        public TrackingResponse(HttpStatusCode statusCode)
            : base(statusCode)
        {
        }

        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class TrackingContent : StringContent
    {
        public TrackingContent(string value)
            : base(value)
        {
        }

        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class TrackingStream : MemoryStream
    {
        public TrackingStream(byte[] bytes)
            : base(bytes)
        {
        }
    }

    private sealed class NonSeekableStream : MemoryStream
    {
        public NonSeekableStream(byte[] bytes)
            : base(bytes)
        {
        }

        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
