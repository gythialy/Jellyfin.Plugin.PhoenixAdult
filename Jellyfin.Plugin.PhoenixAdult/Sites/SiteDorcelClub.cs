using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class SiteDorcelClub : IProviderBase
    {
        private const int MaxFallbackActors = 4;

        // Images come from <source data-srcset>; the hash in the file name is a required CDN signature,
        // removing it makes the CDN answer 500.
        private static readonly Regex ImageSizeRegex = new Regex(@"_(\d{2,4})_(\d{2,4})_", RegexOptions.Compiled);

        private static readonly TimeSpan CompletionCacheTtl = TimeSpan.FromHours(2);

        private static readonly ConcurrentDictionary<string, (JObject Data, DateTime ExpiresUtc)> CompletionCache =
            new ConcurrentDictionary<string, (JObject Data, DateTime ExpiresUtc)>(StringComparer.Ordinal);

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var fullSearchTitle = searchTitle;

            // Site search ANDs the words, so the full SEO title returns nothing;
            // search the last four words, which are the title.
            searchTitle = Helper.GetSearchTitle(searchTitle, 4, fromEnd: true);

            string searchUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + Uri.EscapeDataString(searchTitle);
            var httpResult = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return result;
            }

            var searchPageElements = HTML.ElementFromString(httpResult.Content);
            var sceneNodes = searchPageElements.SelectNodes("//div[@class='scenes list']/div[@class='items']/div[@class='scene thumbnail ']");
            if (sceneNodes != null)
            {
                foreach (var node in sceneNodes)
                {
                    var titleNode = node.SelectSingleNode(".//div[@class='textual']/a");
                    string titleNoFormatting = titleNode?.InnerText.Trim();
                    string curId = Helper.Encode(titleNode?.GetAttributeValue("href", string.Empty));
                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curId } },
                        Name = $"{titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                        ImageUrl = GetLargestImage(node),
                        SearchProviderName = Plugin.Instance.Name,
                    });
                }
            }

            var movieNodes = searchPageElements.SelectNodes("//div[@class='movies list']/div[@class='items']/a[@class='movie thumbnail']");
            if (movieNodes != null)
            {
                foreach (var node in movieNodes)
                {
                    string titleNoFormatting = node.SelectSingleNode("./h2")?.InnerText.Trim();
                    string movieLink = node.GetAttributeValue("href", string.Empty);
                    string curId = Helper.Encode(movieLink);
                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curId } },
                        Name = $"{titleNoFormatting} - Full Movie [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                        ImageUrl = GetLargestImage(node),
                        SearchProviderName = Plugin.Instance.Name,
                    });
                }
            }

            // File names ending in the cast list match no title; intersect the actors' pages instead.
            if (result.Count == 0)
            {
                result.AddRange(await SearchByActors(fullSearchTitle, siteNum, httpResult.Content, cancellationToken).ConfigureAwait(false));
            }

            return result;
        }

        private static async Task<List<RemoteSearchResult>> SearchByActors(string searchTitle, int[] siteNum, string searchPage, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            var actors = await GetMatchingActors(searchTitle, searchPage, cancellationToken).ConfigureAwait(false);
            if (actors.Count == 0)
            {
                return result;
            }

            Dictionary<string, string> commonScenes = null;
            foreach (var actor in actors)
            {
                var actorPageUrl = await GetActorPageUrl(actor.Id, actor.Name, siteNum, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(actorPageUrl))
                {
                    return result;
                }

                var actorHttp = await HTTP.Request(Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + actorPageUrl, HttpMethod.Get, cancellationToken).ConfigureAwait(false);
                if (!actorHttp.IsOK)
                {
                    return result;
                }

                var actorScenes = GetSceneLinks(actorHttp.Content);
                if (commonScenes == null)
                {
                    commonScenes = actorScenes;
                }
                else
                {
                    commonScenes = commonScenes
                        .Where(o => actorScenes.ContainsKey(o.Key))
                        .ToDictionary(o => o.Key, o => o.Value, StringComparer.OrdinalIgnoreCase);
                }

                if (commonScenes.Count == 0)
                {
                    return result;
                }
            }

            var siteName = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            foreach (var scene in commonScenes ?? new Dictionary<string, string>())
            {
                var isMovie = scene.Key.Contains("/porn-movie/", StringComparison.OrdinalIgnoreCase);
                result.Add(new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, Helper.Encode(scene.Key) } },
                    Name = isMovie ? $"{scene.Value} - Full Movie [{siteName}]" : $"{scene.Value} [{siteName}]",
                    SearchProviderName = Plugin.Instance.Name,
                });
            }

            return result;
        }

        private static async Task<List<(int Id, string Name)>> GetMatchingActors(string searchTitle, string searchPage, CancellationToken cancellationToken)
        {
            var actors = new List<(int Id, string Name)>();
            var dictionaryMatch = Regex.Match(searchPage, @"Search\.setDictionaryUrl\(\s*""(?<url>[^""]+)""\s*\)");
            if (!dictionaryMatch.Success)
            {
                return actors;
            }

            var completion = await GetCompletionData(dictionaryMatch.Groups["url"].Value, cancellationToken).ConfigureAwait(false);
            if (!(completion?["actors"] is JArray actorList))
            {
                return actors;
            }

            foreach (var actor in actorList)
            {
                var name = (string)actor[1];
                if (string.IsNullOrEmpty(name) || !ContainsPhrase(searchTitle, name))
                {
                    continue;
                }

                actors.Add(((int)actor[0], name));
            }

            return actors.OrderByDescending(o => o.Name.Length).Take(MaxFallbackActors).ToList();
        }

        private static async Task<JObject> GetCompletionData(string url, CancellationToken cancellationToken)
        {
            if (CompletionCache.TryGetValue(url, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
            {
                return cached.Data;
            }

            var http = await HTTP.Request(url, HttpMethod.Get, cancellationToken).ConfigureAwait(false);
            if (!http.IsOK || string.IsNullOrEmpty(http.Content))
            {
                return null;
            }

            try
            {
                var data = JObject.Parse(http.Content);
                CompletionCache[url] = (data, DateTime.UtcNow.Add(CompletionCacheTtl));
                return data;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        private static async Task<string> GetActorPageUrl(int actorId, string actorName, int[] siteNum, CancellationToken cancellationToken)
        {
            var displayUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + "/search/ajax/display?lang=en";
            var body = $"actors[]={actorId}&search={Uri.EscapeDataString(actorName)}";
            using var content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded");
            var headers = new Dictionary<string, string>
            {
                ["X-Requested-With"] = "XMLHttpRequest",
            };

            var http = await HTTP.Request(displayUrl, HttpMethod.Post, content, cancellationToken, headers).ConfigureAwait(false);
            if (!http.IsOK)
            {
                return null;
            }

            try
            {
                var json = JObject.Parse(http.Content);
                if (json["actor"] is JArray actorResults)
                {
                    var wantedName = NormalizeName(actorName);
                    foreach (var actor in actorResults)
                    {
                        var href = (string)actor[1];
                        if (!string.IsNullOrEmpty(href)
                            && href.StartsWith("/en/pornstar/", StringComparison.OrdinalIgnoreCase)
                            && NormalizeName((string)actor[0]) == wantedName)
                        {
                            return href;
                        }
                    }
                }
            }
            catch (Newtonsoft.Json.JsonException)
            {
            }

            return null;
        }

        private static Dictionary<string, string> GetSceneLinks(string html)
        {
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var nodes = HTML.ElementFromString(html).SelectNodes("//div[contains(@class, 'thumbnail')]//a[contains(@class, 'title')]");
            if (nodes == null)
            {
                return links;
            }

            foreach (var node in nodes)
            {
                var href = node.GetAttributeValue("href", string.Empty);
                if (href.StartsWith("/en/scene/", StringComparison.OrdinalIgnoreCase)
                    || href.StartsWith("/en/porn-movie/", StringComparison.OrdinalIgnoreCase))
                {
                    links[href] = node.InnerText.Trim();
                }
            }

            return links;
        }

        private static bool ContainsPhrase(string text, string phrase)
            => Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(phrase)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string NormalizeName(string name)
            => Regex.Replace(name ?? string.Empty, @"[^\p{L}\p{N}]", string.Empty).ToLowerInvariant();

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            string sceneUrl = Helper.Decode(sceneID[0]);
            if (!sceneUrl.StartsWith("http"))
            {
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return result;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneUrl;
            movie.Name = detailsPageElements.SelectSingleNode("//h1")?.InnerText.Trim();
            movie.Overview = detailsPageElements.SelectSingleNode("//span[@class='full']")?.InnerText.Trim();
            movie.AddStudio("Marc Dorcel");

            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            var dateNode = detailsPageElements.SelectSingleNode("//span[@class='publish_date']") ?? detailsPageElements.SelectSingleNode("//span[@class='out_date']");
            if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Replace("Year :", string.Empty).Trim(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            movie.AddGenre("French porn");
            var movieNameNode = detailsPageElements.SelectSingleNode("//span[@class='movie']/a");
            if (movieNameNode != null)
            {
                movie.AddGenre("Blockbuster Movie");
            }

            var actorNodes = detailsPageElements.SelectNodes("//div[@class='actress']/a") ?? detailsPageElements.SelectNodes("//div[@class='actor thumbnail ']/a/div[@class='name']");
            if (actorNodes != null)
            {
                if (!sceneUrl.Contains("porn-movie"))
                {
                    if (actorNodes.Count == 3)
                    {
                        movie.AddGenre("Threesome");
                    }

                    if (actorNodes.Count == 4)
                    {
                        movie.AddGenre("Foursome");
                    }

                    if (actorNodes.Count > 4)
                    {
                        movie.AddGenre("Orgy");
                    }
                }

                foreach (var actor in actorNodes)
                {
                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actor.InnerText.Trim(), Type = PlatformAdapter.Actor });
                }
            }

            var directorNode = detailsPageElements.SelectSingleNode("//span[@class='director']");
            if (directorNode != null)
            {
                ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = directorNode.InnerText.Replace("Director :", string.Empty).Trim(), Type = PlatformAdapter.Director });
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();
            string sceneUrl = Helper.Decode(sceneID[0]);
            if (!sceneUrl.StartsWith("http"))
            {
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return images;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            // Main cover: the largest image in player_container, used as Primary.
            var coverUrl = GetLargestImage(detailsPageElements.SelectSingleNode("//div[contains(@class, 'player_container')]"));

            // Gallery photos exist in six sizes; keep the widest to avoid duplicates.
            var photoUrls = new List<string>();
            var photoNodes = detailsPageElements.SelectNodes("//div[contains(@class, 'photos')]//a[contains(@class, 'photo')]");
            if (photoNodes != null)
            {
                foreach (var photo in photoNodes)
                {
                    var photoUrl = GetLargestImage(photo);
                    if (!string.IsNullOrEmpty(photoUrl) && !photoUrls.Contains(photoUrl))
                    {
                        photoUrls.Add(photoUrl);
                    }
                }
            }

            if (!string.IsNullOrEmpty(coverUrl))
            {
                images.Add(new RemoteImageInfo { Url = coverUrl, Type = ImageType.Primary });

                // The cover is the sharpest asset; gallery photos are capped at 1150px.
                // The fragment keeps the client from deduplicating it against the Primary.
                images.Add(new RemoteImageInfo { Url = coverUrl + "#backdrop", Type = ImageType.Backdrop });
            }

            foreach (var photoUrl in photoUrls)
            {
                // Without a cover the first gallery photo becomes Primary, the rest Backdrops.
                images.Add(new RemoteImageInfo
                {
                    Url = photoUrl,
                    Type = images.Any() ? ImageType.Backdrop : ImageType.Primary,
                });
            }

            return images;
        }

        /// <summary>
        /// Widest image from the node's <source data-srcset>.
        /// The URL must be used verbatim: the hash is a CDN signature and editing it returns 500.
        /// </summary>
        private static string GetLargestImage(HtmlNode node)
        {
            var sources = node?.SelectNodes(".//source");
            if (sources == null)
            {
                return null;
            }

            string bestUrl = null;
            int bestWidth = -1;
            foreach (var source in sources)
            {
                var srcset = source.GetAttributeValue("data-srcset", string.Empty);
                if (string.IsNullOrEmpty(srcset))
                {
                    continue;
                }

                foreach (var candidate in srcset.Split(','))
                {
                    var imageUrl = candidate.Trim().Split(' ').FirstOrDefault();
                    if (string.IsNullOrEmpty(imageUrl) || !imageUrl.StartsWith("http", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var width = GetImageWidth(imageUrl);
                    if (width > bestWidth)
                    {
                        bestWidth = width;
                        bestUrl = imageUrl;
                    }
                }
            }

            return bestUrl;
        }

        /// <summary>Width parsed from a CDN file name; 0 when it cannot be parsed.</summary>
        private static int GetImageWidth(string imageUrl)
        {
            var fileName = imageUrl.Split('?').First().Split('/').Last();
            var match = ImageSizeRegex.Match(fileName);
            return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }
    }
}
