using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlareSolverrSharp;
using Microsoft.Extensions.Caching.Abstractions;
using Microsoft.Extensions.Caching.InMemory;
using MihaZupan;
using PhoenixAdult.Configuration;

namespace PhoenixAdult.Helpers.Utils
{
    internal static class HTTP
    {
        private const int DefaultTimeoutSeconds = 120;
        private const int DefaultMaxRedirects = 5;
        private const int CopyBufferSize = 80 * 1024;

        private static readonly object InitLock = new object();

        private static volatile bool initialized;

        private static HttpClient http;

        private static HttpClient imageProxyClient;

        private static SocketsHttpHandler imageProxyHandler;

        // A reset can clear the field right after EnsureInitialized() saw the flag.
        private static HttpClient Reinitialize()
        {
            Reset();
            EnsureInitialized();
            return http;
        }

        private static void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }

            lock (InitLock)
            {
                if (initialized)
                {
                    return;
                }

                Initialize(Plugin.Instance.Configuration);
                initialized = true;
            }
        }

        private static void Initialize(PluginConfiguration configuration)
        {
            Clearance = null;
            CloudflareHandler = null;
            CacheHandler = null;
            if (!string.IsNullOrEmpty(configuration.FlareSolverrURL))
            {
                // ClearanceHandler lives in the FlareSolverrSharp package and only reads solution.cookies
                // (plus the /v1 transport status), never solution.status, so a solver answering 304 needs
                // no workaround on this path.
                CloudflareHandler = new ClearanceHandler(configuration.FlareSolverrURL)
                {
                    MaxTimeout = (int)TimeSpan.FromSeconds(DefaultTimeoutSeconds).TotalMilliseconds,
                };
            }

            Proxy = CreateProxy(configuration);
            string clearanceProxyUrl = null;
            if (Proxy != null)
            {
                Logger.Info("Proxy Enabled");
                if (string.IsNullOrEmpty(configuration.ProxyLogin) || string.IsNullOrEmpty(configuration.ProxyPassword))
                {
                    clearanceProxyUrl = new UriBuilder("socks5", configuration.ProxyHost, configuration.ProxyPort).Uri.ToString();
                    if (CloudflareHandler != null)
                    {
                        CloudflareHandler.ProxyUrl = clearanceProxyUrl;
                    }
                }
            }

            HttpHandler = CreateHttpHandler(configuration, CookieContainer, Proxy, allowAutoRedirect: true);
            ImageProxyHandler = CreateImageProxyHandler(configuration, CookieContainer);

            HttpMessageHandler transport = HttpHandler;
            if (CloudflareHandler != null)
            {
                CloudflareHandler.InnerHandler = HttpHandler;
                Clearance = new ClearanceRouter(CloudflareHandler, HttpHandler);
                transport = Clearance;
            }

            if (!configuration.DisableCaching)
            {
                Logger.Debug("Caching Enabled");

                // Cache sits outside the clearance handler: a challenge response handed to the
                // retry that follows a solve never clears (a solver answering in seconds loses
                // against the ten seconds a 4xx stays cached).
                CacheHandler = new InMemoryCacheHandler(transport, CacheExpirationProvider.CreateSimple(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5)));
                transport = CacheHandler;
            }
            else
            {
                Logger.Debug("Caching Disabled");
            }

            http = new HttpClient(transport);

            // The anonymous image path must see every redirect and never use ClearanceHandler's
            // synchronous response pre-read or independent FlareSolverr fetch path.
            imageProxyClient = CreateImageProxyClient(imageProxyHandler);

            http.Timeout = TimeSpan.FromSeconds(DefaultTimeoutSeconds);
        }

        /// <summary>
        /// Rebuild the clients from the current configuration (proxy, FlareSolverr, caching)
        /// instead of requiring a server restart.
        /// </summary>
        internal static void Reset()
        {
            HttpClient oldHttp, oldImageClient;
            HttpMessageHandler[] oldHandlers;
            lock (InitLock)
            {
                // Swap the references out first: a concurrent caller sees null and re-initialises
                // instead of a half-disposed client.
                oldHttp = http;
                oldImageClient = imageProxyClient;
                oldHandlers = new HttpMessageHandler[] { HttpHandler, imageProxyHandler, CacheHandler, CloudflareHandler, Clearance };
                http = null;
                imageProxyClient = null;
                HttpHandler = null;
                imageProxyHandler = null;
                CacheHandler = null;
                CloudflareHandler = null;
                Clearance = null;
                Proxy = null;
                initialized = false;
            }

            // Dispose outside the lock; each client also owns part of the handler chain,
            // and disposing a handler twice is safe for the BCL handlers.
            oldHttp?.Dispose();
            oldImageClient?.Dispose();
            foreach (var handler in oldHandlers)
            {
                handler?.Dispose();
            }
        }

        /// <summary>The main client; tests replace it to replay recorded traffic.</summary>
        internal static HttpClient Client
        {
            get => Http;
            set => Http = value;
        }

        // Test hook: a handler that wraps every outbound message (recording/replay in the test project).
        internal static HttpMessageHandler Interceptor { get; set; }

        /// <summary>
        /// A client for code that needs its own (search, captcha, FlareSolverr), sharing the
        /// process handler so tests can replay recorded traffic.
        /// </summary>
        /// <returns>The client; the caller owns it.</returns>
        internal static HttpClient CreateClient(TimeSpan timeout)
        {
            // Fall back to a plain transport when nothing intercepts (production outside tests).
            var handler = CreateInterceptableHandler(new HttpClientHandler()) ?? new HttpClientHandler();
            return new HttpClient(handler)
            {
                Timeout = timeout,
            };
        }

        /// <summary>
        /// Wrap a handler so requests pass through <see cref="Interceptor"/> when one is installed.
        /// </summary>
        /// <param name="inner">The handler that would send the request.</param>
        /// <returns>The wrapped handler, or the original when no interceptor is set.</returns>
        internal static HttpMessageHandler CreateInterceptableHandler(HttpMessageHandler inner)
            => Interceptor == null || inner == null ? inner : new InterceptingHandler(inner, Interceptor);

        internal static IWebProxy ProxyInternal
        {
            get
            {
                EnsureInitialized();
                return Proxy;
            }
        }

        private static ClearanceHandler CloudflareHandler { get; set; }

        private static ClearanceRouter Clearance { get; set; }

        private static CookieContainer CookieContainer { get; } = new CookieContainer();

        private static IWebProxy Proxy { get; set; }

        private static HttpClientHandler HttpHandler { get; set; }

        private static SocketsHttpHandler ImageProxyHandler
        {
            get
            {
                EnsureInitialized();
                return imageProxyHandler;
            }

            set
            {
                imageProxyHandler = value;
            }
        }

        private static InMemoryCacheHandler CacheHandler { get; set; }

        // Reading the client initialises it from the current configuration, so a reset is picked up here.
        private static HttpClient Http
        {
            get
            {
                EnsureInitialized();
                return http ?? Reinitialize();
            }

            set
            {
                http = value;
            }
        }

        private static HttpClient ImageProxyClient
        {
            get
            {
                EnsureInitialized();
                return imageProxyClient ?? Reinitialize();
            }

            set
            {
                imageProxyClient = value;
            }
        }

        // Only set when the caller does not provide them.
        private static void AddBrowserNavigationHeaders(HttpRequestMessage request)
        {
            AddIfMissing(request, "Accept-Language", "en-US,en;q=0.9");
            AddIfMissing(request, "Sec-Fetch-Dest", "document");
            AddIfMissing(request, "Sec-Fetch-Mode", "navigate");
            AddIfMissing(request, "Sec-Fetch-Site", "none");
            AddIfMissing(request, "Sec-Fetch-User", "?1");
            AddIfMissing(request, "Upgrade-Insecure-Requests", "1");
        }

        private static void AddIfMissing(HttpRequestMessage request, string name, string value)
        {
            if (!request.Headers.Contains(name))
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        public static string GetUserAgent()
            => "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/110.0.0.0 Safari/537.36";

        public static Task<HTTPResponse> Request(string url, HttpMethod method, HttpContent param, IDictionary<string, string> headers, IDictionary<string, string> cookies, CancellationToken cancellationToken, params HttpStatusCode[] additionalSuccessStatusCodes)
            => RequestCore(url, method, param, headers, cookies, cancellationToken, Http, null, additionalSuccessStatusCodes);

        public static Task<HTTPResponse> Request(string url, HttpMethod method, HttpContent param, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, params HttpStatusCode[] additionalSuccessStatusCodes)
            => Request(url, method, param, headers, cookies, cancellationToken, additionalSuccessStatusCodes);

        public static Task<HTTPResponse> Request(string url, HttpMethod method, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, params HttpStatusCode[] additionalSuccessStatusCodes)
            => Request(url, method, null, headers, cookies, cancellationToken, additionalSuccessStatusCodes);

        public static Task<HTTPResponse> Request(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, long? maxResponseBytes = null)
            => RequestCore(
                url,
                null,
                null,
                headers,
                cookies,
                cancellationToken,
                Http,
                new RequestOptions { MaxResponseBytes = maxResponseBytes },
                Array.Empty<HttpStatusCode>());

        public static Task<HTTPResponse> Request(string url, CancellationToken cancellationToken, IDictionary<string, string> headers, IDictionary<string, string> cookies, params HttpStatusCode[] additionalSuccessStatusCodes)
            => RequestCore(url, null, null, headers, cookies, cancellationToken, Http, null, additionalSuccessStatusCodes);

        /// <summary>
        /// HEAD probe for an image that must load without a Referer or site cookie:
        /// the dialog loads it from the browser, which the server side cannot check.
        /// </summary>
        public static async Task<bool> IsUrlLoadable(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            try
            {
                var response = await Request(url, HttpMethod.Head, cancellationToken).ConfigureAwait(false);
                using (response)
                {
                    return response.IsOK;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Dedicated anonymous image request: no automatic redirects, public-host validation at
        /// every hop, per-hop referer headers and a bounded response body.
        /// </summary>
        internal static Task<HTTPResponse> RequestImage(string url, long maxResponseBytes, CancellationToken cancellationToken)
        {
            if (IsProxyConfigured(Plugin.Instance.Configuration))
            {
                throw new ImageProxyUnavailableException();
            }

            EnsureInitialized();

            return RequestCore(
                url,
                HttpMethod.Get,
                null,
                null,
                null,
                cancellationToken,
                ImageProxyClient,
                new RequestOptions
                {
                    ValidateUrl = ImageProxyUrl.ValidateProxyUrlAsync,
                    CreateHeaders = Helper.GetImageRefererHeaders,
                    MaxResponseBytes = maxResponseBytes,
                },
                Array.Empty<HttpStatusCode>());
        }

        internal static IWebProxy CreateProxy(PluginConfiguration configuration)
        {
            if (!IsProxyConfigured(configuration))
            {
                return null;
            }

            var proxy = new List<ProxyInfo>();
            if (string.IsNullOrEmpty(configuration.ProxyLogin) || string.IsNullOrEmpty(configuration.ProxyPassword))
            {
                proxy.Add(new ProxyInfo(configuration.ProxyHost, configuration.ProxyPort));
            }
            else
            {
                proxy.Add(new ProxyInfo(
                    configuration.ProxyHost,
                    configuration.ProxyPort,
                    configuration.ProxyLogin,
                    configuration.ProxyPassword));
            }

            return new HttpToSocks5Proxy(proxy.ToArray());
        }

        internal static HttpClientHandler CreateHttpHandler(PluginConfiguration configuration, CookieContainer cookieContainer, IWebProxy proxy, bool allowAutoRedirect)
            => new HttpClientHandler
            {
                AllowAutoRedirect = allowAutoRedirect,
                CookieContainer = cookieContainer,
                Proxy = proxy,
                ServerCertificateCustomValidationCallback = configuration.DisableSSLCheck
                    ? (sender, certificate, chain, errors) => true
                    : null,
            };

        internal static SocketsHttpHandler CreateImageProxyHandler(PluginConfiguration configuration, CookieContainer cookieContainer)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                CookieContainer = cookieContainer,
                UseProxy = false,
                ConnectCallback = (context, cancellationToken) => ConnectToPublicHostAsync(context.DnsEndPoint, cancellationToken),
            };
            if (configuration.DisableSSLCheck)
            {
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
            }

            return handler;
        }

        internal static HttpClient CreateImageProxyClient(HttpMessageHandler handler)
            => new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(DefaultTimeoutSeconds),
            };

        private static bool IsProxyConfigured(PluginConfiguration configuration)
            => configuration.ProxyEnable
                && !string.IsNullOrEmpty(configuration.ProxyHost)
                && configuration.ProxyPort > 0;

        private static async ValueTask<Stream> ConnectToPublicHostAsync(DnsEndPoint endpoint, CancellationToken cancellationToken)
        {
            var address = await HttpSafety.ResolvePublicAddressAsync(endpoint.Host, cancellationToken).ConfigureAwait(false);
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        private static async Task<HTTPResponse> RequestCore(
            string url,
            HttpMethod method,
            HttpContent param,
            IDictionary<string, string> headers,
            IDictionary<string, string> cookies,
            CancellationToken cancellationToken,
            HttpClient client,
            RequestOptions options,
            HttpStatusCode[] additionalSuccessStatusCodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            method ??= HttpMethod.Get;
            var currentUri = new Uri(url, UriKind.Absolute);
            var currentContent = param;

            if (CacheHandler != null && currentUri.AbsoluteUri == Consts.DatabaseUpdateURL)
            {
                CacheHandler.InvalidateCache(currentUri);
            }

            var hasCallerUserAgent = headers != null
                && headers.Keys.Any(key => string.Equals(key, "User-Agent", StringComparison.OrdinalIgnoreCase));

            for (var redirectCount = 0; ; redirectCount++)
            {
                if (options?.ValidateUrl != null)
                {
                    await options.ValidateUrl(currentUri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
                }

                var request = new HttpRequestMessage(method, currentUri);
                using (request)
                {
                    // Some sites (r18.dev among them) challenge a browser User-Agent, so a caller that
                    // supplies one gets it sent instead of the default, and it must not be swapped
                    // for the solver's browser agent.
                    if (!hasCallerUserAgent)
                    {
                        request.Headers.TryAddWithoutValidation("User-Agent", GetUserAgent());
                    }
                    else
                    {
                        request.Options.Set(ClearanceRouter.SkipClearance, true);
                    }

                    // Look like a browser navigation: several WAFs (Cloudflare) reject
                    // requests that only carry a User-Agent.
                    AddBrowserNavigationHeaders(request);
                    if (currentContent != null)
                    {
                        request.Content = currentContent;
                        Logger.Info($"[HTTP Request] params: {LogRedaction.SanitizeBody(currentContent)}");
                    }

                    var currentHeaders = options?.CreateHeaders != null
                        ? options.CreateHeaders(currentUri.AbsoluteUri)
                        : headers;
                    if (currentHeaders != null)
                    {
                        foreach (var header in currentHeaders)
                        {
                            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                        }
                    }

                    if (cookies != null)
                    {
                        foreach (var cookie in cookies)
                        {
                            CookieContainer.Add(currentUri, new Cookie(cookie.Key, cookie.Value));
                        }
                    }

                    Logger.Info($"[HTTP Request] {method.Method} \"{LogRedaction.SanitizeUrl(currentUri.AbsoluteUri)}\"");
                    Logger.Info($"[HTTP Request] headers: {LogRedaction.SanitizeHeaders(request)}");

                    HttpResponseMessage response;
                    try
                    {
                        response = await client.SendAsync(
                            request,
                            options?.MaxResponseBytes != null ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException e)
                    {
                        throw new TimeoutException($"Request timed out for '{LogRedaction.SanitizeUrl(currentUri.AbsoluteUri)}'.", e);
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"Request error for '{LogRedaction.SanitizeUrl(currentUri.AbsoluteUri)}': {LogRedaction.SanitizeException(e)}");
                        try
                        {
                            await Analytics.Send(
                                new AnalyticsExeption
                                {
                                    Request = currentUri.AbsoluteUri,
                                    Exception = e,
                                },
                                CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception analyticsException)
                        {
                            Logger.Debug($"Analytics unavailable: {LogRedaction.SanitizeException(analyticsException)}");
                        }

                        throw;
                    }

                    using (response)
                    {
                        if (options?.ValidateUrl != null && TryGetRedirect(response, out var location))
                        {
                            if (redirectCount >= DefaultMaxRedirects)
                            {
                                throw new HttpRequestException("The image request exceeded the redirect limit.");
                            }

                            var responseUri = response.RequestMessage?.RequestUri ?? currentUri;
                            var nextUri = new Uri(responseUri, location);

                            if (IsRedirectThatDropsContent(response.StatusCode) || (response.StatusCode == HttpStatusCode.SeeOther && method != HttpMethod.Head))
                            {
                                method = method == HttpMethod.Head ? HttpMethod.Head : HttpMethod.Get;
                                currentContent = null;
                            }
                            else if (currentContent != null)
                            {
                                throw new HttpRequestException("A redirect cannot safely replay the request body.");
                            }

                            currentUri = nextUri;
                            continue;
                        }

                        return await ReadResponseAsync(response, currentUri, additionalSuccessStatusCodes, options?.MaxResponseBytes, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        private static bool TryGetRedirect(HttpResponseMessage response, out Uri location)
        {
            location = null;
            if (response.Headers.Location == null)
            {
                return false;
            }

            if (response.StatusCode != HttpStatusCode.MovedPermanently
                && response.StatusCode != HttpStatusCode.Found
                && response.StatusCode != HttpStatusCode.SeeOther
                && response.StatusCode != HttpStatusCode.TemporaryRedirect
                && (int)response.StatusCode != 308)
            {
                return false;
            }

            location = response.Headers.Location;
            return true;
        }

        private static bool IsRedirectThatDropsContent(HttpStatusCode statusCode)
            => statusCode == HttpStatusCode.MovedPermanently
                || statusCode == HttpStatusCode.Found
                || statusCode == HttpStatusCode.SeeOther;

        private static async Task<HTTPResponse> ReadResponseAsync(
            HttpResponseMessage response,
            Uri requestUri,
            HttpStatusCode[] additionalSuccessStatusCodes,
            long? maxResponseBytes,
            CancellationToken cancellationToken)
        {
            var responseUri = response.RequestMessage?.RequestUri ?? requestUri;
            var result = new HTTPResponse
            {
                ResponseUrl = responseUri,
                IsOK = response.IsSuccessStatusCode || additionalSuccessStatusCodes.Contains(response.StatusCode),
                StatusCode = response.StatusCode,
                Headers = response.Headers,
                Cookies = CookieContainer.GetCookies(responseUri).Cast<Cookie>().ToArray(),
            };

            if (response.Content == null)
            {
                return result;
            }

            result.ContentHeaders = response.Content.Headers;
            if (maxResponseBytes.HasValue && response.Content.Headers.ContentLength > maxResponseBytes.Value)
            {
                throw new InvalidDataException($"The response exceeds the {maxResponseBytes.Value}-byte limit.");
            }

            var buffer = new MemoryStream();
            try
            {
                using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                {
                    var chunk = new byte[CopyBufferSize];
                    int read;
                    while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        if (maxResponseBytes.HasValue && buffer.Length + read > maxResponseBytes.Value)
                        {
                            throw new InvalidDataException($"The response exceeds the {maxResponseBytes.Value}-byte limit.");
                        }

                        buffer.Write(chunk, 0, read);
                    }
                }

                buffer.Position = 0;
                var encoding = GetContentEncoding(response.Content.Headers.ContentType?.CharSet);
                using (var reader = new StreamReader(buffer, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true))
                {
                    result.Content = reader.ReadToEnd();
                }

                buffer.Position = 0;
                result.ContentStream = buffer;
                return result;
            }
            catch
            {
                buffer.Dispose();
                throw;
            }
        }

        private static Encoding GetContentEncoding(string charSet)
        {
            if (!string.IsNullOrWhiteSpace(charSet))
            {
                try
                {
                    return Encoding.GetEncoding(charSet.Trim('"'));
                }
                catch (ArgumentException)
                {
                }
            }

            return Encoding.UTF8;
        }

        internal sealed class HTTPResponse : IDisposable
        {
            public Uri ResponseUrl { get; set; }

            public string Content { get; set; }

            public Stream ContentStream { get; set; }

            public bool IsOK { get; set; }

            public HttpStatusCode StatusCode { get; set; }

            public IEnumerable<Cookie> Cookies { get; set; }

            public HttpResponseHeaders Headers { get; set; }

            public HttpContentHeaders ContentHeaders { get; set; }

            public void Dispose()
            {
                this.ContentStream?.Dispose();
            }
        }

        private sealed class InterceptingHandler : HttpMessageHandler
        {
            private readonly HttpMessageInvoker interceptor;

            public InterceptingHandler(HttpMessageHandler inner, HttpMessageHandler interceptor)
            {
                // The interceptor owns the whole exchange in test mode (it never touches the network);
                // inner is kept so its lifetime stays with the caller.
                _ = inner;
                this.interceptor = new HttpMessageInvoker(interceptor, disposeHandler: false);
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return this.interceptor.SendAsync(request, cancellationToken);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    this.interceptor.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private sealed class RequestOptions
        {
            internal Func<string, CancellationToken, Task> ValidateUrl { get; set; }

            internal Func<string, IDictionary<string, string>> CreateHeaders { get; set; }

            internal long? MaxResponseBytes { get; set; }
        }
    }

    internal sealed class ImageProxyUnavailableException : Exception
    {
        public ImageProxyUnavailableException()
            : base("The anonymous image proxy cannot safely pin destinations while an outbound proxy is configured.")
        {
        }
    }
}
