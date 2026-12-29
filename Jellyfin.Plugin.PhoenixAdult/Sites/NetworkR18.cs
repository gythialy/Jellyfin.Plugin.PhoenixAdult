using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Configuration;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// R18.dev serves the DMM/FANZA catalogue as an English JSON API.
    /// There is no keyword search, so a lookup starts from the code: dvd_id answers
    /// the content id, id carries the full record and the gallery.
    /// </summary>
    internal class NetworkR18 : IProviderBase
    {
        private const string BaseUrl = "https://r18.dev";
        private const string DetailPath = "/videos/vod/movies/detail/-/";
        private const string ActressImageBaseUrl = "https://awsimgsrc.dmm.com/dig/mono/actjpgs/";

        // Cloudflare challenges every browser User-Agent on this host; an honest product UA passes.
        private const string UserAgent = "PhoenixAdult/1.0 (+https://github.com/gythialy/Jellyfin.Plugin.PhoenixAdult)";

        private static readonly Dictionary<string, string> RequestHeaders = new Dictionary<string, string>
        {
            ["User-Agent"] = UserAgent,
            ["Accept"] = "application/json",
        };

        private static readonly Regex ContentIdInPathRegex = new Regex(
            @"/id=(?<id>[A-Za-z0-9]+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ContentIdRegex = new Regex(
            @"^[A-Za-z0-9]+$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static long nextRequestTicks;

        /// <summary>Gets or sets the minimum spacing between requests; tests set it to zero.</summary>
        internal static int MinRequestIntervalMs { get; set; } = 1000;

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var code = JavId.TryParse(searchTitle, out var parsed)
                ? parsed
                : Helper.TryExtractJavId(searchTitle, out var extracted) ? extracted : null;
            if (string.IsNullOrEmpty(code))
            {
                return result;
            }

            var entry = await GetByCode(code, cancellationToken).ConfigureAwait(false);
            var contentId = NonEmpty((string)entry?["content_id"]);
            var title = NonEmpty((string)entry?["title"]);
            if (contentId == null || title == null)
            {
                return result;
            }

            result.Add(new RemoteSearchResult
            {
                ProviderIds = { { Plugin.Instance.Name, Helper.Encode(contentId) } },
                Name = $"{code} {title}",
                ImageUrl = DmmImageUrl(NonEmpty((string)entry["images"]?["jacket_image"]?["large"])),
                PremiereDate = DateParser.TryParseInvariant((string)entry["release_date"]),
            });

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();
            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var contentId = ContentIdOf(sceneID[0]);
            if (string.IsNullOrEmpty(contentId))
            {
                return result;
            }

            var entry = await GetJson(ContentIdUrl(contentId), cancellationToken).ConfigureAwait(false);
            var title = NonEmpty((string)entry?["title"]);
            if (title == null)
            {
                return result;
            }

            result.Item.Name = title;
            result.Item.OriginalTitle = (NonEmpty((string)entry["dvd_id"]) ?? contentId).ToUpperInvariant();
            result.Item.ExternalId = $"{BaseUrl}{DetailPath}id={contentId}/";

            var description = NonEmpty((string)entry["comment"]);
            if (description != null)
            {
                result.Item.Overview = description;
            }

            var date = DateParser.TryParseInvariant((string)entry["release_date"]);
            if (date.HasValue)
            {
                result.Item.PremiereDate = date.Value;
                result.Item.ProductionYear = date.Value.Year;
            }

            var minutes = (int?)entry["runtime_minutes"];
            if (minutes > 0)
            {
                result.Item.RunTimeTicks = TimeSpan.FromMinutes(minutes.Value).Ticks;
            }

            foreach (var company in new[] { entry["maker"], entry["label"] })
            {
                var studio = NonEmpty((string)company?["name"]);
                if (studio != null)
                {
                    result.Item.AddStudio(studio);
                }
            }

            foreach (var category in entry["categories"] as JArray ?? new JArray())
            {
                var genre = NonEmpty((string)category["name"]);
                if (genre != null)
                {
                    result.Item.AddGenre(genre);
                }
            }

            foreach (var actress in entry["actresses"] as JArray ?? new JArray())
            {
                var name = FormatActorName(NonEmpty((string)actress["name"]));
                if (name == null)
                {
                    continue;
                }

                var person = new PersonInfo
                {
                    Name = name,
                    Type = PlatformAdapter.Actor,
                };

                var image = NonEmpty((string)actress["image_url"]);
                if (image != null)
                {
                    person.ImageUrl = ActressImageBaseUrl + image;
                }

                ((List<PersonInfo>)result.People).Add(person);
            }

            var cover = DmmImageUrl(NonEmpty((string)entry["images"]?["jacket_image"]?["large"]));
            if (cover != null)
            {
                result.Item.SetImage(new ItemImageInfo { Path = cover, Type = ImageType.Primary }, 0);
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var contentId = ContentIdOf(sceneID[0]);
            if (string.IsNullOrEmpty(contentId))
            {
                return result;
            }

            var entry = await GetJson(ContentIdUrl(contentId), cancellationToken).ConfigureAwait(false);
            if (entry == null)
            {
                return result;
            }

            var cover = DmmImageUrl(NonEmpty((string)entry["images"]?["jacket_image"]?["large"]));
            if (cover != null)
            {
                result.Add(new RemoteImageInfo
                {
                    Type = ImageType.Primary,
                    Url = cover,
                });
            }

            foreach (var image in entry["gallery"] as JArray ?? new JArray())
            {
                var url = DmmImageUrl(NonEmpty((string)image["large"]));
                if (url != null)
                {
                    result.Add(new RemoteImageInfo
                    {
                        Type = ImageType.Backdrop,
                        Url = url,
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// The dvd_id endpoint is the only way to turn a code into a content id;
        /// its own record is thin (no gallery, blank cover URL), so the id record is read next.
        /// </summary>
        private static async Task<JObject> GetByCode(string code, CancellationToken cancellationToken)
        {
            var byDvdId = await GetJson(DvdIdUrl(code), cancellationToken).ConfigureAwait(false);
            var contentId = NonEmpty((string)byDvdId?["content_id"]);
            if (contentId == null)
            {
                return null;
            }

            var byContentId = await GetJson(ContentIdUrl(contentId), cancellationToken).ConfigureAwait(false);
            if (byContentId == null)
            {
                return byDvdId;
            }

            byContentId["dvd_id"] = byContentId["dvd_id"] ?? byDvdId["dvd_id"] ?? code;
            return byContentId;
        }

        private static string DvdIdUrl(string code)
            => $"{BaseUrl}{DetailPath}dvd_id={Uri.EscapeDataString(code)}/json";

        private static string ContentIdUrl(string contentId)
            => $"{BaseUrl}{DetailPath}id={Uri.EscapeDataString(contentId)}/json";

        private static string ContentIdOf(string sceneId)
        {
            var decoded = Helper.Decode(sceneId)?.Trim();
            if (string.IsNullOrEmpty(decoded))
            {
                return null;
            }

            // Libraries saved before the switch to r18.dev hold the r18.com detail path.
            var match = ContentIdInPathRegex.Match(decoded);
            if (match.Success)
            {
                return match.Groups["id"].Value;
            }

            return ContentIdRegex.IsMatch(decoded) ? decoded : null;
        }

        private static string NonEmpty(string value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        /// <summary>
        /// r18.dev serves the images from pics.r18.com, which refuses TLS from some networks;
        /// pics.dmm.co.jp serves the same paths.
        /// </summary>
        private static string DmmImageUrl(string url)
            => url?.Replace("https://pics.r18.com/", "https://pics.dmm.co.jp/", StringComparison.OrdinalIgnoreCase);

        private static string FormatActorName(string actorName)
        {
            if (actorName == null)
            {
                return null;
            }

            if (Plugin.Instance.Configuration.JAVActorNamingStyle == JAVActorNamingStyle.JapaneseStyle)
            {
                return string.Join(" ", actorName.Split().Reverse());
            }

            return actorName;
        }

        private static async Task<JObject> GetJson(string url, CancellationToken cancellationToken)
        {
            await WaitRequestSlotAsync(cancellationToken).ConfigureAwait(false);

            HTTP.HTTPResponse http;
            try
            {
                http = await HTTP.Request(url, cancellationToken, RequestHeaders).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Logger.Warning($"r18.dev request failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                return null;
            }

            using (http)
            {
                if (http.StatusCode == HttpStatusCode.NotFound)
                {
                    Logger.Info($"r18.dev has no entry at '{LogRedaction.SanitizeUrl(url)}'");
                    return null;
                }

                if (!http.IsOK)
                {
                    Logger.Warning($"r18.dev answered {(int)http.StatusCode} for '{LogRedaction.SanitizeUrl(url)}'");
                    return null;
                }

                try
                {
                    return JObject.Parse(http.Content);
                }
                catch (JsonException e)
                {
                    Logger.Warning($"r18.dev returned no JSON for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(e)}");
                    return null;
                }
            }
        }

        private static async Task WaitRequestSlotAsync(CancellationToken cancellationToken)
        {
            var intervalMs = MinRequestIntervalMs;
            if (intervalMs <= 0)
            {
                return;
            }

            var nowTicks = DateTime.UtcNow.Ticks;
            long slotTicks;
            while (true)
            {
                var previous = Interlocked.Read(ref nextRequestTicks);
                slotTicks = Math.Max(nowTicks, previous);
                if (Interlocked.CompareExchange(ref nextRequestTicks, slotTicks + (intervalMs * TimeSpan.TicksPerMillisecond), previous) == previous)
                {
                    break;
                }
            }

            var waitTicks = slotTicks - nowTicks;
            if (waitTicks > 0)
            {
                await Task.Delay(TimeSpan.FromTicks(waitTicks), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
