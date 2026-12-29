using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using Newtonsoft.Json.Linq;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Fetch entry point: direct request first, FlareSolverr on a Cloudflare challenge.
    /// </summary>
    internal static class Fetcher
    {
        private const string HtmlAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

        private static readonly string[] CloudflareMarkers =
        {
            "Just a moment...",
            "cf-browser-verification",
            "cf-chl-",
            "challenge-platform",
            "Enable JavaScript and cookies to continue",
        };

        /// <summary>
        /// Fetch a page as HTML: direct request first, FlareSolverr on a Cloudflare challenge.
        /// This is the only page entry point sites should call.
        /// </summary>
        /// <param name="url">Page URL.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="headers">Extra request headers.</param>
        /// <param name="cookies">Cookies to send.</param>
        /// <param name="additionalSuccessStatusCodes">Status codes to treat as success (redirect pages with a body).</param>
        /// <returns>The parsed document; an empty document when nothing could be fetched.</returns>
        public static async Task<HtmlNode> Html(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, params HttpStatusCode[] additionalSuccessStatusCodes)
        {
            HtmlNode html;
            bool isOk;
            try
            {
                (html, _, isOk) = await HTML.ElementFromURLWithStatus(url, cancellationToken, WithHtmlAccept(headers), cookies, additionalSuccessStatusCodes).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // E.g. ClearanceHandler rejecting FlareSolverr's cookies: try FlareSolverr directly below
                // instead of failing the whole page.
                Logger.Warning($"Direct request failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                html = new HtmlDocument().DocumentNode;
                isOk = false;
            }

            var text = GetHtmlText(html);

            // Direct request failed or hit the challenge: use FlareSolverr.
            // A Cloudflare edge error (520-524) also qualifies: it comes with a tiny body
            // ("error code: 520") that no challenge marker matches.
            if (!isOk || string.IsNullOrEmpty(text) || IsCloudflareChallenge(text))
            {
                var solved = await SafeFlareSolverr(url, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(solved) && !IsCloudflareChallenge(solved))
                {
                    return HTML.ElementFromString(solved);
                }
            }

            return html;
        }

        public static async Task<string> Text(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null)
        {
            string content = null;
            try
            {
                using var http = await HTTP.Request(url, cancellationToken, headers, cookies).ConfigureAwait(false);
                if (http.IsOK && !IsCloudflareChallenge(http.Content))
                {
                    return http.Content;
                }

                content = http.Content;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                // A challenge handler failure must not hide the API's own answer, if any.
                Logger.Warning($"Request failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
            }

            var solved = await SafeFlareSolverr(url, cancellationToken).ConfigureAwait(false);
            return !string.IsNullOrEmpty(solved) ? solved : content;
        }

        public static async Task<JObject> Json(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null)
        {
            var text = await Text(url, cancellationToken, headers, cookies).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                return JObject.Parse(text);
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                return null;
            }
        }

        // A challenge page always carries Cloudflare's interstitial script; a normal page can
        // mention "challenge-platform" in its own scripts, so one marker is not enough.
        // Real interstitials measured between 5 KB and 27 KB, so no length cut-off is used.
        private static readonly string[] ChallengeScriptMarkers = { "__cf_chl", "cf_chl_opt", "cf-chl-" };

        public static bool IsCloudflareChallenge(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            var hasMarker = CloudflareMarkers.Any(m => content.Contains(m, StringComparison.OrdinalIgnoreCase));
            if (!hasMarker)
            {
                return false;
            }

            return ChallengeScriptMarkers.Any(m => content.Contains(m, StringComparison.OrdinalIgnoreCase))
                || !content.Contains("<body", StringComparison.OrdinalIgnoreCase);
        }

        private static IDictionary<string, string> WithHtmlAccept(IDictionary<string, string> headers)
        {
            var result = new Dictionary<string, string>(headers ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            if (!result.ContainsKey("Accept"))
            {
                result.Add("Accept", HtmlAccept);
            }

            return result;
        }

        private static string GetHtmlText(HtmlNode node)
        {
            if (node == null)
            {
                return null;
            }

            try
            {
                return node.OuterHtml;
            }
            catch (Exception)
            {
                // HtmlAgilityPack returns a detached node for non-200 responses; OuterHtml throws on it.
                try
                {
                    return node.InnerHtml;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        // One challenge per host at a time, its page shared by the callers that wait for it.
        // Without this, several Jellyfin requests queued on FlareSolverr's global lock and each
        // waited for the others' challenges.
        private static readonly ConcurrentDictionary<string, Lazy<Task<(string Page, DateTime ExpiresUtc)>>> ChallengeCache = new(StringComparer.OrdinalIgnoreCase);

        private static readonly TimeSpan ChallengeTtl = TimeSpan.FromMinutes(10);

        private static async Task<string> SafeFlareSolverr(string url, CancellationToken cancellationToken)
        {
            try
            {
                var host = new Uri(url).Host;
                var entry = ChallengeCache.GetOrAdd(host, _ => new Lazy<Task<(string Page, DateTime ExpiresUtc)>>(
                    async () =>
                    {
                        // Not tied to one caller's token: everyone waiting shares this result.
                        var page = await SolveOnce(host, url, CancellationToken.None).ConfigureAwait(false);
                        return (page, DateTime.UtcNow.Add(ChallengeTtl));
                    }));

                (string Page, DateTime ExpiresUtc) result;
                try
                {
                    // Waiting honours the caller's token: the shared solve runs on (the cache keeps it
                    // for the next caller), but this caller stops at its own timeout instead of
                    // hanging on someone else's challenge.
                    result = await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // A failed solve must not be cached: the next caller retries.
                    ChallengeCache.TryRemove(host, out _);
                    throw;
                }

                if (result.ExpiresUtc <= DateTime.UtcNow || string.IsNullOrEmpty(result.Page))
                {
                    ChallengeCache.TryRemove(host, out _);
                    return null;
                }

                return result.Page;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException e)
            {
                throw new TimeoutException($"FlareSolverr timed out for '{LogRedaction.SanitizeUrl(url)}'.", e);
            }
            catch (Exception e)
            {
                // FlareSolverr is a best-effort bypass; a missing or broken instance must not
                // fail a request the direct path can still serve.
                Logger.Warning($"FlareSolverr failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                return null;
            }
        }

        private static async Task<string> SolveOnce(string host, string url, CancellationToken cancellationToken)
        {
            Logger.Info($"FlareSolverr solving the challenge for '{host}' once");
            return await FlareSolverr.GetHtml(url, cancellationToken).ConfigureAwait(false);
        }
    }
}
