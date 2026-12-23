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
    internal class NetworkPornWorld : IProviderBase
    {
        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (searchDate.HasValue)
            {
                var delta = DateTime.Today - searchDate.Value;
                int searchPage = Math.Max((int)Math.Ceiling((double)delta.Days / 99), 1);
                string searchName = searchTitle.ToLower().Split(' ')[0];
                string searchUrl = $"https://www.pornworld.com/new-videos/{searchPage}";

                var httpResult = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
                if (httpResult.IsOK)
                {
                    var searchResults = HTML.ElementFromString(httpResult.Content);
                    var searchNodes = searchResults.SelectNodes("//div[contains(concat(' ',normalize-space(@class),' '),' card-scene ')]");
                    if (searchNodes != null)
                    {
                        foreach (var node in searchNodes)
                        {
                            string titleNoFormatting = node.SelectSingleNode(".//div[@class='card-scene__text']/a")?.InnerText.Trim();
                            string sceneDateStr = node.SelectSingleNode(".//div[@class=\"label label--time\"][2]")?.InnerText.Trim();
                            if (DateParser.TryParseInvariant(sceneDateStr, out var sceneDate))
                            {
                                if (Math.Abs((searchDate.Value - sceneDate).Days) < 3)
                                {
                                    string url = node.SelectSingleNode(".//a")?.GetAttributeValue("href", string.Empty);
                                    string curId = Helper.Encode(url);
                                    result.Add(new RemoteSearchResult
                                    {
                                        ProviderIds = { { Plugin.Instance.Name, curId } },
                                        Name = $"{titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}] {sceneDateStr}",
                                        SearchProviderName = Plugin.Instance.Name,
                                        ImageUrl = Helper.GetImageURL(node, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                                    });
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                string sceneId = null;
                if (int.TryParse(searchTitle.Split(' ').FirstOrDefault() ?? string.Empty, out var id) && id > 1000)
                {
                    sceneId = id.ToString();
                    searchTitle = searchTitle.Replace(sceneId, string.Empty).Trim();
                }

                if (sceneId != null)
                {
                    string url = $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/watch/{sceneId}";
                    var httpResult = await HTTP.Request(url, HttpMethod.Get, cancellationToken);
                    if (httpResult.IsOK)
                    {
                        var detailsPageElements = HTML.ElementFromString(httpResult.Content);
                        string curId = Helper.Encode(url);
                        string titleNoFormatting = this.GetTitle(detailsPageElements, siteNum);
                        result.Add(new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, curId } },
                            Name = titleNoFormatting,
                            SearchProviderName = Plugin.Instance.Name,
                            ImageUrl = detailsPageElements.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", string.Empty),
                        });
                    }
                }
                else
                {
                    // Current template: /videos?q={term} with article.card.scene cards.
                    string searchUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + Uri.EscapeDataString(searchTitle.Replace(' ', '+'));
                    var httpResult = await HTTP.Request(searchUrl, HttpMethod.Get, cancellationToken);
                    if (httpResult.IsOK)
                    {
                        var searchResults = HTML.ElementFromString(httpResult.Content);
                        var searchNodes = searchResults.SelectNodes("//article[contains(concat(' ', normalize-space(@class), ' '), ' card scene ')]");
                        if (searchNodes != null)
                        {
                            foreach (var node in searchNodes)
                            {
                                var linkNode = node.SelectSingleNode(".//a[contains(@class, 'thumbnail-pic')]");
                                if (linkNode == null)
                                {
                                    continue;
                                }

                                var url = linkNode.GetAttributeValue("href", string.Empty);
                                if (string.IsNullOrEmpty(url))
                                {
                                    continue;
                                }

                                // Title: img[alt] or the card title link.
                                var titleNoFormatting = node.SelectSingleText(".//img/@alt");
                                if (string.IsNullOrEmpty(titleNoFormatting))
                                {
                                    titleNoFormatting = node.SelectSingleText(".//p[contains(@class, 'card-title')]/a");
                                }

                                // Date: div.release-date.
                                var releaseDate = string.Empty;
                                var dateNode = node.SelectSingleNode(".//div[contains(@class, 'release-date')]");
                                if (dateNode != null)
                                {
                                    var dateText = dateNode.InnerText.Trim();
                                    if (DateParser.TryParseInvariant(dateText, out var parsedDate))
                                    {
                                        releaseDate = parsedDate.ToString("yyyy-MM-dd");
                                    }
                                }

                                string curId = Helper.Encode(url);
                                result.Add(new RemoteSearchResult
                                {
                                    ProviderIds = { { Plugin.Instance.Name, curId } },
                                    Name = $"{titleNoFormatting} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}] {releaseDate}".Trim(),
                                    SearchProviderName = Plugin.Instance.Name,
                                    ImageUrl = Helper.GetImageURL(node, Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))),
                                });
                            }
                        }
                    }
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
            movie.Name = this.GetTitle(detailsPageElements, siteNum);

            var descriptionNode = detailsPageElements.SelectSingleNode("//div[text()='Description:']/following-sibling::div");
            if (descriptionNode != null)
            {
                movie.Overview = descriptionNode.InnerText.Trim();
            }

            movie.AddStudio("PornWorld");
            string tagline = Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            movie.AddStudio(tagline);

            var dateNode = detailsPageElements.SelectSingleNode("//i[contains(@class, 'bi-calendar')]");
            if (dateNode != null && DateParser.TryParseInvariant(dateNode.InnerText.Trim(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            var genreNodes = detailsPageElements.SelectNodes("//div[contains(@class, 'genres-list')]//a");
            if (genreNodes != null)
            {
                foreach (var genre in genreNodes)
                {
                    movie.AddGenre(genre.InnerText.Trim());
                }
            }

            var actorNodes = detailsPageElements.SelectNodes("//h1[contains(@class, 'watch__title')]//a");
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
                sceneUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)) + sceneUrl;
            }

            var httpResult = await HTTP.Request(sceneUrl, HttpMethod.Get, cancellationToken);
            if (!httpResult.IsOK)
            {
                return images;
            }

            var detailsPageElements = HTML.ElementFromString(httpResult.Content);

            var posterNode = detailsPageElements.SelectSingleNode("//video");
            if (posterNode != null)
            {
                // data-poster is a signed URL; decode entities so the query stays byte-identical,
                // otherwise the CDN answers 403.
                var posterUrl = System.Net.WebUtility.HtmlDecode(posterNode.GetAttributeValue("data-poster", string.Empty));
                if (!string.IsNullOrEmpty(posterUrl))
                {
                    images.Add(new RemoteImageInfo { Url = posterUrl, Type = ImageType.Primary });
                }
            }

            return images;
        }

        private string GetTitle(HtmlNode detailsPageElements, int[] siteNum)
        {
            string titleNoFormatting = Helper.ParseTitle(detailsPageElements.SelectSingleNode("//title")?.InnerText.Trim(), siteNum);
            return Regex.Replace(titleNoFormatting, @" - PornWorld$", string.Empty);
        }
    }
}
