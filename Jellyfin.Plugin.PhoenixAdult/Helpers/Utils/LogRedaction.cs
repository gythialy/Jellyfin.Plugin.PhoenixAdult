using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Redaction at the logging boundary. Request headers use an allowlist and POST bodies
    /// are never logged because provider payloads can contain session credentials.
    /// </summary>
    internal static class LogRedaction
    {
        private const string Redacted = "[redacted]";

        private static readonly HashSet<string> SafeHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Accept",
            "Accept-Encoding",
            "Accept-Language",
            "Cache-Control",
            "Content-Type",
            "Origin",
            "Pragma",
            "Referer",
            "User-Agent",
        };

        private static readonly Regex UrlPattern = new Regex(@"https?://[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BearerPattern = new Regex(@"\bBearer\s+[^\s,;""']+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CredentialPattern = new Regex(
            @"(""?(?:authorization|proxy-authorization|cookie|set-cookie|password|passwd|pwd|token|access_token|refresh_token|api[_-]?key|client_secret|secret|session|credential)""?)\s*[:=]\s*(?:Bearer\s+)?(""[^""]*""|'[^']*'|[^\s,;}&]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        internal static string SanitizeUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return Redacted;
            }

            return uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) + uri.AbsolutePath;
        }

        internal static string SanitizeHeaders(HttpRequestMessage request)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in request.Headers)
            {
                headers[header.Key] = SafeHeaders.Contains(header.Key)
                    ? SanitizeText(string.Join(", ", header.Value))
                    : Redacted;
            }

            return JsonSerializer.Serialize(headers, new JsonSerializerOptions { WriteIndented = true });
        }

        internal static string SanitizeBody(HttpContent content)
        {
            _ = content;
            return Redacted;
        }

        internal static string SanitizeException(Exception exception)
            => SanitizeText(exception?.Message);

        internal static string SanitizeText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sanitized = UrlPattern.Replace(text, match => SanitizeUrl(match.Value));
            sanitized = BearerPattern.Replace(sanitized, Redacted);
            sanitized = CredentialPattern.Replace(sanitized, match => match.Groups[1].Value + ": " + Redacted);

            var configuration = Plugin.Instance?.Configuration;
            if (configuration != null)
            {
                var secrets = new[]
                {
                    configuration.ProxyPassword,
                    configuration.ProxyLogin,
                    configuration.JavDBCookie,
                    configuration.MetadataAPIToken,
                    configuration.TokenStorage,
                }
                    .Where(secret => !string.IsNullOrEmpty(secret))
                    .OrderByDescending(secret => secret.Length);

                foreach (var secret in secrets)
                {
                    sanitized = sanitized.Replace(secret, Redacted, StringComparison.Ordinal);
                }
            }

            return sanitized;
        }
    }
}
