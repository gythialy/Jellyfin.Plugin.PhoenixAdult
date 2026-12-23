using System;
using System.Collections.Generic;
using System.Linq;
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
    internal class SiteBrandNewAmateurs : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            // No site search: browse /categories/movies/{page}/latest/ and filter by title.
            var searchTerms = searchTitle.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 3)
                .Select(t => t.ToLowerInvariant())
                .ToArray();
            if (searchTerms.Length == 0)
            {
                searchTerms = searchTitle.ToLowerInvariant().Split(' ');
            }

            for (var page = 1; page <= 5; page++)
            {
                var searchUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}{page}/latest/";
                var http = await HTTP.Request(searchUrl, cancellationToken);
                if (!http.IsOK)
                {
                    break;
                }

                var doc = new HtmlDocument();
                doc.LoadHtml(http.Content);

                var nodes = doc.DocumentNode.SelectNodes("//div[contains(@class, 'item-video')]");
                if (nodes == null)
                {
                    break;
                }

                foreach (var searchResult in nodes)
                {
                    var titleNode = searchResult.SelectSingleNode("./div[contains(@class, 'item-thumb')]//a");
                    var titleNoFormatting = titleNode?.GetAttributeValue("title", string.Empty).Trim();
                    if (string.IsNullOrEmpty(titleNoFormatting))
                    {
                        continue;
                    }

                    // Title filter: scene titles usually contain the term.
                    var haystack = titleNoFormatting.ToLowerInvariant();
                    if (searchTerms.Any() && !searchTerms.All(haystack.Contains))
                    {
                        continue;
                    }

                    var sceneURL = titleNode!.GetAttributeValue("href", string.Empty);
                    var curID = Helper.Encode(sceneURL);
                    var actorURL = Helper.Encode(searchUrl);
                    var releaseDate = searchDate.HasValue ? searchDate.Value.ToString("yyyy-MM-dd") : string.Empty;

                    var item = new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, $"{curID}|{releaseDate}|{actorURL}" } },
                        Name = $"{titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                        SearchProviderName = Plugin.Instance.Name,
                        ImageUrl = Helper.GetImageURL(searchResult, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                    };
                    result.Add(item);
                }

                // Once a page has matches, further pages rarely help.
                if (result.Count > 0 && page >= 2)
                {
                    break;
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();
            var movie = (Movie)result.Item;
            var providerIds = sceneID[0].Split('|');
            var sceneURL = Helper.Decode(providerIds[0]);
            movie.ExternalId = sceneURL;
            var actorURL = Helper.Decode(providerIds[2]);

            if (!sceneURL.StartsWith("http"))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var http = await HTTP.Request(sceneURL, cancellationToken);
            if (!http.IsOK)
            {
                return result;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(http.Content);

            movie.Name = doc.DocumentNode.SelectSingleNode("//h3")?.InnerText.Trim();
            var summaryNode = doc.DocumentNode.SelectSingleNode("//div[@class='videoDetails clear']/p");
            if (summaryNode != null)
            {
                movie.Overview = summaryNode.InnerText.Trim();
            }

            movie.AddStudio(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)));

            foreach (var genreLink in doc.DocumentNode.SelectNodes("//ul[./li[contains(., 'Tags:')]]//a"))
            {
                var genreName = genreLink.InnerText.Trim();
                if (!string.IsNullOrEmpty(genreName))
                {
                    movie.AddGenre(genreName);
                }
            }

            var actorHttp = await HTTP.Request(actorURL, cancellationToken);
            if (actorHttp.IsOK)
            {
                var actorDoc = new HtmlDocument();
                actorDoc.LoadHtml(actorHttp.Content);
                var actorName = actorDoc.DocumentNode.SelectSingleNode("//h3")?.InnerText.Trim();
                var actorPhotoNode = actorDoc.DocumentNode.SelectSingleNode("//div[@class='profile-pic']/img");
                var actorPhotoURL = actorPhotoNode?.GetAttributeValue("src0_3x", string.Empty);
                if (!actorPhotoURL.StartsWith("http"))
                {
                    actorPhotoURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + actorPhotoURL;
                }

                if (!string.IsNullOrEmpty(actorName))
                {
                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actorName, Type = PlatformAdapter.Actor, ImageUrl = actorPhotoURL });
                }
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();
            var providerIds = sceneID[0].Split('|');
            var sceneURL = Helper.Decode(providerIds[0]);

            if (!sceneURL.StartsWith("http"))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var http = await HTTP.Request(sceneURL, cancellationToken);
            if (http.IsOK)
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(http.Content);
                var imageNode = doc.DocumentNode.SelectSingleNode("//meta[contains(@name, 'twitter:image')]");
                if (imageNode != null)
                {
                    var imgUrl = imageNode.GetAttributeValue("content", string.Empty);
                    if (!imgUrl.StartsWith("http"))
                    {
                        imgUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + imgUrl;
                    }

                    images.Add(new RemoteImageInfo { Url = imgUrl, Type = ImageType.Primary });
                }
            }

            return images;
        }
    }
}
