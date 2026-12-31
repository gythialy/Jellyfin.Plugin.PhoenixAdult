using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    internal class SiteHegre : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            if (searchDate.HasValue)
            {
                searchTitle += $"&year={searchDate.Value.Year}";
            }

            var url = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + searchTitle;
            var data = await Fetcher.Html(url, cancellationToken).ConfigureAwait(false);

            var searchResults = data.SelectNodesSafe("//div[contains(@class, 'item')]");
            foreach (var searchResult in searchResults)
            {
                var sceneURL = new Uri(Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + searchResult.SelectSingleText(".//a/@href"));
                if (sceneURL.AbsolutePath.Contains("/films/", StringComparison.OrdinalIgnoreCase) || sceneURL.AbsolutePath.Contains("/massage/", StringComparison.OrdinalIgnoreCase))
                {
                    string curID = Helper.Encode(sceneURL.AbsolutePath),
                        sceneName = searchResult.SelectSingleText(".//img/@alt"),
                        scenePoster = searchResult.SelectSingleText(".//img/@data-src"),
                        sceneDate = searchResult.SelectSingleText(".//div[@class='details']/span[last()]");

                    var res = new RemoteSearchResult
                    {
                        Name = sceneName,
                        ImageUrl = scenePoster,
                    };

                    if (!string.IsNullOrEmpty(sceneDate))
                    {
                        sceneDate = sceneDate
                            .Replace("nd", string.Empty, StringComparison.OrdinalIgnoreCase)
                            .Replace("th", string.Empty, StringComparison.OrdinalIgnoreCase)
                            .Replace("rd", string.Empty, StringComparison.OrdinalIgnoreCase)
                            .Replace("st", string.Empty, StringComparison.OrdinalIgnoreCase);
                        if (DateParser.TryParseExact(sceneDate, "MMM d, yyyy") is DateTime sceneDateObj)
                        {
                            res.PremiereDate = sceneDateObj;
                        }
                    }

                    res.ProviderIds.Add(Plugin.Instance.Name, curID);

                    result.Add(res);
                }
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

            result.Item.Name = sceneData.SelectSingleText("//meta[@property='og:title']/@content");

            // Take the body paragraphs only, skipping the subtitle and format list.
            var descriptionNodes = sceneData.SelectNodesSafe("//div[contains(@class, 'record-description-content')]//p");
            var description = string.Join(Environment.NewLine, descriptionNodes.Select(o => o.InnerText.Trim()).Where(o => !string.IsNullOrEmpty(o)));

            result.Item.Overview = description;

            result.Item.AddStudio("Hegre");

            var date = sceneData.SelectSingleText("//span[@class='date']");
            if (DateParser.TryParseExact(date, "MMMM d, yyyy") is DateTime sceneDateObj)
            {
                result.Item.PremiereDate = sceneDateObj;
            }

            var genreNode = sceneData.SelectNodesSafe("//a[@class='tag']");
            foreach (var genreLink in genreNode)
            {
                var genreName = genreLink.InnerText;

                result.Item.AddGenre(genreName);
            }

            var actorsNode = sceneData.SelectNodesSafe("//a[@class='record-model']");
            foreach (var actorLink in actorsNode)
            {
                var actor = new PersonInfo
                {
                    Name = actorLink.Attributes["title"].Value,
                    ImageUrl = actorLink.SelectSingleText(".//img/@src").Replace("150x", "480x", StringComparison.OrdinalIgnoreCase).Replace("240x", "480x", StringComparison.OrdinalIgnoreCase),
                };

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
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken).ConfigureAwait(false);

            var img = sceneData.SelectSingleText("//meta[@name='twitter:image']/@content");

            // board-image is 16:9 and poster-image is ~2:3; Jellyfin picks the first Primary,
            // so the landscape board goes first and the poster stays as an alternative.
            var boardImage = img.Replace("1600x", "1920x", StringComparison.OrdinalIgnoreCase);

            result.Add(new RemoteImageInfo
            {
                Url = boardImage,
                Type = ImageType.Primary,
            });
            result.Add(new RemoteImageInfo
            {
                Url = img
                    .Replace("board-image", "poster-image", StringComparison.OrdinalIgnoreCase)
                    .Replace("1600x", "640x", StringComparison.OrdinalIgnoreCase),
                Type = ImageType.Primary,
            });
            result.Add(new RemoteImageInfo
            {
                Url = boardImage,
                Type = ImageType.Backdrop,
            });

            return result;
        }
    }
}
