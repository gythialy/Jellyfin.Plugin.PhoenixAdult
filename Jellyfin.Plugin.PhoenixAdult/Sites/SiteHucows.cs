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
    internal class SiteHucows : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            string searchUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + (searchDate.HasValue ? searchDate.Value.ToString("yyyy/MM") : $"?s={Uri.EscapeDataString(searchTitle)}");
            var httpResult = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return result;
            }

            var searchPageElements = HTML.ElementFromString(httpResult.Content);
            var searchNodes = searchPageElements.SelectNodes("//article");
            if (searchNodes != null)
            {
                foreach (var node in searchNodes)
                {
                    var sceneUrl = node.SelectSingleNode(".//a[2]")?.GetAttributeValue("href", string.Empty) ?? string.Empty;
                    string curId = Helper.Encode(sceneUrl);
                    string titleNoFormatting = node.SelectSingleNode(".//h1 | .//h2")?.InnerText.Trim();
                    string releaseDate = string.Empty;
                    var dateNode = node.SelectSingleNode(".//div[@itemprop='datePublished']");
                    if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Trim(), out var parsedDate))
                    {
                        releaseDate = parsedDate.ToString("yyyy-MM-dd");
                    }

                    string sceneId = "N/A";
                    var imgNode = node.SelectSingleNode(".//img");
                    if (imgNode != null)
                    {
                        sceneId = imgNode.GetAttributeValue("src", string.Empty).Split('/').Last().Split('.').First();
                    }

                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curId } },
                        Name = $"[{sceneId}] {titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}] {releaseDate}",
                        SearchProviderName = Plugin.Instance.Name,
                        ImageUrl = Helper.GetImageURL(node, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                    });
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            string sceneUrl = Helper.Decode(sceneID[0]);
            if (!sceneUrl.StartsWith("http"))
            {
                sceneUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return result;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneUrl;
            movie.Name = detailsPageElements.SelectSingleNode("//head/title")?.InnerText.Trim().Replace(" - HuCows.com", string.Empty).Capitalize();
            movie.AddStudio("HuCows");

            var dateNode = detailsPageElements.SelectSingleNode("//div[@itemprop='datePublished']");
            if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Trim().Replace("Release Date: ", string.Empty), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            var summaryNode = detailsPageElements.SelectSingleNode("//article/div[@class='entry-content']/p");
            if (summaryNode != null)
            {
                movie.Overview = summaryNode.InnerText.Trim();
            }

            var genres = new[] { "HuCows", "Breasts", "Nipples", "Nipple Torture", "Breast Torture", "Fetish", "BDSM" };
            foreach (var genre in genres)
            {
                movie.AddGenre(genre);
            }

            var genreNodes = detailsPageElements.SelectNodes("//div/span/a[@rel='category tag']");
            if (genreNodes != null)
            {
                foreach (var genre in genreNodes)
                {
                    movie.AddGenre(genre.InnerText.Trim());
                }
            }

            var actorNodes = detailsPageElements.SelectNodes("//a[@rel='tag']");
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
            string sceneUrl = Helper.Decode(sceneID[0]);
            if (!sceneUrl.StartsWith("http"))
            {
                sceneUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return images;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            var imageNodes = detailsPageElements.SelectNodes("//div/article/div/a[@class='lightboxhover']/img | //div/center/a/img[@class='lightboxhover']");
            if (imageNodes != null)
            {
                foreach (var img in imageNodes)
                {
                    images.Add(new RemoteImageInfo { Url = img.GetAttributeValue("src", string.Empty) });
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
