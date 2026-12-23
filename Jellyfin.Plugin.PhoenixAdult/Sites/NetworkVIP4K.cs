using System;
using System.Collections.Generic;
using System.Globalization;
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
    internal class NetworkVIP4K : IProviderBase
    {
        private static readonly Dictionary<string, List<string>> GenresDB = new Dictionary<string, List<string>>
        {
            { "Stuck 4k", new List<string> { "Stuck" } },
            { "Tutor 4k", new List<string> { "Tutor" } },
            { "Sis", new List<string> { "Step Sister" } },
            { "Shame 4k", new List<string> { "MILF" } },
            { "Mature 4k", new List<string> { "GILF" } },
            { "Pie 4K", new List<string> { "Creampie" } },
        };

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            string sceneID = null;
            string sceneURL = null;
            var parts = searchTitle.Split(' ');
            if (int.TryParse(parts[0], out var id) && id > 10)
            {
                sceneID = parts[0];
                searchTitle = searchTitle.Replace(sceneID, string.Empty).Trim();
                sceneURL = $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/en/videos/{sceneID}";
            }

            if (!string.IsNullOrEmpty(sceneURL))
            {
                var http = await HTTP.Request(sceneURL, cancellationToken);
                if (http.IsOK)
                {
                    var doc = new HtmlDocument();
                    doc.LoadHtml(http.Content);

                    var titleNode = doc.DocumentNode.SelectSingleNode("//title");
                    var titleNoFormatting = titleNode != null ? Helper.ParseTitle(titleNode.InnerText.Split('|').Last().Trim(), siteNum) : string.Empty;

                    var siteNameNode = doc.DocumentNode.SelectSingleNode("//a[@class='player-additional__site ph_register']");
                    var subSite = siteNameNode != null ? siteNameNode.InnerText.Trim() : Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));

                    var curID = Helper.Encode(sceneURL);

                    var dateNode = doc.DocumentNode.SelectSingleNode("//span[@class='player-additional__text']");
                    var releaseDate = string.Empty;
                    if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Trim(), out var parsedDate))
                    {
                        releaseDate = parsedDate.ToString("yyyy-MM-dd");
                    }

                    var score = 100;
                    if (searchDate.HasValue)
                    {
                        score -= LevenshteinDistance.Calculate(searchDate.Value.ToString("yyyy-MM-dd"), releaseDate);
                    }
                    else
                    {
                        score -= LevenshteinDistance.Calculate(searchTitle.ToLower(), titleNoFormatting.ToLower());
                    }

                    if (!subSite.Equals(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)), StringComparison.OrdinalIgnoreCase))
                    {
                        score--;
                    }

                    var posterNode = doc.DocumentNode.SelectSingleNode("//div[@class='player-item__block']//img");
                    var poster = posterNode?.GetAttributeValue("src", string.Empty) ?? string.Empty;
                    if (poster.StartsWith("//", StringComparison.Ordinal))
                    {
                        poster = $"https:{poster}";
                    }

                    var item = new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, $"{curID}|{releaseDate}" } },
                        Name = $"{titleNoFormatting} [{subSite}] {releaseDate}",
                        ImageUrl = poster,
                        SearchProviderName = Plugin.Instance.Name,
                    };
                    result.Add(item);
                }
            }
            else
            {
                var searchUrl = $"{Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum))}{Uri.EscapeDataString(searchTitle)}";
                var http = await HTTP.Request(searchUrl, cancellationToken);
                if (http.IsOK)
                {
                    var doc = new HtmlDocument();
                    doc.LoadHtml(http.Content);

                    foreach (var searchResultNode in doc.DocumentNode.SelectNodes("//div[@class='item__description']"))
                    {
                        var titleNode = searchResultNode.SelectSingleNode(".//a[@class='item__title']");
                        var titleNoFormatting = titleNode != null ? Helper.ParseTitle(titleNode.InnerText.Trim(), siteNum) : string.Empty;
                        sceneURL = $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}{titleNode.GetAttributeValue("href", string.Empty)}";

                        var siteNameNode = searchResultNode.SelectSingleNode(".//a[@class='item__site']");
                        var subSite = siteNameNode != null ? siteNameNode.InnerText.Trim() : Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));

                        var curID = Helper.Encode(sceneURL);
                        var releaseDate = searchDate.HasValue ? searchDate.Value.ToString("yyyy-MM-dd") : string.Empty;

                        var score = 100;
                        if (searchDate.HasValue)
                        {
                            score -= LevenshteinDistance.Calculate(searchDate.Value.ToString("yyyy-MM-dd"), releaseDate);
                        }
                        else
                        {
                            score -= LevenshteinDistance.Calculate(searchTitle.ToLower(), titleNoFormatting.ToLower());
                        }

                        if (!subSite.Equals(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)), StringComparison.OrdinalIgnoreCase))
                        {
                            score--;
                        }

                        var posterNode = searchResultNode.SelectSingleNode("./ancestor::div[@class='item']//div[@class='item__image']//img");
                        var poster = posterNode?.GetAttributeValue("src", string.Empty) ?? string.Empty;
                        if (poster.StartsWith("//", StringComparison.Ordinal))
                        {
                            poster = $"https:{poster}";
                        }

                        var item = new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, $"{curID}|{releaseDate}" } },
                            Name = $"{titleNoFormatting} [{subSite}] {releaseDate}",
                            ImageUrl = poster,
                            SearchProviderName = Plugin.Instance.Name,
                        };
                        result.Add(item);
                    }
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
            var sceneDate = providerIds[1];

            var http = await HTTP.Request(sceneURL, cancellationToken);
            if (!http.IsOK)
            {
                return result;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(http.Content);

            movie.ExternalId = sceneURL;

            var titleNode = doc.DocumentNode.SelectSingleNode("//title");
            if (titleNode != null)
            {
                movie.Name = Helper.ParseTitle(titleNode.InnerText.Split('|').Last().Trim(), siteNum);
            }

            var summaryNode = doc.DocumentNode.SelectSingleNode("//div[@class='player-description__text']");
            if (summaryNode != null)
            {
                movie.Overview = summaryNode.InnerText.Trim();
            }

            movie.AddStudio("VIP4K");

            var taglineNode = doc.DocumentNode.SelectSingleNode("//a[@class='player-additional__site ph_register']");
            if (taglineNode != null)
            {
                var tagline = taglineNode.InnerText.Trim();
                movie.Tagline = tagline;
                movie.AddStudio(tagline);
            }

            var dateNode = doc.DocumentNode.SelectSingleNode("//span[@class='player-additional__text']");
            if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Trim(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }
            else if (!string.IsNullOrEmpty(sceneDate) && DateParser.TryParseInvariant(sceneDate, out var parsedSceneDate))
            {
                movie.PremiereDate = parsedSceneDate;
                movie.ProductionYear = parsedSceneDate.Year;
            }

            var actorNodes = doc.DocumentNode.SelectNodes("//a[@class='player-description__model model ph_register']");
            if (actorNodes != null)
            {
                foreach (var actorLink in actorNodes)
                {
                    var actorNameNode = actorLink.SelectSingleNode(".//div[@class='model__name']");
                    if (actorNameNode != null)
                    {
                        var actorName = actorNameNode.InnerText.Trim();
                        ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actorName, Type = PlatformAdapter.Actor });
                    }
                }
            }

            var genres = new List<string>();
            if (GenresDB.TryGetValue(movie.Tagline, out var dbGenres))
            {
                genres.AddRange(dbGenres);
            }

            var genreNodes = doc.DocumentNode.SelectNodes("//div[@class='tags']/a");
            if (genreNodes != null)
            {
                foreach (var genreLink in genreNodes)
                {
                    var genreName = genreLink.InnerText.Replace("#", string.Empty).Trim();
                    genres.Add(genreName);
                }
            }

            foreach (var genre in genres.Distinct())
            {
                movie.AddGenre(genre);
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();
            var providerIds = sceneID[0].Split('|');
            var sceneURL = Helper.Decode(providerIds[0]);

            var http = await HTTP.Request(sceneURL, cancellationToken);
            if (http.IsOK)
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(http.Content);

                var imageNodes = doc.DocumentNode.SelectNodes("//div[@class='player-item__block']//img");
                if (imageNodes != null)
                {
                    var imageType = ImageType.Primary;
                    foreach (var img in imageNodes)
                    {
                        var imgUrl = img.GetAttributeValue("src", string.Empty);
                        if (imgUrl.StartsWith("//"))
                        {
                            imgUrl = $"https:{imgUrl}";
                        }

                        images.Add(new RemoteImageInfo
                        {
                            Url = imgUrl,
                            Type = imageType,
                        });
                        imageType = ImageType.Backdrop;
                    }
                }

                if (images.Count == 1)
                {
                    images.Add(new RemoteImageInfo
                    {
                        Url = images[0].Url,
                        Type = ImageType.Backdrop,
                    });
                }
            }

            return images;
        }
    }
}
