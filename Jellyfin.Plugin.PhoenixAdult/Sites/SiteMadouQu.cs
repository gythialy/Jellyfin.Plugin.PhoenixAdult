using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// MadouQu is a Chinese site; the scene id is the slug and the meta tags carry code, title,
    /// actress, cover and release date, which is steadier than parsing the body.
    /// </summary>
    internal class SiteMadouQu : IProviderBase
    {
        // The image CDN moved from md.hm1225.cyou to img.madouqu.com; old meta tags still
        // point at the retired host, which now redirects to an HTML parking page.
        private const string LegacyImageHost = "https://md.hm1225.cyou";
        private const string ImageHost = "https://img.madouqu.com";

        private static readonly Regex NumberRegex = new Regex(@"番[號号][：:]\s*([^\s]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TitleRegex = new Regex(@"片名[：:]\s*(.+?)(?=\s+[^\s：:]{1,10}[：:]|$)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex ActressRegex = new Regex(@"女郎[：:]\s*(.+?)(?=\s+[^\s：:]{1,10}[：:]|$)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// Code shapes (MD-0218 / MD0218 / MD_0334 / MD 0218). Titles mix them and WordPress does not
        /// normalise codes, so every shape has to be tried.
        /// </summary>
        private static readonly Regex CodeRegex = new Regex(
            @"^(?<label>[A-Za-z0-9]*?[A-Za-z])[-_ ]?(?<number>[0-9]{2,6})$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var searchUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum));
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variant in GetSearchVariants(searchTitle))
            {
                var searchData = await Fetcher.Html(searchUrl + Uri.EscapeDataString(variant), cancellationToken).ConfigureAwait(false);

                foreach (var item in ParseSearchResults(searchData))
                {
                    var sceneId = item.ProviderIds.TryGetValue(Plugin.Instance.Name, out var value) ? value : null;
                    if (string.IsNullOrEmpty(sceneId) || seenIds.Add(sceneId))
                    {
                        result.Add(item);
                    }
                }

                if (result.Count > 0)
                {
                    // One code has one item, so any shape that hits ends the search.
                    break;
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            var description = sceneData.SelectSingleText("//meta[@property='og:description']/@content");
            if (string.IsNullOrEmpty(description))
            {
                description = sceneData.SelectSingleText("//meta[@name='description']/@content");
            }

            var number = NumberRegex.Match(description).Groups[1].Value.Trim();
            var title = TitleRegex.Match(description).Groups[1].Value.Trim();
            var actresses = ActressRegex.Match(description).Groups[1].Value.Trim();

            if (string.IsNullOrEmpty(title))
            {
                title = sceneData.SelectSingleText("//meta[@property='og:title']/@content").Trim();
            }

            if (string.IsNullOrEmpty(title))
            {
                title = sceneData.SelectSingleText("//title").Trim();
            }

            result.Item.Name = title;
            result.Item.ExternalId = sceneURL;
            result.Item.AddStudio("MadouQu");

            if (!string.IsNullOrEmpty(number))
            {
                result.Item.SetProviderId(Plugin.Instance.Name, Helper.Encode(new Uri(sceneURL).AbsolutePath));
                result.Item.OfficialRating = null;
                result.Item.OriginalTitle = number;
            }

            var cover = CurrentCoverUrl(sceneData.SelectSingleText("//meta[@property='og:image']/@content"));
            if (!string.IsNullOrEmpty(cover))
            {
                result.Item.SetImage(new ItemImageInfo { Path = cover, Type = ImageType.Primary }, 0);
            }

            // The meta tag is gone on current pages; the first <time> before the title is the release date.
            var publishedAt = sceneData.SelectSingleText("//meta[@property='article:published_time']/@content");
            if (string.IsNullOrEmpty(publishedAt))
            {
                publishedAt = sceneData.SelectSingleText("//h1/preceding::time[1]/@datetime");
            }

            if (DateParser.TryParseInvariant(publishedAt, out var releaseDate))
            {
                result.Item.PremiereDate = releaseDate;
            }

            foreach (var tag in sceneData.SelectNodesSafe("//div[contains(@class, 'entry-tags')]/a"))
            {
                var genre = tag.InnerText.Trim();
                if (!string.IsNullOrEmpty(genre))
                {
                    result.Item.AddGenre(genre);
                }
            }

            foreach (var actress in actresses.Split(new[] { '、', '，', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = actress.Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = name, Type = PlatformAdapter.Actor });
                }
            }

            return result;
        }

        private static string CurrentCoverUrl(string cover)
            => string.IsNullOrEmpty(cover) || !cover.StartsWith(LegacyImageHost, StringComparison.OrdinalIgnoreCase)
                ? cover
                : ImageHost + cover.Substring(LegacyImageHost.Length);

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);
            var cover = CurrentCoverUrl(sceneData.SelectSingleText("//meta[@property='og:image']/@content"));
            if (!string.IsNullOrEmpty(cover))
            {
                result.Add(new RemoteImageInfo { Type = ImageType.Primary, Url = cover });
                result.Add(new RemoteImageInfo { Type = ImageType.Backdrop, Url = cover });
            }

            return result;
        }

        /// <summary>
        /// Search term shapes for a code: compact first, hyphenated second, raw last;
        /// a plain title has a single candidate.
        /// </summary>
        /// <param name="searchTitle">Search term from the caller.</param>
        /// <returns>Ordered, deduplicated terms.</returns>
        internal static IReadOnlyList<string> GetSearchVariants(string searchTitle)
        {
            var variants = new List<string>();
            if (string.IsNullOrWhiteSpace(searchTitle))
            {
                return variants;
            }

            var trimmed = searchTitle.Trim();
            var code = CodeRegex.Match(trimmed);
            if (code.Success && code.Groups["label"].Value.Length <= 10)
            {
                var label = code.Groups["label"].Value;
                var number = code.Groups["number"].Value;
                variants.Add($"{label}{number}");
                variants.Add($"{label}-{number}");
            }

            variants.Add(trimmed);
            return variants.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Parse the search result list; the current template uses resource-card items
        /// without an article id. The old template still parses.
        /// </summary>
        /// <param name="searchData">Search result DOM.</param>
        /// <returns>Result items.</returns>
        private static List<RemoteSearchResult> ParseSearchResults(HtmlNode searchData)
        {
            var result = new List<RemoteSearchResult>();
            if (searchData == null)
            {
                return result;
            }

            foreach (var node in searchData.SelectNodesSafe("//article[contains(@class, 'resource-card') or starts-with(@id, 'post-')]"))
            {
                var href = node.SelectSingleText(".//h2//a/@href");
                if (string.IsNullOrEmpty(href))
                {
                    href = node.SelectSingleText(".//a[contains(@class, 'cover-link')]/@href");
                }

                if (string.IsNullOrEmpty(href))
                {
                    href = node.SelectSingleText(".//div[contains(@class, 'entry-media')]//a/@href");
                }

                if (string.IsNullOrEmpty(href))
                {
                    continue;
                }

                var name = WebUtility.HtmlDecode(node.SelectSingleText(".//img/@alt")).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    name = WebUtility.HtmlDecode(node.SelectSingleText(".//h2//a")).Trim();
                }

                var img = node.SelectSingleText(".//img/@src");
                if (string.IsNullOrEmpty(img))
                {
                    img = node.SelectSingleText(".//img/@data-src");
                }

                result.Add(new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, Helper.Encode(new Uri(href).AbsolutePath) } },
                    Name = name,
                    ImageUrl = img,
                });
            }

            return result;
        }
    }
}
