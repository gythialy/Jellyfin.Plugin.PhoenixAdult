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

        static HTTP()
        {
            var configuration = Plugin.Instance.Configuration;
            if (!string.IsNullOrEmpty(configuration.FlareSolverrURL))
            {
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

            if (!configuration.DisableCaching)
            {
                Logger.Debug("Caching Enabled");
                CacheHandler = new InMemoryCacheHandler(HttpHandler, CacheExpirationProvider.CreateSimple(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5)));
            }
            else
            {
                Logger.Debug("Caching Disabled");
            }

            if (CloudflareHandler != null)
            {
                CloudflareHandler.InnerHandler = CacheHandler != null ? (HttpMessageHandler)CacheHandler : HttpHandler;
                Http = new HttpClient(CloudflareHandler);
            }
            else
            {
                Http = new HttpClient(CacheHandler != null ? (HttpMessageHandler)CacheHandler : HttpHandler);
            }

            // The anonymous image path must see every redirect and never use ClearanceHandler's
            // synchronous response pre-read or independent FlareSolverr fetch path.
            ImageProxyClient = CreateImageProxyClient(ImageProxyHandler);

            Http.Timeout = TimeSpan.FromSeconds(DefaultTimeoutSeconds);
        }

        internal static IWebProxy ProxyInternal => Proxy;

        private static ClearanceHandler CloudflareHandler { get; set; }

        private static CookieContainer CookieContainer { get; } = new CookieContainer();

        private static IWebProxy Proxy { get; set; }

        private static HttpClientHandler HttpHandler { get; set; }

        private static SocketsHttpHandler ImageProxyHandler { get; set; }

        private static InMemoryCacheHandler CacheHandler { get; set; }

        private static HttpClient Http { get; set; }

        private static HttpClient ImageProxyClient { get; set; }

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

            for (var redirectCount = 0; ; redirectCount++)
            {
                if (options?.ValidateUrl != null)
                {
                    await options.ValidateUrl(currentUri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
                }

                var request = new HttpRequestMessage(method, currentUri);
                using (request)
                {
                    request.Headers.TryAddWithoutValidation("User-Agent", GetUserAgent());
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
