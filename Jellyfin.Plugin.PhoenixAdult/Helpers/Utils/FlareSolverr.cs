using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Generic client for FlareSolverr (https://github.com/FlareSolverr/FlareSolverr).
    /// </summary>
    /// <remarks>
    /// Some sites (e.g. the Vixen Media Group / NetworkStrike3 network) protect their APIs with
    /// Cloudflare that blocks plain HTTP clients based on the TLS fingerprint -- cookies alone are
    /// not enough, so FlareSolverrSharp's ClearanceHandler cannot pass them. The only way is to send
    /// the request from a real browser context. This helper does that using the patched FlareSolverr
    /// "contentType: json" mode (see the patches/ folder) which issues a same-origin fetch() from the
    /// browser, carrying a real browser fingerprint AND custom headers (e.g. Apollo CSRF preflight).
    /// </remarks>
    internal static class FlareSolverr
    {
        // FlareSolverr sessions are browser instances: concurrent requests on the same session are not safe.
        // A small pool lets unrelated hosts solve in parallel instead of queueing behind one browser.
        private const int SessionPoolSize = 3;

        private const int MaxTimeoutSeconds = 30;
        private const int WarmupTimeoutSeconds = 20;

        private static readonly string[] SessionIds = { "phoenix-adult-1", "phoenix-adult-2", "phoenix-adult-3" };

        private static readonly HttpClient Http = HTTP.CreateClient(TimeSpan.FromSeconds(MaxTimeoutSeconds + 30));

        // One semaphore per session: callers spread over the pool instead of one global queue.
        private static readonly SemaphoreSlim[] Pool =
        {
            new SemaphoreSlim(1, 1), new SemaphoreSlim(1, 1), new SemaphoreSlim(1, 1),
        };

        // Session creation and host warm-up are per session, not per process.
        private static readonly bool[] SessionCreated = new bool[SessionPoolSize];

        // Hosts whose session is already warmed up (a plain GET so the browser context is
        // established on the target origin and Cloudflare is passed).
        private static readonly HashSet<string>[] WarmedHosts =
        {
            new HashSet<string>(), new HashSet<string>(), new HashSet<string>(),
        };

        private static int nextSlot;

        public static bool IsConfigured
            => !string.IsNullOrWhiteSpace(Plugin.Instance.Configuration.FlareSolverrURL);

        /// <summary>
        /// POST a JSON body from FlareSolverr's browser context.
        /// </summary>
        /// <param name="url">Target URL.</param>
        /// <param name="jsonBody">Raw JSON request body.</param>
        /// <param name="headers">Optional extra headers (e.g. CSRF preflight headers).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The parsed JSON response body, or <c>null</c> when FlareSolverr is not configured
        /// or the response was not successful JSON.</returns>
        /// <exception cref="Exception">Thrown when FlareSolverr itself fails (after one retry).</exception>
        public static async Task<JObject> PostJson(string url, string jsonBody, IDictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
            {
                return null;
            }

            var flareSolverrUrl = Plugin.Instance.Configuration.FlareSolverrURL.TrimEnd('/');
            var host = new Uri(url).Host;

            var slot = NextSlot();
            await Pool[slot].WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Try up to twice: once directly, and once more after re-warming the session
                // (a FlareSolverr restart drops sessions, so the first call may fail).
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        await EnsureSession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);
                        await EnsureWarmed(flareSolverrUrl, slot, host, cancellationToken).ConfigureAwait(false);

                        var request = new JObject
                        {
                            ["cmd"] = "request.post",
                            ["url"] = url,
                            ["postData"] = jsonBody,
                            ["contentType"] = "json",
                            ["headers"] = HeadersToJObject(headers),
                            ["session"] = SessionIds[slot],
                            ["maxTimeout"] = MaxTimeoutSeconds * 1000,
                        };

                        var result = await SendCommand(flareSolverrUrl, request, cancellationToken).ConfigureAwait(false);
                        return ParseResponse(result);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"FlareSolverr attempt {attempt + 1} failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                        WarmedHosts[slot].Remove(host);
                        await DestroySession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);
                        if (attempt == 1)
                        {
                            throw;
                        }
                    }
                }
            }
            finally
            {
                Pool[slot].Release();
            }

            return null;
        }

        /// <summary>
        /// GET a URL from FlareSolverr's browser context and parse the JSON response body.
        /// </summary>
        /// <param name="url">Target URL.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The parsed JSON response body, or <c>null</c> when FlareSolverr is not configured
        /// or the response was not successful JSON.</returns>
        /// <exception cref="Exception">Thrown when FlareSolverr itself fails (after one retry).</exception>
        public static async Task<JObject> GetJson(string url, CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
            {
                return null;
            }

            var flareSolverrUrl = Plugin.Instance.Configuration.FlareSolverrURL.TrimEnd('/');
            var host = new Uri(url).Host;

            var slot = NextSlot();
            await Pool[slot].WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        await EnsureSession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);

                        // No warm-up: some home pages crash the tab with a Cloudflare challenge
                        // while the API path still works.
                        // v2+ ignores headers unless contentType=json, so they are not sent.
                        var request = new JObject
                        {
                            ["cmd"] = "request.get",
                            ["url"] = url,
                            ["session"] = SessionIds[slot],
                            ["maxTimeout"] = MaxTimeoutSeconds * 1000,
                        };

                        var result = await SendCommand(flareSolverrUrl, request, cancellationToken).ConfigureAwait(false);
                        return ParseResponse(result);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"FlareSolverr attempt {attempt + 1} failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                        WarmedHosts[slot].Remove(host);
                        await DestroySession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);
                        if (attempt == 1)
                        {
                            throw;
                        }
                    }
                }
            }
            finally
            {
                Pool[slot].Release();
            }

            return null;
        }

        /// <summary>
        /// GET a URL from FlareSolverr's browser context and return the raw response body.
        /// </summary>
        /// <param name="url">Target URL.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The raw HTML/text response body, or <c>null</c> when FlareSolverr is not configured
        /// or the response was not successful.</returns>
        /// <exception cref="Exception">Thrown when FlareSolverr itself fails (after one retry).</exception>
        public static async Task<string> GetHtml(string url, CancellationToken cancellationToken = default)
        {
            var solution = await GetSolution(url, cancellationToken).ConfigureAwait(false);
            var response = (string)solution?["response"];
            if (string.IsNullOrEmpty(response))
            {
                Logger.Error($"FlareSolverr empty response for '{LogRedaction.SanitizeUrl(url)}'");
                return null;
            }

            return response;
        }

        /// <summary>
        /// Cookies from the browser context (set when a challenge passes),
        /// for APIs that need one (e.g. aylo's instance_token).
        /// </summary>
        public static async Task<IReadOnlyDictionary<string, string>> GetCookies(string url, CancellationToken cancellationToken = default)
        {
            var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var solution = await GetSolution(url, cancellationToken).ConfigureAwait(false);
            if (solution?["cookies"] is JArray list)
            {
                foreach (var item in list)
                {
                    var name = (string)item["name"];
                    var value = (string)item["value"];
                    if (!string.IsNullOrEmpty(name) && value != null)
                    {
                        cookies[name] = value;
                    }
                }
            }

            return cookies;
        }

        /// <summary>
        /// Whether the target page's HTTP status, as reported in <c>solution.status</c>, counts as a
        /// usable response.
        /// </summary>
        /// <param name="status">The status value reported by the solver.</param>
        /// <returns><c>true</c> for any 2xx and for 304.</returns>
        /// <remarks>
        /// TRAWL (a FlareSolverr-compatible server) answers a repeated GET with 304 while still
        /// filling the response body, so 304 carries the same content as 200.
        /// </remarks>
        internal static bool IsSuccessStatus(int status)
            => (status >= 200 && status < 300) || status == 304;

        private static async Task<JObject> GetSolution(string url, CancellationToken cancellationToken)
        {
            if (!IsConfigured)
            {
                return null;
            }

            var flareSolverrUrl = Plugin.Instance.Configuration.FlareSolverrURL.TrimEnd('/');
            var host = new Uri(url).Host;

            var slot = NextSlot();
            await Pool[slot].WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        await EnsureSession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);

                        var request = new JObject
                        {
                            ["cmd"] = "request.get",
                            ["url"] = url,
                            ["session"] = SessionIds[slot],
                            ["maxTimeout"] = MaxTimeoutSeconds * 1000,
                        };

                        var result = await SendCommand(flareSolverrUrl, request, cancellationToken).ConfigureAwait(false);
                        return (JObject)result?["solution"];
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"FlareSolverr attempt {attempt + 1} failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                        WarmedHosts[slot].Remove(host);
                        await DestroySession(flareSolverrUrl, slot, cancellationToken).ConfigureAwait(false);
                        if (attempt == 1)
                        {
                            throw;
                        }
                    }
                }
            }
            finally
            {
                Pool[slot].Release();
            }

            return null;
        }

        private static int NextSlot() => (int)((uint)Interlocked.Increment(ref nextSlot) % SessionPoolSize);

        private static async Task EnsureSession(string flareSolverrUrl, int slot, CancellationToken cancellationToken)
        {
            if (SessionCreated[slot])
            {
                return;
            }

            var sessionId = SessionIds[slot];
            var create = new JObject
            {
                ["cmd"] = "sessions.create",
                ["session"] = sessionId,
            };

            // A session that already exists is an error response, not a failure: reuse it.
            try
            {
                await SendCommand(flareSolverrUrl, create, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!(e is OperationCanceledException)
                && e.Message.Contains("already", StringComparison.OrdinalIgnoreCase))
            {
                Logger.Debug($"FlareSolverr session '{sessionId}' already exists");
            }

            SessionCreated[slot] = true;
        }

        private static async Task DestroySession(string flareSolverrUrl, int slot, CancellationToken cancellationToken)
        {
            try
            {
                var destroy = new JObject
                {
                    ["cmd"] = "sessions.destroy",
                    ["session"] = SessionIds[slot],
                };

                await SendCommand(flareSolverrUrl, destroy, cancellationToken).ConfigureAwait(false);
                SessionCreated[slot] = false;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                Logger.Error($"FlareSolverr session destroy failed: {LogRedaction.SanitizeException(e)}");
            }
        }

        private static async Task EnsureWarmed(string flareSolverrUrl, int slot, string host, CancellationToken cancellationToken)
        {
            if (WarmedHosts[slot].Contains(host))
            {
                return;
            }

            var warm = new JObject
            {
                ["cmd"] = "request.get",
                ["url"] = $"https://{host}/",
                ["session"] = SessionIds[slot],
                ["maxTimeout"] = WarmupTimeoutSeconds * 1000,
            };

            try
            {
                var result = await SendCommand(flareSolverrUrl, warm, cancellationToken).ConfigureAwait(false);
                var warmupStatus = result?["solution"]?["status"]?.Value<int>();
                if (warmupStatus.HasValue && IsSuccessStatus(warmupStatus.Value))
                {
                    WarmedHosts[slot].Add(host);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                // Warm-up only builds the site context;
                // a crash there does not block later requests.
                Logger.Warning($"FlareSolverr warmup failed for {host}: {LogRedaction.SanitizeException(e)}");
            }
        }

        private static async Task<JObject> SendCommand(string flareSolverrUrl, JObject body, CancellationToken cancellationToken)
        {
            var content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, flareSolverrUrl + "/v1")
            {
                Content = content,
            };
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(text))
            {
                // An unreachable or non-JSON FlareSolverr must surface as a normal error, not a parse crash.
                throw new Exception($"FlareSolverr returned {(int)response.StatusCode}: {LogRedaction.SanitizeText(text ?? string.Empty)}");
            }

            var json = JObject.Parse(text);
            if ((string)json["status"] != "ok")
            {
                throw new Exception($"FlareSolverr error: {LogRedaction.SanitizeText(text)}");
            }

            return json;
        }

        private static JObject ParseResponse(JObject result)
        {
            var solution = (JObject)result?["solution"];
            var httpStatus = solution?["status"]?.Value<int>() ?? 0;
            var response = (string)solution?["response"];
            if (!IsSuccessStatus(httpStatus) || string.IsNullOrEmpty(response))
            {
                Logger.Error($"FlareSolverr response status {httpStatus}; response body was not logged.");
                return null;
            }

            // Some error responses come HTML-wrapped in <pre> tags, extract the JSON inside
            var jsonText = response;
            if (response.TrimStart().StartsWith("<", StringComparison.Ordinal))
            {
                var start = response.IndexOf("<pre>", StringComparison.OrdinalIgnoreCase);
                var end = response.IndexOf("</pre>", StringComparison.OrdinalIgnoreCase);
                if (start >= 0 && end > start)
                {
                    jsonText = response.Substring(start + 5, end - start - 5);
                }
            }

            if (string.IsNullOrWhiteSpace(jsonText))
            {
                return null;
            }

            return JObject.Parse(jsonText);
        }

        private static JObject HeadersToJObject(IDictionary<string, string> headers)
        {
            var result = new JObject();
            if (headers == null)
            {
                return result;
            }

            foreach (var header in headers)
            {
                result[header.Key] = header.Value;
            }

            return result;
        }
    }
}
