using System.Net;
using System.Net.Http;
using System.Text;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// HttpMessageHandler that either records every exchange into a cassette or replays it.
/// Replay returns 404 for an unrecorded URL, so a new request in the code under test shows up
/// as a missing fixture instead of silently hitting the network.
/// </summary>
internal sealed class CassetteHandler : HttpMessageHandler
{
    private readonly string caseId;
    private readonly List<CassetteEntry> recorded = new();
    private readonly Dictionary<string, Queue<CassetteEntry>> replay;
    private readonly bool recording;

    private CassetteHandler(string caseId, Cassette? cassette, bool recording)
    {
        this.caseId = caseId;
        this.recording = recording;
        this.replay = new Dictionary<string, Queue<CassetteEntry>>(StringComparer.Ordinal);
        if (cassette != null)
        {
            foreach (var entry in cassette.Responses)
            {
                if (!this.replay.TryGetValue(entry.Url, out var queue))
                {
                    queue = new Queue<CassetteEntry>();
                    this.replay[entry.Url] = queue;
                }

                queue.Enqueue(entry);
            }
        }
    }

    /// <summary>Requests issued during this run, in order.</summary>
    public List<string> Requests { get; } = new();

    /// <summary>URLs requested more times than recorded (replay only).</summary>
    public List<string> UnmatchedRequests { get; } = new();

    public static CassetteHandler Record(string caseId) => new(caseId, null, recording: true);

    public static CassetteHandler Replay(string caseId, Cassette cassette) => new(caseId, cassette, recording: false);

    /// <summary>The recorded exchanges of this run (record mode only).</summary>
    public List<CassetteEntry> Recorded => this.recorded;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        Requests.Add(url);

        if (this.recording)
        {
            var response = await SendRealAsync(request, cancellationToken).ConfigureAwait(false);
            var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            this.recorded.Add(new CassetteEntry
            {
                Url = url,
                Status = (int)response.StatusCode,
                ContentType = response.Content?.Headers.ContentType?.ToString(),
                Headers = CollectHeaders(response),
                Body = body,
            });

            // Keep the original response usable: the body was consumed above.
            response.Content = new StringContent(body, Encoding.UTF8, response.Content?.Headers.ContentType?.MediaType ?? "text/plain");
            return response;
        }

        if (this.replay.TryGetValue(url, out var queue) && queue.Count > 0)
        {
            var entry = queue.Dequeue();
            var message = new HttpResponseMessage((HttpStatusCode)entry.Status)
            {
                Content = new StringContent(entry.Body, Encoding.UTF8, MediaType(entry.ContentType)),
                RequestMessage = request,
            };
            foreach (var header in entry.Headers)
            {
                if (header.Key.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    message.Headers.Location = new Uri(header.Value[0], UriKind.RelativeOrAbsolute);
                }
                else
                {
                    message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            return message;
        }

        this.UnmatchedRequests.Add(url);
        return new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(string.Empty),
            RequestMessage = request,
        };
    }

    private static async Task<HttpResponseMessage> SendRealAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
        if (!request.Headers.Contains("User-Agent"))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/110.0.0.0 Safari/537.36");
        }

        foreach (var header in request.Headers)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        }

        using var copy = new HttpRequestMessage(request.Method, request.RequestUri);
        return await client.SendAsync(copy, cancellationToken).ConfigureAwait(false);
    }

    private static Dictionary<string, string[]> CollectHeaders(HttpResponseMessage response)
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (response.Headers.Location != null)
        {
            headers["Location"] = new[] { response.Headers.Location.ToString() };
        }

        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            headers["Set-Cookie"] = cookies.ToArray();
        }

        return headers;
    }

    private static string MediaType(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
        {
            return "text/plain";
        }

        var semicolon = contentType.IndexOf(';');
        return semicolon < 0 ? contentType : contentType.Substring(0, semicolon).Trim();
    }
}
