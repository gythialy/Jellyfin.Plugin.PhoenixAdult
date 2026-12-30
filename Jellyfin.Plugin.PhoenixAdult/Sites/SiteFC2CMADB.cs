using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// FC2CMADB, a Cloudflare-free FC2-PPV catalogue: the article record is a JSON block inside the page.
    /// Scene id is the plain numeric FC2 number; detail /articles/{id}.
    /// </summary>
    internal class SiteFC2CMADB : IProviderBase
    {
        private const string SiteName = "FC2CMADB";

        private static readonly Regex Fc2NumberRegex = new Regex(
            @"(?:FC2[-\s]?(?:PPV)?[-\s]?)?(?<num>[0-9]{6,8})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex ArticleRegex = new Regex(
            @"/articles/(?<id>[0-9]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly TimeSpan PageCacheLifetime = TimeSpan.FromMinutes(5);

        private static readonly ConcurrentDictionary<string, (JObject Article, DateTime ExpiresUtc)> PageCache =
            new ConcurrentDictionary<string, (JObject, DateTime)>(StringComparer.OrdinalIgnoreCase);

        private static readonly SemaphoreSlim RequestSlot = new SemaphoreSlim(1, 1);

        private static DateTime lastRequestUtc = DateTime.MinValue;

        /// <summary>
        /// Gets or sets the minimum spacing between requests; the site answers x-ratelimit-limit: 3.
        /// </summary>
        internal static int MinRequestIntervalMs { get; set; } = 20000;

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrWhiteSpace(searchTitle))
            {
                return result;
            }

            var url = ResolveSearchUrl(siteNum, searchTitle);
            if (string.IsNullOrEmpty(url))
            {
                return result;
            }

            var article = await LoadArticleAsync(url, cancellationToken).ConfigureAwait(false);
            var title = ArticleTitle(article);
            if (string.IsNullOrEmpty(title))
            {
                return result;
            }

            result.Add(new RemoteSearchResult
            {
                ProviderIds = { { Plugin.Instance.Name, Helper.Encode(url) } },
                Name = $"{Helper.ParseTitle(title, siteNum)} [{SiteName}]",
                PremiereDate = DateParser.TryParseInvariant((string)article["release_date"]),
                ImageUrl = ArticleImage(article),
                SearchProviderName = Plugin.Instance.Name,
            });

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            if (siteNum == null || sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneURL = ResolveUrl(siteNum, sceneID[0]);
            if (string.IsNullOrEmpty(sceneURL))
            {
                return result;
            }

            var article = await LoadArticleAsync(sceneURL, cancellationToken).ConfigureAwait(false);
            if (article == null)
            {
                return result;
            }

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneURL;
            movie.SetProviderId(Plugin.Instance.Name, Helper.Encode(sceneURL));

            var title = ArticleTitle(article);
            if (!string.IsNullOrEmpty(title))
            {
                movie.Name = Helper.ParseTitle(title, siteNum);
                movie.OriginalTitle = title;
            }

            var number = (string)article["video_id"];
            if (!string.IsNullOrEmpty(number))
            {
                movie.OriginalTitle = $"FC2-{number}";
            }

            var writer = (string)article["writer"]?["name"];
            var maker = string.IsNullOrEmpty(writer) ? SiteName : writer;
            movie.AddStudio(maker);
            movie.AddCollection(maker);

            if (article["tags"] is JArray tags)
            {
                foreach (var tag in tags)
                {
                    var genre = (string)tag["name"];
                    if (!string.IsNullOrEmpty(genre))
                    {
                        movie.AddGenre(genre);
                    }
                }
            }

            if (DateParser.TryParseInvariant((string)article["release_date"], out var published))
            {
                movie.PremiereDate = published;
                movie.ProductionYear = published.Year;
            }

            if (TimeSpan.TryParse((string)article["duration"], CultureInfo.InvariantCulture, out var runtime) && runtime > TimeSpan.Zero)
            {
                movie.RunTimeTicks = runtime.Ticks;
            }

            var cover = ArticleImage(article);
            if (!string.IsNullOrEmpty(cover))
            {
                movie.SetImage(new ItemImageInfo { Path = cover, Type = ImageType.Primary }, 0);
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (siteNum == null || sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneURL = ResolveUrl(siteNum, sceneID[0]);
            if (string.IsNullOrEmpty(sceneURL))
            {
                return result;
            }

            var article = await LoadArticleAsync(sceneURL, cancellationToken).ConfigureAwait(false);
            var cover = ArticleImage(article);
            if (!string.IsNullOrEmpty(cover))
            {
                result.Add(new RemoteImageInfo { Type = ImageType.Primary, Url = cover });
                result.Add(new RemoteImageInfo { Type = ImageType.Backdrop, Url = cover });
            }

            return result;
        }

        internal static void ResetPageCache()
        {
            PageCache.Clear();
        }

        private static async Task<JObject> LoadArticleAsync(string url, CancellationToken cancellationToken)
        {
            if (TryGetCachedArticle(url, out var cached))
            {
                return cached;
            }

            await WaitRequestSlotAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var doc = await Fetcher.Html(url, cancellationToken).ConfigureAwait(false);
                var article = ReadArticle(doc);
                if (article != null)
                {
                    StoreArticle(url, article);
                }

                return article;
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                Logger.Error($"FC2CMADB load error: \"{LogRedaction.SanitizeUrl(url)}\" ({LogRedaction.SanitizeException(e)})");
                return null;
            }
        }

        private static async Task WaitRequestSlotAsync(CancellationToken cancellationToken)
        {
            await RequestSlot.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var intervalMs = MinRequestIntervalMs - (DateTime.UtcNow - lastRequestUtc).TotalMilliseconds;
                if (intervalMs > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), cancellationToken).ConfigureAwait(false);
                }

                lastRequestUtc = DateTime.UtcNow;
            }
            finally
            {
                RequestSlot.Release();
            }
        }

        private static bool TryGetCachedArticle(string url, out JObject article)
        {
            if (PageCache.TryGetValue(url, out var entry) && entry.ExpiresUtc > DateTime.UtcNow)
            {
                article = entry.Article;
                return true;
            }

            article = null;
            return false;
        }

        private static void StoreArticle(string url, JObject article)
        {
            var now = DateTime.UtcNow;
            foreach (var stale in PageCache.Where(o => o.Value.ExpiresUtc <= now).Select(o => o.Key).ToList())
            {
                PageCache.TryRemove(stale, out _);
            }

            PageCache[url] = (article, now + PageCacheLifetime);
        }

        private static JObject ReadArticle(HtmlNode doc)
        {
            var script = doc.SelectSingleNode("//script[@data-page='app']");
            var text = script?.InnerText;
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                var root = JObject.Parse(text);
                return root["props"]?["article"] as JObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string ArticleTitle(JObject article)
        {
            var title = (string)article?["title"];
            return string.IsNullOrWhiteSpace(title) ? string.Empty : title.Trim();
        }

        private static string ArticleImage(JObject article)
        {
            var image = (string)article?["image_url"];
            if (string.IsNullOrWhiteSpace(image))
            {
                return string.Empty;
            }

            return image.Replace("/w276/", "/w780/", StringComparison.Ordinal);
        }

        private static string BuildArticleUrl(int[] siteNum, string number)
            => $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/articles/{number}";

        private static string ResolveSearchUrl(int[] siteNum, string searchTitle)
        {
            var value = searchTitle.Trim();
            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            var number = ExtractNumber(value);
            return string.IsNullOrEmpty(number) ? string.Empty : BuildArticleUrl(siteNum, number);
        }

        private static string ResolveUrl(int[] siteNum, string sceneId)
        {
            var value = Helper.Decode(sceneId);
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            var match = ArticleRegex.Match(value);
            var number = match.Success ? match.Groups["id"].Value : ExtractNumber(value);
            return string.IsNullOrEmpty(number) ? string.Empty : BuildArticleUrl(siteNum, number);
        }

        private static string ExtractNumber(string input)
        {
            var match = Fc2NumberRegex.Match(input ?? string.Empty);
            return match.Success ? match.Groups["num"].Value : string.Empty;
        }
    }
}
