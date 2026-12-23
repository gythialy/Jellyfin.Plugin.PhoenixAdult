using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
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
    internal class SiteJesseLoadsMonsterFacials : IProviderBase
    {
        private static readonly Dictionary<string, List<string>> ActorsDB = new Dictionary<string, List<string>>
        {
            { "Aaliyah Love", new List<string> { "We Aaliyahlove" } }, { "Addison O'Riley", new List<string> { "This Addisonoriley" } },
            { "Alana Foxx", new List<string> { "Yes. Alanafoxx" } }, { "Alexandria Devine", new List<string> { "If Alexandriadevine" } },
        };

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            int idx = 1;
            string tourPageUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}/tour_{idx:D2}.html";
            var httpResult = await HTTP.Request(tourPageUrl, HttpMethod.Get, cancellationToken);
            while (httpResult.IsOK)
            {
                var tourPageElements = HTML.ElementFromString(httpResult.Content);
                var sceneResults = tourPageElements.SelectNodes("//table[@width='880']");
                if (sceneResults != null)
                {
                    foreach (var sceneResult in sceneResults)
                    {
                        string summary = Regex.Replace(sceneResult.SelectSingleNode(".//td[@height='105' or @height='90']")?.InnerText ?? string.Empty, @"\s+", " ").Trim();
                        string summaryId = Helper.Encode(summary);
                        string actorFirstName = summary.Split(' ')[0].Trim().ToLower();
                        string actorNameFromImg = sceneResult.SelectSingleNode(".//img[contains(@src, 'fft')]")?.GetAttributeValue("src", string.Empty).Split('_').Last().Split('.')[0].Trim().ToLower();
                        string actorName = $"{actorFirstName} {actorNameFromImg.Split(new[] { actorFirstName }, StringSplitOptions.None).Last()}".Capitalize();

                        var cleanActorName = ActorsDB.FirstOrDefault(a => a.Value.Any(v => v.ToLower().Contains(actorName.ToLower()))).Key ?? actorName;
                        string titleNoFormatting = string.Join(" and ", cleanActorName);

                        // imageUrl is part of the curId, so it must not change; the display image is resolved separately.
                        string imageUrl = sceneResult.SelectSingleNode(".//img[contains(@src, 'tour')][@width='400']")?.GetAttributeValue("src", string.Empty);
                        string posterUrl = string.IsNullOrEmpty(imageUrl)
                            ? null
                            : (imageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                                ? imageUrl
                                : Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + "/" + imageUrl.TrimStart('/'));
                        posterUrl ??= Helper.GetImageURL(sceneResult, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)));

                        string curId = Helper.Encode(imageUrl);

                        string releaseDate = string.Empty;
                        var dateNode = sceneResult.SelectSingleNode(".//preceding::b[contains(., 'Update')]");
                        if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Split(':').Last().Trim(), out var parsedDate))
                        {
                            releaseDate = parsedDate.ToString("yyyy-MM-dd");
                        }

                        result.Add(new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, $"{curId}|{releaseDate}|{Helper.Encode(string.Join("|", cleanActorName))}|{summaryId}" } },
                            Name = $"{titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}] {releaseDate}",
                            SearchProviderName = Plugin.Instance.Name,
                            ImageUrl = posterUrl,
                        });
                    }
                }

                idx++;
                tourPageUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}/tour_{idx:D2}.html";
                httpResult = await HTTP.Request(tourPageUrl, HttpMethod.Get, cancellationToken);
            }

            return result;
        }

        public Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            string[] providerIds = sceneID[0].Split('|');
            string sceneDate = providerIds[1];
            string[] actors = Helper.Decode(providerIds[2]).Split('|');
            string summary = Helper.Decode(providerIds[3]);

            var movie = (Movie)result.Item;
            movie.Name = $"{string.Join(" and ", actors)} from JesseLoadsMonsterFacials.com";
            movie.Overview = summary;
            movie.AddStudio("Jesse Loads Monster Facials");
            movie.AddStudio(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)));

            if (!string.IsNullOrEmpty(sceneDate) && DateParser.TryParseInvariant(sceneDate, out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            movie.AddGenre("Facial");

            foreach (var actor in actors)
            {
                if (actor != "Compilation")
                {
                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actor, Type = PlatformAdapter.Actor });
                }
            }

            return Task.FromResult(result);
        }

        public Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();
            string poster = Helper.Decode(sceneID[0].Split('|')[0]);
            if (!poster.StartsWith("http"))
            {
                poster = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}/{poster}";
            }

            images.Add(new RemoteImageInfo { Url = poster, Type = ImageType.Primary });
            return Task.FromResult<IEnumerable<RemoteImageInfo>>(images);
        }
    }
}
