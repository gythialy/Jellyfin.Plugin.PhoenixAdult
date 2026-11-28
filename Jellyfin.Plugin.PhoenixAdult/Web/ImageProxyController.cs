#if !__EMBY__
using System;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Web
{
    /// <summary>
    /// Proxy for images that require a Referer: neither the Jellyfin downloader nor a browser sends one.
    ///
    /// Only hosts with a referer rule are proxied (others get 400).
    /// </summary>
    [ApiController]
    [Route("PhoenixAdult")]
    public class ImageProxyController : ControllerBase
    {
        private const int TimeoutSeconds = 30;
        private const long MaxImageBytes = 20L * 1024 * 1024;

        /// <summary>
        /// Proxy one image.
        /// </summary>
        [HttpGet("image")]
        [AllowAnonymous]
        public async Task<IActionResult> GetImage([FromQuery] string u, CancellationToken cancellationToken)
        {
            var url = ImageProxyUrl.Decode(u);
            if (string.IsNullOrEmpty(url) || !ImageProxyUrl.NeedsProxy(url))
            {
                // Reject hosts without a rule so this cannot become an open proxy.
                return BadRequest();
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

            try
            {
                using var response = await HTTP.RequestImage(url, MaxImageBytes, cts.Token).ConfigureAwait(false);
                if (!response.IsOK || response.ContentStream == null)
                {
                    Logger.Info($"[ImageProxy] {(int)response.StatusCode} for '{LogRedaction.SanitizeUrl(url)}'");
                    return NotFound();
                }

                var bytes = response.ContentStream is MemoryStream memory
                    ? memory.ToArray()
                    : await ReadAllBytesAsync(response.ContentStream, cts.Token).ConfigureAwait(false);
                if (bytes.Length == 0)
                {
                    return NotFound();
                }

                var declaredType = GetDeclaredType(response.ContentHeaders);
                var contentType = DetectContentType(bytes);
                Response.Headers["X-Content-Type-Options"] = "nosniff";
                if (contentType == null)
                {
                    if (IsSvg(bytes, declaredType))
                    {
                        return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status415UnsupportedMediaType);
                    }

                    Response.Headers["Content-Disposition"] = "attachment";
                    contentType = "application/octet-stream";
                }

                Logger.Info($"[ImageProxy] served {bytes.Length} bytes for '{LogRedaction.SanitizeUrl(url)}'");
                Response.Headers["Cache-Control"] = "public, max-age=86400";
                return this.File(bytes, contentType);
            }
            catch (ImageProxyUnavailableException)
            {
                Logger.Info("[ImageProxy] unavailable while an outbound proxy is configured");
                return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable);
            }
            catch (UnsafeUrlException)
            {
                return BadRequest();
            }
            catch (InvalidDataException)
            {
                return StatusCode(413);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                Logger.Info($"[ImageProxy] timeout for '{LogRedaction.SanitizeUrl(url)}'");
                return StatusCode(504);
            }
            catch (TimeoutException)
            {
                Logger.Info($"[ImageProxy] timeout for '{LogRedaction.SanitizeUrl(url)}'");
                return StatusCode(504);
            }
            catch (Exception e)
            {
                Logger.Error($"[ImageProxy] failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                return StatusCode(502);
            }
        }

        private static async Task<byte[]> ReadAllBytesAsync(Stream stream, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }

        /// <summary>
        /// Read the declared content type by name (it lives on the content headers).
        /// </summary>
        private static string GetDeclaredType(HttpContentHeaders headers)
        {
            if (headers != null && headers.TryGetValues("Content-Type", out var values))
            {
                return values.FirstOrDefault();
            }

            return null;
        }

        /// <summary>
        /// Identify supported raster formats from their complete magic bytes.
        /// </summary>
        private static string DetectContentType(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            {
                return "image/jpeg";
            }

            if (bytes.Length >= 8
                && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
            {
                return "image/png";
            }

            if (bytes.Length >= 6
                && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46
                && ((bytes[3] == 0x38 && bytes[4] == 0x37 && bytes[5] == 0x61)
                    || (bytes[3] == 0x38 && bytes[4] == 0x39 && bytes[5] == 0x61)))
            {
                return "image/gif";
            }

            if (bytes.Length >= 12
                && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
                && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            {
                return "image/webp";
            }

            return null;
        }

        private static bool IsSvg(byte[] bytes, string declaredType)
        {
            if (MediaTypeHeaderValue.TryParse(declaredType, out var mediaType)
                && mediaType.MediaType.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            for (var i = 0; i + 3 < bytes.Length; i++)
            {
                if (bytes[i] == '<'
                    && (bytes[i + 1] == 's' || bytes[i + 1] == 'S')
                    && (bytes[i + 2] == 'v' || bytes[i + 2] == 'V')
                    && (bytes[i + 3] == 'g' || bytes[i + 3] == 'G'))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
#endif
