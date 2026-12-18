using System;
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
    public class NetworkThePornDB : IProviderBase
    {
        private static readonly int[] SiteNum = { 48, 0 };

        public static async Task<JObject> GetDataFromAPI(string url, CancellationToken cancellationToken)
        {
            JObject json = null;
            var headers = new Dictionary<string, string>();

            if (!string.IsNullOrEmpty(Plugin.Instance.Configuration.MetadataAPIToken))
            {
                headers.Add("Authorization", $"Bearer {Plugin.Instance.Configuration.MetadataAPIToken}");
                headers.Add("User-Agent", $"{Consts.PluginInstance}/{Consts.PluginVersion}");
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

            if (searchDate.HasValue)
            {
                searchTitle += searchDate.Value.ToString("yyyy-MM-dd");
            }

            string url = Helper.GetSearchSearchURL(siteNum) + $"/scenes?parse={searchTitle}";
            var searchResults = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (searchResults == null)
            {
                return result;
            }

            foreach (var (idx, searchResult) in searchResults["data"].WithIndex())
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

                if (DateTime.TryParseExact(sceneDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sceneDateObj))
                {
                    res.PremiereDate = sceneDateObj;
                }

                result.Add(res);
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = new MetadataResult<BaseItem>()
            {
                Item = new Movie(),
                People = new List<PersonInfo>(),
            };

            if (sceneID == null)
            {
                return result;
            }

            var url = Helper.GetSearchSearchURL(siteNum) + $"/scenes/{sceneID[0]}";
            var sceneData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (sceneData == null)
            {
                return result;
            }

            sceneData = (JObject)sceneData["data"];
            var sceneURL = Helper.GetSearchBaseURL(siteNum) + $"/scenes/{sceneID[0]}";

            result.Item.ExternalId = sceneURL;

            result.Item.Name = (string)sceneData["title"];
            result.Item.Overview = (string)sceneData["description"];
            if (sceneData.ContainsKey("site") && sceneData["site"].Type == JTokenType.Object)
            {
                result.Item.AddStudio((string)sceneData["site"]["name"]);

                int? site_id = (int)sceneData["site"]["id"],
                    network_id = (int?)sceneData["site"]["network_id"];

                if (network_id.HasValue && !site_id.Equals(network_id))
                {
                    url = Helper.GetSearchSearchURL(siteNum) + $"/sites/{network_id}";

                    var siteData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
                    if (siteData != null)
                    {
                        result.Item.AddStudio((string)siteData["data"]["name"]);
                    }
                }
            }

            var sceneDate = (string)sceneData["date"];
            if (DateTime.TryParseExact(sceneDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sceneDateObj))
            {
                result.Item.PremiereDate = sceneDateObj;
            }

            if (sceneData.ContainsKey("tags"))
            {
                foreach (var genreLink in sceneData["tags"])
                {
                    var genreName = (string)genreLink["name"];

                    result.Item.AddGenre(genreName);
                }
            }

            if (sceneData.ContainsKey("performers"))
            {
                foreach (var actorLink in sceneData["performers"])
                {
                    var actor = new PersonInfo
                    {
                        Name = (string)actorLink["name"],
                        ImageUrl = (string)actorLink["image"],
                    };

                    result.AddPerson(actor);
                }
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();

            if (sceneID == null)
            {
                return result;
            }

            var url = Helper.GetSearchSearchURL(siteNum) + $"/scenes/{sceneID[0]}";
            var sceneData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (sceneData == null)
            {
                return result;
            }

            sceneData = (JObject)sceneData["data"];

            result.Add(new RemoteImageInfo
            {
                Url = (string)sceneData["poster"],
                Type = ImageType.Primary,
            });
            result.Add(new RemoteImageInfo
            {
                Url = (string)sceneData["background"]["full"],
                Type = ImageType.Primary,
            });
            result.Add(new RemoteImageInfo
            {
                Url = (string)sceneData["background"]["full"],
                Type = ImageType.Backdrop,
            });

            var logoUrl = await GetSiteLogoUrl(siteNum, sceneData, cancellationToken).ConfigureAwait(false);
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

            var url = Helper.GetSearchSearchURL(SiteNum) + $"/sites?q={Uri.EscapeDataString(siteName)}";
            var sitesData = await GetDataFromAPI(url, cancellationToken).ConfigureAwait(false);
            if (!(sitesData?["data"] is JArray sites))
            {
                return null;
            }

            var normalizedName = NormalizeName(siteName);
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
