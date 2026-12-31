using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class NetworkWowNetwork : IProviderBase
    {
        private const int MaxSearchPages = 5;

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();

            // WordPress OR matching is unreliable, so search only the tail of the title:
            // the file name puts the title last, so take its last four words.
            searchTitle = Helper.GetSearchTitle(searchTitle, 4, fromEnd: true);

            // The theme's path search (/search/<term>/) answers directly; /?s= is blocked by the edge WAF.
            string searchUrl = string.Format(
                CultureInfo.InvariantCulture,
                Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)),
                Uri.EscapeDataString(searchTitle));

            var searchResults = await Fetcher.Html(searchUrl, cancellationToken).ConfigureAwait(false);
            var pages = new List<string> { searchUrl };
            var pageNodes = searchResults.SelectNodes("//div[@class='pagination']/ul/li/a");
            if (pageNodes != null)
            {
                pages.AddRange(pageNodes
                    .Select(p => p.GetAttributeValue("href", string.Empty))
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(MaxSearchPages - 1));
            }

            string siteName = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));

            foreach (var page in pages)
            {
                if (!page.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var pageResults = page.Equals(searchUrl, StringComparison.OrdinalIgnoreCase)
                    ? searchResults
                    : await Fetcher.Html(page, cancellationToken).ConfigureAwait(false);

                var searchNodes = pageResults.SelectNodes("//main//article[contains(@class,'thumb-block')]");
                if (searchNodes == null)
                {
                    continue;
                }

                foreach (var node in searchNodes)
                {
                    var linkNode = node.SelectSingleNode(".//a");
                    if (linkNode == null)
                    {
                        continue;
                    }

                    string titleNoFormatting = linkNode.GetAttributeValue("title", string.Empty).Trim();
                    string curId = Helper.Encode(linkNode.GetAttributeValue("href", string.Empty));
                    var imgNode = node.SelectSingleNode(".//img");
                    string imgUrl = imgNode?.GetAttributeValue("data-src", string.Empty) ?? string.Empty;
                    if (string.IsNullOrEmpty(imgUrl) || imgUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        imgUrl = imgNode?.GetAttributeValue("src", string.Empty) ?? string.Empty;
                    }

                    string image = Helper.Encode(imgUrl);

                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, $"{curId}|{image}" } },
                        Name = $"{titleNoFormatting} [{siteName}]",
                        ImageUrl = imgUrl,
                        SearchProviderName = Plugin.Instance.Name,
                    });
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            string[] providerIds = sceneID[0].Split('|');
            string sceneUrl = Helper.Decode(providerIds[0]);
            if (!sceneUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var detailsPageElements = await Fetcher.Html(sceneUrl, cancellationToken).ConfigureAwait(false);
            if (detailsPageElements.ChildNodes.Count == 0)
            {
                return result;
            }

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneUrl;
            var titleNode = detailsPageElements.SelectSingleNode("//h1[@class='entry-title']");
            if (titleNode != null)
            {
                movie.Name = titleNode.InnerText.Trim();
            }

            movie.AddStudio("WowNetwork");

            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            // Date: prefer the article:published_time meta, fall back to meta[itemprop=uploadDate].
            string dateText = detailsPageElements.SelectSingleText("//meta[@property='article:published_time']/@content");
            if (!string.IsNullOrEmpty(dateText) && DateParser.TryParseInvariant(dateText, out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }
            else
            {
                var uploadDate = detailsPageElements.SelectSingleText("//meta[@itemprop='uploadDate']/@content");
                var dateMatch = Regex.Match(uploadDate, @"(\d{4}-\d{2}-\d{2})");
                if (dateMatch.Success && DateParser.TryParseExact(dateMatch.Groups[1].Value, "yyyy-MM-dd") is DateTime uploadDateParsed)
                {
                    movie.PremiereDate = uploadDateParsed;
                    movie.ProductionYear = uploadDateParsed.Year;
                }
            }

            var genreNodes = detailsPageElements.SelectNodes("//div[@class='tags-list']/a//i[@class='fa fa-folder-open']/..");
            if (genreNodes != null)
            {
                foreach (var genre in genreNodes)
                {
                    string genreName = genre.InnerText.Replace("Movies", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(genreName))
                    {
                        movie.AddGenre(genreName);
                    }
                }
            }

            var actorNodes = detailsPageElements.SelectNodes("//div[@id='video-actors']//a");
            if (actorNodes != null)
            {
                foreach (var actor in actorNodes)
                {
                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actor.InnerText.Trim(), Type = PlatformAdapter.Actor });
                }
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();

            if (sceneID == null || sceneID.Length == 0)
            {
                return images;
            }

            string[] providerIds = sceneID[0].Split('|');
            string sceneUrl = Helper.Decode(providerIds[0]);
            if (!sceneUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            // Fallback: the cover saved during Search.
            string fallbackImage = providerIds.Length > 1 ? Helper.Decode(providerIds[1]) : string.Empty;
            if (string.IsNullOrEmpty(fallbackImage) || fallbackImage.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                fallbackImage = string.Empty;
            }

            var detailsPageElements = await Fetcher.Html(sceneUrl, cancellationToken).ConfigureAwait(false);
            if (detailsPageElements.ChildNodes.Count == 0)
            {
                // Scene page unavailable: use the cover saved during Search.
                if (!string.IsNullOrEmpty(fallbackImage))
                {
                    images.Add(new RemoteImageInfo { Url = fallbackImage, Type = ImageType.Primary });
                }

                return images;
            }

            // NextGen gallery: the original image of an album post.
            var galleryLinks = detailsPageElements.SelectNodes("//div[contains(@class,'ngg-galleryoverview')]//a/@href");
            var galleryImages = new List<string>();
            if (galleryLinks != null)
            {
                foreach (var link in galleryLinks)
                {
                    string url = link.GetAttributeValue("href", string.Empty);
                    if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        && url.Contains("/wp-content/gallery/", StringComparison.OrdinalIgnoreCase))
                    {
                        galleryImages.Add(url);
                    }
                }
            }

            if (galleryImages.Any())
            {
                images.Add(new RemoteImageInfo
                {
                    Url = galleryImages.First(),
                    Type = ImageType.Primary,
                });

                foreach (var url in galleryImages)
                {
                    images.Add(new RemoteImageInfo
                    {
                        Url = url,
                        Type = ImageType.Backdrop,
                    });
                }
            }
            else
            {
                // Movie post: og:image or the fp-splash data-src.
                string cover = detailsPageElements.SelectSingleText("//meta[@property='og:image']/@content");
                if (string.IsNullOrEmpty(cover))
                {
                    cover = detailsPageElements.SelectSingleNode("//img[contains(@class,'fp-splash')]")?.GetAttributeValue("data-src", string.Empty) ?? string.Empty;
                }

                if (string.IsNullOrEmpty(cover))
                {
                    cover = fallbackImage;
                }

                if (!string.IsNullOrEmpty(cover))
                {
                    images.Add(new RemoteImageInfo
                    {
                        Url = cover,
                        Type = ImageType.Primary,
                    });

                    images.Add(new RemoteImageInfo
                    {
                        Url = cover,
                        Type = ImageType.Backdrop,
                    });
                }
            }

            return images;
        }
    }
}
