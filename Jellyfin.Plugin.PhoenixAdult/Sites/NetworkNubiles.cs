using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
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
    internal class NetworkNubiles : IProviderBase
    {
        private static readonly IDictionary<string, string> Headers = new Dictionary<string, string>
        {
            { "Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8" },
            { "Accept-Language", "en-US,en;q=0.9" },
            { "Sec-Ch-Ua", "\"Microsoft Edge\";v=\"107\", \"Chromium\";v=\"107\", \"Not=A?Brand\";v=\"24\"" },
            { "Sec-Ch-Ua-Mobile", "?0" },
            { "Sec-Ch-Ua-Platform", "\"Windows\"" },
            { "Sec-Fetch-Dest", "document" },
            { "Sec-Fetch-Mode", "navigate" },
            { "Sec-Fetch-Site", "none" },
            { "Sec-Fetch-User", "?1" },
            { "Upgrade-Insecure-Requests", "1" },
        };

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var cookies = await GetCookies(siteNum, cancellationToken).ConfigureAwait(false);

            if (searchDate.HasValue)
            {
                var date = searchDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var url = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + $"date/{date}/{date}";
                var data = await Fetcher.Html(url, cancellationToken, Headers, cookies).ConfigureAwait(false);

                var searchResults = data.SelectNodesSafe("//div[contains(@class, 'content-grid-item')]");
                foreach (var searchResult in searchResults)
                {
                    var sceneNum = searchResult.SelectSingleText(".//span[@class='title']/a/@href").Split('/')[3];
                    var sceneURL = new Uri(Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + $"watch/{sceneNum}");
                    string curID = Helper.Encode(sceneURL.AbsolutePath),
                        sceneName = searchResult.SelectSingleText(".//span[@class='title']/a | //h2"),
                        posterURL = searchResult.SelectSingleText(".//picture/img/@data-srcset").Split(",")[0].Split(" ")[0],
                        sceneDate = searchResult.SelectSingleText(".//span[@class='date']");

                    var res = new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curID } },
                        Name = sceneName,
                        ImageUrl = posterURL,
                    };

                    if (DateParser.TryParseExact(sceneDate, "MMM d, yyyy") is DateTime sceneDateObj)
                    {
                        res.PremiereDate = sceneDateObj;
                    }

                    result.Add(res);
                }
            }
            else
            {
                if (int.TryParse(searchTitle.Split()[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sceneNum))
                {
                    var url = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + $"watch/{sceneNum}";
                    var sceneURL = new Uri(url);
                    var sceneID = new string[] { Helper.Encode(sceneURL.AbsolutePath) };

                    var searchResult = await Helper.GetSearchResultsFromUpdate(this, siteNum, sceneID.ToArray(), searchDate, cancellationToken).ConfigureAwait(false);
                    if (searchResult.Any())
                    {
                        result.AddRange(searchResult);
                    }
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

            var cookies = await GetCookies(siteNum, cancellationToken).ConfigureAwait(false);

            var sceneURL = Helper.Decode(sceneID[0]);
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken, Headers, cookies).ConfigureAwait(false);

            result.Item.ExternalId = sceneURL;

            result.Item.Name = sceneData.SelectSingleText("//div[contains(@class, 'content-pane-title')]//h2");
            var description = sceneData.SelectSingleText("//div[@class='col-12 content-pane-column']/div");
            if (string.IsNullOrEmpty(description))
            {
                var paragraphs = sceneData.SelectNodesSafe("//div[@class='col-12 content-pane-column']//p");
                foreach (var paragraph in paragraphs)
                {
                    description += "\n\n" + paragraph.InnerText.Trim();
                }
            }

            if (!string.IsNullOrEmpty(description))
            {
                result.Item.Overview = description;
            }

            result.Item.AddStudio("Nubiles");

            var sceneDate = sceneData.SelectSingleText("//div[contains(@class, 'content-pane')]//span[@class='date']");
            if (DateParser.TryParseExact(sceneDate, "MMM d, yyyy") is DateTime sceneDateObj)
            {
                result.Item.PremiereDate = sceneDateObj;
            }

            var genreNode = sceneData.SelectNodesSafe("//div[@class='categories']/a");
            foreach (var genreLink in genreNode)
            {
                var genreName = genreLink.InnerText;

                result.Item.AddGenre(genreName);
            }

            var actorsNode = sceneData.SelectNodesSafe("//div[contains(@class, 'content-pane-performer')]/a");
            foreach (var actorLink in actorsNode)
            {
                string actorName = actorLink.InnerText,
                    actorPageURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + actorLink.Attributes["href"].Value;

                var actorPage = await Fetcher.Html(actorPageURL, cancellationToken, Headers, cookies).ConfigureAwait(false);
                var actorPhotoURL = "http:" + actorPage.SelectSingleText("//div[contains(@class, 'model-profile')]//img/@src");

                result.AddPerson(new PersonInfo
                {
                    Name = actorName,
                    ImageUrl = actorPhotoURL,
                });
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

            var cookies = await GetCookies(siteNum, cancellationToken).ConfigureAwait(false);

            var sceneURL = Helper.Decode(sceneID[0]);
            Logger.Debug($"SceneURL: {sceneURL}");
            if (!sceneURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                sceneURL = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneURL;
            }

            var sceneData = await Fetcher.Html(sceneURL, cancellationToken, Headers, cookies).ConfigureAwait(false);

            // The poster carries a signed query string; HAP hands it over with &amp; still encoded.
            var poster = WebUtility.HtmlDecode(sceneData.SelectSingleText("//video/@poster"));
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

            // The gallery lives on the scene's own host, not on a shared one.
            var photoHref = sceneData.SelectSingleText("//a[i[@class='icon-camera']]/@href");
            if (string.IsNullOrEmpty(photoHref))
            {
                return result;
            }

            var photoPageURL = new Uri(new Uri(sceneURL), photoHref).ToString();
            Logger.Debug($"Getting posters: {photoPageURL}");
            var photoPage = await Fetcher.Html(photoPageURL, cancellationToken, Headers, cookies).ConfigureAwait(false);
            var sceneImages = photoPage.SelectNodesSafe("//div[@class='img-wrapper']//img");
            foreach (var sceneImage in sceneImages)
            {
                var photoURL = WebUtility.HtmlDecode(sceneImage.GetAttributeValue("src", string.Empty)).Trim();
                if (photoURL.StartsWith("//", StringComparison.Ordinal))
                {
                    photoURL = $"https:{photoURL}";
                }

                // Lazy-loaded cards keep a data: placeholder; only real photo URLs are usable.
                if (!photoURL.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Logger.Debug($"Found poster: {photoURL}");
                result.Add(new RemoteImageInfo
                {
                    Url = photoURL,
                    Type = ImageType.Backdrop,
                });
                result.Add(new RemoteImageInfo
                {
                    Url = photoURL,
                    Type = ImageType.Primary,
                });
            }

            return result;
        }

        private static async Task<IDictionary<string, string>> GetCookies(int[] siteNum, CancellationToken cancellationToken)
        {
            var cookies = new Dictionary<string, string> { { "18-plus-modal", "hidden" } };
            var verifiedCookies = await CaptchaHelper.NCookies(siteNum, cancellationToken).ConfigureAwait(false);

            if (verifiedCookies != null)
            {
                foreach (var kvp in verifiedCookies)
                {
                    cookies[kvp.Key] = kvp.Value;
                }
            }

            return cookies;
        }
    }
}
