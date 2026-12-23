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
    internal class SiteGirlsOutWest : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            // The tour has a search page; pagination plus a title filter stays as the fallback.
            var searchUrl = "https://tour.girlsoutwest.com/search.php?query=" + Uri.EscapeDataString(searchTitle);
            var searchHttp = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
            if (searchHttp.IsOK)
            {
                var searchDoc = HTML.ElementFromString(searchHttp.Content);
                foreach (var card in searchDoc.SelectNodesSafe("//div[contains(@class, 'allVideos')]//a[contains(@href, '/trailers/')]"))
                {
                    AddCard(result, card, siteNum);
                }
            }

            if (result.Any())
            {
                return result;
            }

            var titleTokens = searchTitle.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (var page = 1; page <= 5; page++)
            {
                var pageUrl = $"https://tour.girlsoutwest.com/categories/Movies_{page}_d.html";
                var httpResult = await HTTP.Request(pageUrl, HttpMethod.Get, cancellationToken);
                if (!httpResult.IsOK)
                {
                    break;
                }

                var pageDoc = HTML.ElementFromString(httpResult.Content);
                var cards = pageDoc.SelectNodesSafe("//a[contains(@href, '/trailers/')]");
                if (!cards.Any())
                {
                    break;
                }

                foreach (var card in cards)
                {
                    var href = card.GetAttributeValue("href", string.Empty);
                    if (string.IsNullOrEmpty(href))
                    {
                        continue;
                    }

                    var cardTitle = card.InnerText.Trim();
                    var haystack = string.IsNullOrEmpty(cardTitle) ? href : cardTitle;
                    if (!titleTokens.All(t => haystack.ToLowerInvariant().Contains(t, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    AddCard(result, card, siteNum);
                }

                if (result.Count >= 10)
                {
                    break;
                }
            }

            return result;
        }

        private static void AddCard(List<RemoteSearchResult> result, HtmlNode card, int[] siteNum)
        {
            var href = card.GetAttributeValue("href", string.Empty);
            if (string.IsNullOrEmpty(href))
            {
                return;
            }

            var baseUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum));
            var sceneUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? href : baseUrl + href;
            var encoded = Helper.Encode(sceneUrl);
            if (result.Any(r => r.ProviderIds.First().Value == encoded))
            {
                return;
            }

            var cardTitle = card.InnerText.Trim();
            result.Add(new RemoteSearchResult
            {
                ProviderIds = { { Plugin.Instance.Name, encoded } },
                Name = $"{cardTitle} [GirlsOutWest]",
                SearchProviderName = Plugin.Instance.Name,
                ImageUrl = Helper.GetImageURL(card, baseUrl),
            });
        }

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
            movie.Name = detailsPageElements.SelectSingleNode("//meta[@name='twitter:title']")?.GetAttributeValue("content", string.Empty).Trim();
            movie.AddStudio("GirlsOutWest");

            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            var dateNode = detailsPageElements.SelectSingleNode("//div[@class='trailer topSpace']/div[2]/p");
            if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Split('\\')[1].Trim(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            movie.AddGenre("Amateur");
            movie.AddGenre("Australian");

            var actorNodes = detailsPageElements.SelectNodes("//div[@class='trailer topSpace']/div[2]/p/a");
            if (actorNodes != null)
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

                foreach (var actor in actorNodes)
                {
                    string actorName = actor.InnerText.Trim();
                    string actorPageUrl = actor.GetAttributeValue("href", string.Empty);
                    string actorPhotoUrl = string.Empty;
                    var actorHttp = await HTTP.Request(actorPageUrl, HttpMethod.Get, cancellationToken);
                    if (actorHttp.IsOK)
                    {
                        var actorPage = HTML.ElementFromString(actorHttp.Content);
                        actorPhotoUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + actorPage.SelectSingleNode("//div[@class='profilePic']/img")?.GetAttributeValue("src0_3x", string.Empty);
                    }

                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actorName, Type = PlatformAdapter.Actor, ImageUrl = actorPhotoUrl });
                }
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

            // Selector from the TPDB scraper: //div[@class="player-thumb"]//img/@src0_3x.
            var imageNodes = detailsPageElements.SelectNodes("//div[contains(@class, 'player-thumb')]//img");
            if (imageNodes != null)
            {
                foreach (var img in imageNodes)
                {
                    var imagePath = img.GetAttributeValue("src0_3x", null)
                        ?? img.GetAttributeValue("src0_2x", null)
                        ?? img.GetAttributeValue("src0_1x", null)
                        ?? Helper.GetImageURL(img, null);
                    if (string.IsNullOrEmpty(imagePath))
                    {
                        continue;
                    }

                    images.Add(new RemoteImageInfo
                    {
                        Url = imagePath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? imagePath
                            : Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + imagePath,
                        Type = ImageType.Primary,
                    });
                }
            }

            if (images.Any())
            {
                images.First().Type = ImageType.Primary;
            }

            return images;
        }
    }
}
