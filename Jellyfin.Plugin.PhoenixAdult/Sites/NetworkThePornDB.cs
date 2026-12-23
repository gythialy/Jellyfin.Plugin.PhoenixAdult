using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class NetworkThePornDB : IProviderBase
    {
        private const int JavSiteIndex = 3;

        private static readonly int[] SiteNum = { 48, 0 };

        private static readonly TimeSpan SiteLogoCacheTtl = TimeSpan.FromHours(24);

        private static readonly ConcurrentDictionary<string, (string Logo, DateTime ExpiresUtc)> SiteLogoCache =
            new ConcurrentDictionary<string, (string Logo, DateTime ExpiresUtc)>(StringComparer.Ordinal);

        public static async Task<JObject> GetDataFromAPI(string url, CancellationToken cancellationToken)
        {
            JObject json = null;
            var headers = new Dictionary<string, string>();

            if (!string.IsNullOrEmpty(Plugin.Instance.Configuration.MetadataAPIToken))
            {
                headers.Add("Authorization", $"Bearer {Plugin.Instance.Configuration.MetadataAPIToken}");
            }

            var http = await HTTP.Request(url, cancellationToken, headers).ConfigureAwait(false);
            if (http.IsOK)
            {
                json = JObject.Parse(http.Content);
            }

            return json;
        }

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            if (IsJavSite(siteNum))
            {
                return await SearchJav(searchTitle, cancellationToken).ConfigureAwait(false);
            }

            // A JAV code goes to the code endpoint first: the free-text search can return another scene.
            if (Helper.TryExtractJavId(searchTitle, out var javCode))
            {
                var byCode = await SearchJav(javCode, cancellationToken).ConfigureAwait(false);
                if (byCode.Count > 0)
                {
                    return byCode;
                }
            }

            var query = searchTitle;
            if (searchDate.HasValue)
            {
                query += " " + searchDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            string url = Helper.GetSearchSearchURL(siteNum) + $"/scenes?parse={Uri.EscapeDataString(query)}&orderBy=most_relevant";
            var searchResults = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(searchResults?["data"] is JArray scenes))
            {
                return result;
            }

            foreach (var (idx, searchResult) in scenes.WithIndex())
            {
                string curID = (string)searchResult["_id"],
                    sceneName = (string)searchResult["title"],
                    sceneDate = (string)searchResult["date"],
                    scenePoster = (string)searchResult["poster"];

                var res = new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, curID } },
                    Name = sceneName,
                    ImageUrl = scenePoster,
                    IndexNumberEnd = idx,
                };

                if (DateParser.TryParseExact(sceneDate, "yyyy-MM-dd") is DateTime sceneDateObj)
                {
                    res.PremiereDate = sceneDateObj;
                }

                result.Add(res);
            }

            return result;
        }

        private static async Task<List<RemoteSearchResult>> SearchJav(string searchTitle, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (string.IsNullOrEmpty(Plugin.Instance.Configuration.MetadataAPIToken))
            {
                return result;
            }

            var code = Helper.TryExtractJavId(searchTitle, out var javId) ? javId : searchTitle.Trim();
            if (string.IsNullOrEmpty(code))
            {
                return result;
            }

            var url = Helper.GetSearchSearchURL(SiteNum) + $"/jav?external_id={Uri.EscapeDataString(code.ToLowerInvariant())}";
            var searchResults = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(searchResults?["data"] is JArray scenes))
            {
                return result;
            }

            foreach (var (idx, scene) in scenes.WithIndex())
            {
                var externalId = (string)scene["external_id"];
                if (!string.IsNullOrEmpty(externalId) && !string.Equals(externalId, code, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var curID = (string)scene["_id"];
                if (string.IsNullOrEmpty(curID))
                {
                    continue;
                }

                var res = new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, curID } },
                    Name = NormalizeJavTitle((string)scene["title"], code),
                    ImageUrl = (string)scene["poster"],
                    IndexNumberEnd = idx,
                };

                if (DateParser.TryParseExact((string)scene["date"], "yyyy-MM-dd") is DateTime sceneDateObj)
                {
                    res.PremiereDate = sceneDateObj;
                }

                result.Add(res);
            }

            return result;
        }

        private static string NormalizeJavTitle(string title, string code)
        {
            if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(code))
            {
                return title;
            }

            var match = Regex.Match(title, "^" + Regex.Escape(code) + @"\s*[-:–—]\s*", RegexOptions.IgnoreCase);
            return match.Success ? $"{code} {title.Substring(match.Length).Trim()}" : title;
        }

        private static bool IsJavSite(int[] siteNum)
            => siteNum != null && siteNum.Length > 1 && siteNum[1] == JavSiteIndex;

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            if (sceneID == null)
            {
                return result;
            }

            var endpoint = IsJavSite(siteNum) ? "jav" : "scenes";
            var url = Helper.GetSearchSearchURL(siteNum) + $"/{endpoint}/{sceneID[0]}";
            var sceneData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(sceneData?["data"] is JObject data))
            {
                return result;
            }

            if (IsJavSite(siteNum))
            {
                var code = (string)data["external_id"];
                result.Item.Name = !string.IsNullOrEmpty(code)
                    ? NormalizeJavTitle((string)data["title"], code.ToUpperInvariant())
                    : (string)data["title"];
                var sourceUrl = (string)data["url"];
                result.Item.ExternalId = !string.IsNullOrEmpty(sourceUrl)
                    ? sourceUrl
                    : Helper.GetSearchBaseURL(siteNum) + $"/{endpoint}/{sceneID[0]}";
            }
            else
            {
                result.Item.Name = (string)data["title"];
                result.Item.ExternalId = Helper.GetSearchBaseURL(siteNum) + $"/{endpoint}/{sceneID[0]}";
            }

            await FillMetadata(result, data, siteNum, cancellationToken).ConfigureAwait(false);
            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();

            if (sceneID == null)
            {
                return result;
            }

            var endpoint = IsJavSite(siteNum) ? "jav" : "scenes";
            var url = Helper.GetSearchSearchURL(siteNum) + $"/{endpoint}/{sceneID[0]}";
            var sceneData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(sceneData?["data"] is JObject data))
            {
                return result;
            }

            var posterUrl = (string)data["poster"];
            if (string.IsNullOrEmpty(posterUrl))
            {
                posterUrl = (string)data["posters"]?["full"];
            }

            if (string.IsNullOrEmpty(posterUrl))
            {
                posterUrl = (string)data["site"]?["poster"];
            }

            AddImage(result, posterUrl, ImageType.Primary);

            var backgroundUrl = (string)data["background"]?["full"];
            AddImage(result, backgroundUrl, ImageType.Primary);
            AddImage(result, backgroundUrl, ImageType.Backdrop);

            // Original high-resolution landscape still from the source site.
            AddImage(result, (string)data["image"], ImageType.Backdrop);

            // Reverse-angle backdrop, when the scene has one.
            AddImage(result, (string)data["background_back"]?["full"], ImageType.Backdrop);

            var logoUrl = await GetSiteLogoUrl(siteNum, data, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(logoUrl))
            {
                result.Add(new RemoteImageInfo
                {
                    Url = logoUrl,
                    Type = ImageType.Logo,
                });
            }

            return result;
        }

        private static async Task FillMetadata(MetadataResult<BaseItem> result, JObject sceneData, int[] siteNum, CancellationToken cancellationToken)
        {
            var description = (string)sceneData["description"];
            if (!string.IsNullOrEmpty(description))
            {
                result.Item.Overview = description;
            }

            if (sceneData["site"] is JObject siteData)
            {
                result.Item.AddStudio((string)siteData["name"]);

                int? siteId = (int?)siteData["id"],
                    networkId = (int?)siteData["network_id"];

                if (networkId.HasValue && !siteId.Equals(networkId))
                {
                    var networkData = await GetDataFromAPI(Helper.GetSearchSearchURL(siteNum) + $"/sites/{networkId}", cancellationToken).ConfigureAwait(false);
                    var networkName = (string)networkData?["data"]?["name"];
                    if (!string.IsNullOrEmpty(networkName))
                    {
                        result.Item.AddStudio(networkName);
                    }
                }
            }

            var sceneDate = (string)sceneData["date"];
            if (DateParser.TryParseExact(sceneDate, "yyyy-MM-dd") is DateTime sceneDateObj)
            {
                result.Item.PremiereDate = sceneDateObj;
            }

            var duration = (double?)sceneData["duration"];
            if (duration.HasValue && duration.Value > 0)
            {
                result.Item.RunTimeTicks = TimeSpan.FromSeconds(duration.Value).Ticks;
            }

            if (sceneData["directors"] is JArray directors)
            {
                foreach (var director in directors)
                {
                    var directorName = (string)director["name"];
                    if (!string.IsNullOrEmpty(directorName))
                    {
                        result.AddPerson(new PersonInfo { Name = directorName, Type = PlatformAdapter.Director });
                    }
                }
            }

            if (sceneData["tags"] is JArray tags)
            {
                foreach (var genreLink in tags)
                {
                    var genreName = (string)genreLink["name"];
                    if (!string.IsNullOrEmpty(genreName))
                    {
                        result.Item.AddGenre(genreName);
                    }
                }
            }

            if (sceneData["performers"] is JArray performers)
            {
                foreach (var actorLink in performers)
                {
                    var actor = new PersonInfo
                    {
                        Name = (string)actorLink["name"],
                        ImageUrl = (string)actorLink["image"],
                        Type = PlatformAdapter.Actor,
                    };

                    result.AddPerson(actor);
                }
            }
        }

        /// <summary>
        /// Site logo by site name, for site handlers that returned no logo of their own.
        /// Requires a ThePornDB token; returns null when the API has no exact site match.
        /// </summary>
        public static async Task<string> GetSiteLogo(string siteName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(siteName) || string.IsNullOrEmpty(Plugin.Instance.Configuration.MetadataAPIToken))
            {
                return null;
            }

            var normalizedName = NormalizeName(siteName);
            if (normalizedName.Length == 0)
            {
                return null;
            }

            if (SiteLogoCache.TryGetValue(normalizedName, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
            {
                return cached.Logo;
            }

            var logo = await FetchSiteLogo(siteName, normalizedName, cancellationToken).ConfigureAwait(false);
            SiteLogoCache[normalizedName] = (logo, DateTime.UtcNow.Add(SiteLogoCacheTtl));
            return logo;
        }

        private static async Task<string> FetchSiteLogo(string siteName, string normalizedName, CancellationToken cancellationToken)
        {
            var url = Helper.GetSearchSearchURL(SiteNum) + $"/sites?q={Uri.EscapeDataString(siteName)}";
            var sitesData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(sitesData?["data"] is JArray sites))
            {
                return null;
            }

            foreach (var site in sites)
            {
                var names = new[] { (string)site["name"], (string)site["short_name"] };
                if (!Array.Exists(names, o => !string.IsNullOrEmpty(o) && NormalizeName(o) == normalizedName))
                {
                    continue;
                }

                var logoUrl = (string)site["logo"];
                if (string.IsNullOrEmpty(logoUrl))
                {
                    logoUrl = (string)(site["network"] as JObject)?["logo"];
                }

                if (!string.IsNullOrEmpty(logoUrl))
                {
                    return logoUrl;
                }
            }

            return null;
        }

        private static void AddImage(List<RemoteImageInfo> images, string url, ImageType type)
        {
            if (!string.IsNullOrEmpty(url))
            {
                images.Add(new RemoteImageInfo { Url = url, Type = type });
            }
        }

        private static string NormalizeName(string name)
            => Regex.Replace(name ?? string.Empty, @"[^\p{L}\p{N}]", string.Empty).ToLowerInvariant();

        private static async Task<string> GetSiteLogoUrl(int[] siteNum, JObject sceneData, CancellationToken cancellationToken)
        {
            var site = sceneData["site"] as JObject;
            if (site == null)
            {
                return null;
            }

            var logoUrl = (string)site["logo"];
            if (!string.IsNullOrEmpty(logoUrl))
            {
                return logoUrl;
            }

            // The scene site may have no logo of its own; the network it belongs to often has one.
            logoUrl = (string)(site["network"] as JObject)?["logo"];
            if (!string.IsNullOrEmpty(logoUrl))
            {
                return logoUrl;
            }

            int? siteId = (int?)site["id"],
                networkId = (int?)site["network_id"];
            if (!networkId.HasValue || siteId.Equals(networkId))
            {
                return null;
            }

            var networkData = await GetDataFromAPI(Helper.GetSearchSearchURL(siteNum) + $"/sites/{networkId}", cancellationToken).ConfigureAwait(false);
            return (string)networkData?["data"]?["logo"];
        }
    }
}
