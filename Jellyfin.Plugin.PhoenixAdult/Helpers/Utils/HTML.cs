using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;

namespace PhoenixAdult.Helpers.Utils
{
    internal static class HTML
    {
        // Only the Fetcher facade calls this; sites go through Fetcher.Html.
        internal static async Task<HtmlNode> ElementFromURL(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, params HttpStatusCode[] additionalSuccessStatusCodes)
            => (await ElementFromURLWithStatus(url, cancellationToken, headers, cookies, additionalSuccessStatusCodes).ConfigureAwait(false)).Html;

        /// <summary>
        /// Same as <see cref="ElementFromURL"/> but also reports the status, so the caller can tell a
        /// Cloudflare edge error (520-524 with a tiny body) from a real page.
        /// </summary>
        /// <param name="url">Page URL.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="headers">Extra request headers.</param>
        /// <param name="cookies">Cookies to send.</param>
        /// <param name="additionalSuccessStatusCodes">Status codes to treat as success.</param>
        /// <returns>The document and the response status.</returns>
        internal static async Task<(HtmlNode Html, HttpStatusCode Status, bool IsOK)> ElementFromURLWithStatus(string url, CancellationToken cancellationToken, IDictionary<string, string> headers = null, IDictionary<string, string> cookies = null, params HttpStatusCode[] additionalSuccessStatusCodes)
        {
            var html = new HtmlDocument().DocumentNode;
            using var http = await HTTP.Request(url, cancellationToken, headers, cookies, additionalSuccessStatusCodes).ConfigureAwait(false);
            if (http.IsOK)
            {
                html = ElementFromStream(http.ContentStream);
            }
            else
            {
                Logger.Error($"Error loading '{LogRedaction.SanitizeUrl(url)}' ({http.StatusCode})");
            }

            return (html, http.StatusCode, http.IsOK);
        }

        public static HtmlNode ElementFromString(string data)
        {
            HtmlNode html;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                html = ElementFromStream(stream);
            }

            return html;
        }

        public static HtmlNode ElementFromStream(Stream data)
        {
            if (data == null)
            {
                return new HtmlDocument().DocumentNode;
            }

            var html = new HtmlDocument();
            html.Load(data);

            return html.DocumentNode;
        }

        public static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(html);
            return System.Net.WebUtility.HtmlDecode(doc.DocumentNode.InnerText);
        }
    }
}
