using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class NetworkFemdomEmpire : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null)
            {
                return result;
            }

            var url = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + searchTitle;
            var data = await Fetcher.Html(url, cancellationToken).ConfigureAwait(false);

            var searchResults = data.SelectNodesSafe("//div[contains(@class, 'item') and contains(@class, 'hover')]");
            foreach (var searchResult in searchResults)
            {
                var sceneURL = new Uri(searchResult.SelectSingleText(".//a/@href"));
                string curID = Helper.Encode(sceneURL.AbsolutePath),
                    sceneName = searchResult.SelectSingleText(".//div[contains(@class, 'item-info')]//a"),
                    sceneDate = searchResult.SelectSingleText(".//span[@class='date']"),
                    scenePoster = string.Empty;

                var res = new RemoteSearchResult
                {
                    ProviderIds = { { Plugin.Instance.Name, curID } },
                    Name = sceneName,
                };

                var scenePosterNode = searchResult.SelectSingleNode(".//img");
                if (scenePosterNode.Attributes.Contains("src0_1x"))
                {
                    scenePoster = scenePosterNode.Attributes["src0_1x"].Value;
                }
                else
                {
                    if (scenePosterNode.Attributes.Contains("src"))
                    {
                        scenePoster = scenePosterNode.Attributes["src"].Value;
                    }
                }

                if (!string.IsNullOrEmpty(scenePoster))
                {
                    if (!scenePoster.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        scenePoster = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + scenePoster;
                    }

                    res.ImageUrl = scenePoster;
                }

                if (DateParser.TryParseExact(sceneDate, "MMMM d, yyyy") is DateTime sceneDateObj)
                {
                    res.PremiereDate = sceneDateObj;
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
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            result.Item.ExternalId = sceneURL;

            result.Item.Name = sceneData.SelectSingleText("//div[contains(@class, 'videoDetails')]//h3");
            result.Item.Overview = sceneData.SelectSingleText("//div[contains(@class, 'videoDetails')]//p");

            var dateNode = sceneData.SelectSingleText("//div[contains(@class, 'videoInfo')]//p");
            if (!string.IsNullOrEmpty(dateNode))
            {
                var date = dateNode.Replace("Date Added:", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
                if (DateParser.TryParseExact(date, "MMMM d, yyyy") is DateTime sceneDateObj)
                {
                    result.Item.PremiereDate = sceneDateObj;
                }
            }

            var genreNode = sceneData.SelectNodesSafe("//div[contains(@class, 'featuring')][2]//ul//li");
            foreach (var genreLink in genreNode)
            {
                var genreName = genreLink.InnerText
                    .Replace("categories:", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("tags:", string.Empty, StringComparison.OrdinalIgnoreCase);

                if (!string.IsNullOrEmpty(genreName))
                {
                    result.Item.AddGenre(genreName);
                }
            }

            result.Item.AddGenre("Femdom");

            var actorsNode = sceneData.SelectNodesSafe("//div[contains(@class, 'featuring')][1]/ul/li");
            foreach (var actorLink in actorsNode)
            {
                var actorName = actorLink.InnerText.Replace("Featuring:", string.Empty, StringComparison.OrdinalIgnoreCase);

                if (!string.IsNullOrEmpty(actorName))
                {
                    result.AddPerson(new PersonInfo
                    {
                        Name = actorName,
                    });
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

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            var image = sceneData.SelectSingleText("//a[@class='fake_trailer']//img/@src0_1x");
            if (!string.IsNullOrEmpty(image))
            {
                if (!image.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    image = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + image;
                }

                result.Add(new RemoteImageInfo
                {
                    Url = image,
                    Type = ImageType.Primary,
                });
                result.Add(new RemoteImageInfo
                {
                    Url = image,
                    Type = ImageType.Backdrop,
                });
            }

            return result;
        }
    }
}
