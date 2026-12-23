using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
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
    internal class NetworkThickCashOther : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            string directUrl = $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/videos/{this.Slugify(searchTitle)}.html";
            var searchResults = new List<string> { directUrl };

            var googleResults = await WebSearch.GetSearchResults(searchTitle, siteNum, cancellationToken);
            searchResults.AddRange(googleResults.Where(u => u.Contains("/videos/")));

            foreach (var sceneUrl in searchResults.Distinct())
            {
                try
                {
                    var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
                    if (httpResult.IsOK)
                    {
                        var scenePageElements = HTML.ElementFromString(httpResult.Content);
                        string titleNoFormatting = scenePageElements.SelectSingleNode("//h3[@class='top-title']")?.InnerText.Trim();
                        string curId = Helper.Encode(sceneUrl);
                        string releaseDate = searchDate?.ToString("yyyy-MM-dd") ?? string.Empty;

                        result.Add(new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, $"{curId}|{releaseDate}" } },
                            Name = $"{titleNoFormatting} [Thick Cash/{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                            SearchProviderName = Plugin.Instance.Name,
                            ImageUrl = Helper.GetImageURL(scenePageElements, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                        });
                    }
                }
                catch
                {
                }
            }

            string modelId;
            try
            {
                modelId = string.Join("-", searchTitle.Split(' ').Take(2));
            }
            catch
            {
                modelId = searchTitle.Split(' ').First();
            }

            string url = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}{modelId}.html";
            var modelHttp = await HTTP.Request(url, HttpMethod.Get, cancellationToken);
            if (modelHttp.IsOK)
            {
                var modelPageElements = HTML.ElementFromString(modelHttp.Content);

                // The old template uses div.model-grid//a; MilfAF puts cards in div.hover-video > a.
                var modelNodes = modelPageElements.SelectNodes("//div[@class='model-grid']//a | //div[contains(@class, 'hover-video')]/a");
                if (modelNodes != null)
                {
                    foreach (var node in modelNodes)
                    {
                        string sceneUrl = node.GetAttributeValue("href", string.Empty);
                        if (!searchResults.Contains(sceneUrl))
                        {
                            string titleNoFormatting = node.SelectSingleNode(".//h5")?.InnerText.Trim();
                            string curId = Helper.Encode(sceneUrl);
                            string releaseDate = searchDate?.ToString("yyyy-MM-dd") ?? string.Empty;
                            result.Add(new RemoteSearchResult
                            {
                                ProviderIds = { { Plugin.Instance.Name, $"{curId}|{releaseDate}" } },
                                Name = $"{titleNoFormatting} [Thick Cash/{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                                SearchProviderName = Plugin.Instance.Name,

                                // Thumbnails often sit in a sibling of the card link, so check the parent too.
                                ImageUrl = Helper.GetImageURL(node, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)))
                                    ?? Helper.GetImageURL(node.ParentNode, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                            });
                        }
                    }
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            string[] providerIds = sceneID[0].Split('|');
            string sceneUrl = Helper.Decode(providerIds[0]);
            if (!sceneUrl.StartsWith("http"))
            {
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            string sceneDate = providerIds.Length > 1 ? providerIds[1] : null;

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return result;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneUrl;
            movie.Name = detailsPageElements.SelectSingleNode("//h3[@class='top-title']")?.InnerText.Trim();
            movie.Overview = detailsPageElements.SelectSingleNode("//div[@class='player-box']//p")?.InnerText.Trim();
            movie.AddStudio("Thick Cash");

            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            if (!string.IsNullOrEmpty(sceneDate) && DateParser.TryParseInvariant(sceneDate, out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            var actorNodes = detailsPageElements.SelectNodes("//a[@class='tag'][contains(@href, 'models')]");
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
            string sceneUrl = Helper.Decode(sceneID[0].Split('|')[0]);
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

            var posterNode = detailsPageElements.SelectSingleNode("//video");
            var posterUrl = posterNode?.GetAttributeValue("poster", string.Empty);

            if (string.IsNullOrEmpty(posterUrl))
            {
                // MilfAF: the cover is og:image;
                // the site's own generic images must be skipped.
                var ogImage = detailsPageElements.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", string.Empty);
                if (!string.IsNullOrEmpty(ogImage) && ogImage.Contains("tour-content", StringComparison.OrdinalIgnoreCase))
                {
                    posterUrl = ogImage;
                }
            }

            if (!string.IsNullOrEmpty(posterUrl))
            {
                images.Add(new RemoteImageInfo { Url = posterUrl, Type = ImageType.Primary });
            }

            return images;
        }

        private string Slugify(string phrase)
        {
            string str = phrase.ToLowerInvariant();
            str = System.Text.Encoding.ASCII.GetString(System.Text.Encoding.GetEncoding("Cyrillic").GetBytes(str));
            str = System.Text.RegularExpressions.Regex.Replace(str, @"[^a-z0-9\s-]", string.Empty);
            str = System.Text.RegularExpressions.Regex.Replace(str, @"\s+", " ").Trim();
            str = str.Substring(0, str.Length <= 45 ? str.Length : 45).Trim();
            str = System.Text.RegularExpressions.Regex.Replace(str, @"\s", "-");
            return str;
        }
    }
}
