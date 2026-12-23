using System;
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
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class SiteLegalPorno : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var url = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + searchTitle;
            var data = await Fetcher.Html(url, cancellationToken).ConfigureAwait(false);

            // LegalPorno moved to AnalVids: an exact actor search redirects to a model page,
            // other terms return a list page.
            // Only cards inside the SCENES section are used.
            var scenesTitle = data.SelectSingleNode("//h2[contains(@class, 'section_title')][contains(text(), 'SCENES')]");
            HtmlAgilityPack.HtmlNodeCollection searchResults;
            if (scenesTitle != null)
            {
                searchResults = scenesTitle.SelectNodesSafe("./following-sibling::div//div[@data-content]");
            }
            else
            {
                searchResults = data.SelectNodesSafe("//div[@data-content]");
            }

            if (searchResults == null)
            {
                return result;
            }

            foreach (var searchResult in searchResults)
            {
                var sceneLink = searchResult.SelectSingleNode(".//a[contains(@href, '/watch/')]");
                if (sceneLink == null)
                {
                    continue;
                }

                var sceneURL = sceneLink.GetAttributeValue("href", string.Empty);
                if (string.IsNullOrEmpty(sceneURL))
                {
                    continue;
                }

                var sceneName = searchResult.SelectSingleText(".//div[contains(@class, 'card-scene__text')]//a").Trim();
                if (string.IsNullOrEmpty(sceneName))
                {
                    sceneName = sceneLink.GetAttributeValue("title", string.Empty).Trim();
                }

                if (string.IsNullOrEmpty(sceneName))
                {
                    continue;
                }

                var res = new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, Helper.Encode(sceneURL) } },
                    Name = sceneName,
                };

                var poster = searchResult.SelectSingleNode(".//img");
                if (poster != null)
                {
                    var imageURL = poster.GetAttributeValue("data-src", string.Empty);
                    if (string.IsNullOrEmpty(imageURL))
                    {
                        imageURL = poster.GetAttributeValue("src", string.Empty);
                    }

                    if (!string.IsNullOrEmpty(imageURL) && !imageURL.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        res.ImageUrl = imageURL;
                    }
                }

                result.Add(res);
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            if (sceneID == null)
            {
                return result;
            }

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = "https://www.analvids.com" + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            result.Item.ExternalId = sceneURL;
            result.Item.AddStudio("LegalPorno");

            // Title: h1.watch__title nests model and featuring spans;
            // strip them like SiteAnalVids does.
            var titleNode = sceneData.SelectSingleNode("//h1[contains(@class, 'watch__title')]");
            if (titleNode != null)
            {
                var titleText = System.Net.WebUtility.HtmlDecode(titleNode.InnerText).Trim();
                titleText = titleText.Split(new[] { "featuring" }, StringSplitOptions.None)[0].Trim();
                if (!string.IsNullOrEmpty(titleText))
                {
                    result.Item.Name = titleText;
                }
            }

            // Studio
            var studioLink = sceneData.SelectSingleNode("//a[contains(@href, '/studios/')]");
            if (studioLink != null)
            {
                var studioName = studioLink.InnerText.Trim();
                if (!string.IsNullOrEmpty(studioName))
                {
                    result.Item.AddStudio(studioName);
                }
            }

            // Date.
            var dateNode = sceneData.SelectSingleNode("//i[contains(@class, 'bi-calendar3')]");
            var sceneDate = dateNode?.InnerText.Trim() ?? string.Empty;
            if (DateParser.TryParseExact(sceneDate, "yyyy-MM-dd") is DateTime sceneDateObj)
            {
                result.Item.PremiereDate = sceneDateObj;
            }

            // Genres.
            var genreNodes = sceneData.SelectNodesSafe("//a[contains(@href, '/genre/')]");
            foreach (var genreLink in genreNodes)
            {
                var genreName = genreLink.InnerText.Trim();
                if (!string.IsNullOrEmpty(genreName))
                {
                    result.Item.AddGenre(genreName);
                }
            }

            // Actors: model links inside h1.
            var actorNodes = sceneData.SelectNodesSafe("//h1[contains(@class, 'watch__title')]//a[contains(@href, '/model/')]");
            foreach (var actorLink in actorNodes)
            {
                var actorName = actorLink.InnerText.Trim();
                if (string.IsNullOrEmpty(actorName))
                {
                    continue;
                }

                var actor = new PersonInfo
                {
                    Name = actorName,
                };

                var modelURL = actorLink.GetAttributeValue("href", string.Empty);
                if (!string.IsNullOrEmpty(modelURL))
                {
                    var actorPage = await Fetcher.Html(modelURL, cancellationToken).ConfigureAwait(false);
                    var actorPhoto = actorPage.SelectSingleText("//img[contains(@class, 'model')]/@src");
                    if (string.IsNullOrEmpty(actorPhoto))
                    {
                        actorPhoto = actorPage.SelectSingleText("//div[contains(@class, 'model')]//img/@src");
                    }

                    if (!string.IsNullOrEmpty(actorPhoto) && !actorPhoto.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        actor.ImageUrl = actorPhoto;
                    }
                }

                result.AddPerson(actor);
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

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = "https://www.analvids.com" + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            // Main image: video[data-poster].
            // The signature covers the query string (removing it returns 403), so keep the URL verbatim.
            // Decode entities as well.
            var posterNode = sceneData.SelectSingleNode("//video[contains(@data-poster, 'http')]");
            if (posterNode != null)
            {
                var poster = System.Net.WebUtility.HtmlDecode(posterNode.GetAttributeValue("data-poster", string.Empty));
                if (!string.IsNullOrEmpty(poster))
                {
                    result.Add(new RemoteImageInfo
                    {
                        Url = poster,
                        Type = ImageType.Primary,
                    });
                    result.Add(new RemoteImageInfo
                    {
                        Url = poster,
                        Type = ImageType.Backdrop,
                    });
                }
            }

            return result;
        }
    }
}
