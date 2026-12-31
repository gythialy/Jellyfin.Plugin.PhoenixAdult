using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;

namespace PhoenixAdult.Helpers.Utils
{
    internal static class HTML
    {
        /// <summary>Charset declared in a meta tag, e.g. <c>&lt;meta charset="euc-jp"&gt;</c>.</summary>
        private static readonly Regex MetaCharsetRegex = new Regex(
            @"<meta[^>]+charset\s*=\s*[""']?\s*([A-Za-z0-9_\-]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static HTML()
        {
            // EUC-JP and Shift_JIS pages are not in the default encoding set.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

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
            var html = new HtmlDocument();
            html.LoadHtml(data);

            return html.DocumentNode;
        }

        public static HtmlNode ElementFromStream(Stream data)
        {
            if (data == null)
            {
                return new HtmlDocument().DocumentNode;
            }

            using var buffer = new MemoryStream();
            data.CopyTo(buffer);
            var bytes = buffer.ToArray();

            var html = new HtmlDocument();
            using var source = new MemoryStream(bytes);
            var encoding = DetectCharset(bytes);
            if (encoding == null)
            {
                html.Load(source);
            }
            else
            {
                html.Load(source, encoding);
            }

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

        // HtmlAgilityPack decodes the stream as UTF-8 and ignores the meta charset, so page bytes of
        // encodings such as EUC-JP come out garbled; the declared charset is read here instead.
        private static Encoding DetectCharset(byte[] bytes)
        {
            var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            var match = MetaCharsetRegex.Match(head);
            if (!match.Success)
            {
                return null;
            }

            try
            {
                return Encoding.GetEncoding(match.Groups[1].Value);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
