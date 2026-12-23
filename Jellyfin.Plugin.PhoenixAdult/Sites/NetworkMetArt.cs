using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json.Linq;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    internal class NetworkMetArt : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();

            // MetArt ANDs the words, so a full mixed string returns nothing;
            // search the first two words (actors) and pick by date.
            searchTitle = Helper.GetSearchTitle(searchTitle, 2);

            string searchUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}/search-results?query%5BcontentType%5D=movies&searchPhrase={Uri.EscapeDataString(searchTitle)}";

            JObject searchResults;
            if (PhoenixAdult.Helpers.Utils.FlareSolverr.IsConfigured)
            {
                // MetArt family sites block direct requests, so use FlareSolverr.
                searchResults = await PhoenixAdult.Helpers.Utils.FlareSolverr.GetJson(searchUrl, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var httpResult = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
                if (!httpResult.IsOK)
                {
                    return result;
                }

                searchResults = JObject.Parse(httpResult.Content);
            }

            if (searchResults == null)
            {
                return result;
            }

            if (searchResults["items"] != null)
            {
                foreach (var searchResult in searchResults["items"])
                {
                    string subSite = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
                    string titleNoFormatting = searchResult["item"]["name"].ToString();
                    var sceneUrlParts = searchResult["item"]["path"].ToString().Split('/').Skip(1).ToArray();

                    // path looks like /model/{model}/movie/{date}/{scene}.
                    string sceneUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}/movie?name={sceneUrlParts[4]}&date={sceneUrlParts[3]}";
                    string curId = Helper.Encode(sceneUrl);
                    string releaseDate = string.Empty;
                    DateTime? premiereDate = null;
                    if (DateParser.TryParseInvariant(searchResult["item"]["publishedAt"].ToString(), out var parsedDate))
                    {
                        releaseDate = parsedDate.ToString("yyyy-MM-dd");
                        premiereDate = parsedDate;
                    }

                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curId } },
                        Name = $"{titleNoFormatting} [MetArt/{subSite}] {releaseDate}",
                        SearchProviderName = Plugin.Instance.Name,
                        PremiereDate = premiereDate,
                    });
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            result.HasMetadata = true;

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

            var detailsPageElements = JObject.Parse(httpResult.Content);

            var movie = (Movie)result.Item;
            movie.ExternalId = sceneUrl;
            movie.Name = detailsPageElements["name"].ToString();
            movie.Overview = detailsPageElements["description"].ToString();
            movie.AddStudio("MetArt");

            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            if (DateParser.TryParseInvariant(detailsPageElements["publishedAt"].ToString(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            foreach (var genre in detailsPageElements["tags"])
            {
                movie.AddGenre(genre.ToString().Capitalize());
            }

            movie.AddGenre("Glamorous");

            foreach (var actor in detailsPageElements["models"])
            {
                string actorName = actor["name"].ToString();
                string actorPhotoUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + actor["headshotImagePath"];
                ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actorName, Type = PlatformAdapter.Actor, ImageUrl = actorPhotoUrl });
            }

            foreach (var director in detailsPageElements["photographers"])
            {
                ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = director["name"].ToString(), Type = PlatformAdapter.Director });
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

            var detailsPageElements = JObject.Parse(httpResult.Content);

            string siteUUID = detailsPageElements["siteUUID"].ToString();
            string cdnUrl = $"https://cdn.metartnetwork.com/{siteUUID}";
            images.Add(new RemoteImageInfo { Url = cdnUrl + detailsPageElements["coverImagePath"], Type = ImageType.Primary });
            images.Add(new RemoteImageInfo { Url = cdnUrl + detailsPageElements["splashImagePath"] });

            return images;
        }
    }
}
