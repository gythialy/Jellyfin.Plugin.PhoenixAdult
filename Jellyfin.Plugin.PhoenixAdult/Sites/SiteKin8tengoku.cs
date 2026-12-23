using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Newtonsoft.Json;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// KIN8 redesigned movie pages with legacy HTML compatibility.
    /// </summary>
    internal class SiteKin8tengoku : IProviderBase
    {
        private const string MovieUrlFormat = "https://www.kin8tengoku.com/movie/{0}";
        private const string ThumbnailUrlFormat = "https://www.kin8tengoku.com/{0}/pht/1.jpg";
        private const string HtmlAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
        private const int MainCategoryLevel = 40;
        private const string GalleryCategoryKey = "op_flag_gallery";

        private static readonly Regex StoredIdRegex = new Regex(
            @"^(?:KIN8[-_])?(?<id>[0-9]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex SearchIdRegex = new Regex(
            @"^(?:KIN8[-_])?(?<id>[0-9]+)(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex MoviePathRegex = new Regex(
            @"/movie(?:pages)?/(?<id>[0-9]+)(?:/|$)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrWhiteSpace(searchTitle))
            {
                return result;
            }

            var idMatch = SearchIdRegex.Match(searchTitle);
            if (idMatch.Success)
            {
                var movieId = NormalizeMovieId(idMatch.Groups["id"].Value);
                var sceneUrl = GetMovieUrl(movieId);
                var page = await GetMoviePageAsync(sceneUrl, cancellationToken).ConfigureAwait(false);
                if (page != null)
                {
                    var title = GetTitle(page.Data, page.Document, siteNum);
                    if (!string.IsNullOrEmpty(title))
                    {
                        var releaseDate = GetReleaseDate(page.Data, page.Document);
                        var releaseDateText = releaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
                        var poster = page.Data != null
                            ? GetThumbnailUrl(NormalizeMovieId(page.Data.MovieId))
                            : GetHtmlPoster(page.Document, sceneUrl);
                        result.Add(new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, Helper.Encode(sceneUrl) } },
                            Name = $"{title} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}] {releaseDateText}".TrimEnd(),
                            SearchProviderName = Plugin.Instance.Name,
                            ImageUrl = poster,
                        });
                        return result;
                    }
                }

                searchTitle = searchTitle.Substring(idMatch.Length).Trim();
                if (string.IsNullOrEmpty(searchTitle))
                {
                    return result;
                }
            }

            var searchUrl = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + searchTitle.Replace(" ", "+");
            using (var http = await HTTP.Request(searchUrl, cancellationToken, HtmlHeaders(), cookies: null, maxResponseBytes: Rsc.MaxPageBytes).ConfigureAwait(false))
            {
                if (!http.IsOK)
                {
                    return result;
                }

                var document = HTML.ElementFromString(http.Content);
                var baseUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum));
                foreach (var searchResult in document.SelectNodes("//div[@class='movie_list']") ?? Enumerable.Empty<HtmlNode>())
                {
                    var link = searchResult.SelectSingleNode(".//div[@class='movielisttext03']/a");
                    var sceneUrl = NormalizeUrl(link?.GetAttributeValue("href", string.Empty), baseUrl);
                    var movieId = ParseMovieId(sceneUrl);
                    if (string.IsNullOrEmpty(movieId))
                    {
                        continue;
                    }

                    sceneUrl = GetMovieUrl(movieId);
                    if (result.Any(item => Helper.Decode(item.ProviderIds[Plugin.Instance.Name]) == sceneUrl))
                    {
                        continue;
                    }

                    var rawTitle = searchResult.SelectSingleNode(".//div[@class='movielisttext02']")?.InnerText.Trim();
                    if (string.IsNullOrEmpty(rawTitle))
                    {
                        continue;
                    }

                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, Helper.Encode(sceneUrl) } },
                        Name = $"{Helper.ParseTitle(rawTitle, siteNum)} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                        SearchProviderName = Plugin.Instance.Name,
                        ImageUrl = NormalizeUrl(Helper.GetImageURL(searchResult, baseUrl), baseUrl),
                    });
                }

                // The redesigned search links directly to /movie/{id}; only the URL shape is assumed.
                foreach (var link in document.SelectNodes("//a[@href]") ?? Enumerable.Empty<HtmlNode>())
                {
                    var sceneUrl = NormalizeUrl(link.GetAttributeValue("href", string.Empty), baseUrl);
                    var movieId = ParseMovieId(sceneUrl);
                    if (string.IsNullOrEmpty(movieId))
                    {
                        continue;
                    }

                    sceneUrl = GetMovieUrl(movieId);
                    if (result.Any(item => Helper.Decode(item.ProviderIds[Plugin.Instance.Name]) == sceneUrl))
                    {
                        continue;
                    }

                    var title = GetSearchLinkTitle(link);
                    if (string.IsNullOrEmpty(title))
                    {
                        continue;
                    }

                    result.Add(new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, Helper.Encode(sceneUrl) } },
                        Name = $"{Helper.ParseTitle(title, siteNum)} [{Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum))}]",
                        SearchProviderName = Plugin.Instance.Name,
                        ImageUrl = GetSearchLinkImage(link, baseUrl),
                    });
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            if (siteNum == null || sceneID == null || sceneID.Length == 0 || string.IsNullOrWhiteSpace(sceneID[0]))
            {
                return result;
            }

            var movieId = ParseMovieId(Helper.Decode(sceneID[0]));
            if (string.IsNullOrEmpty(movieId))
            {
                var relativeUrl = NormalizeUrl(Helper.Decode(sceneID[0]), Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)));
                movieId = ParseMovieId(relativeUrl);
            }

            if (string.IsNullOrEmpty(movieId))
            {
                Logger.Error("Invalid KIN8 scene URL.");
                return result;
            }

            var sceneUrl = GetMovieUrl(movieId);
            result.Item.ExternalId = sceneUrl;
            var page = await GetMoviePageAsync(sceneUrl, cancellationToken).ConfigureAwait(false);
            if (page == null)
            {
                return result;
            }

            var movie = (Movie)result.Item;
            movie.AddStudio(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)));
            movie.AddCollection(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)));

            var title = GetTitle(page.Data, page.Document, siteNum);
            if (!string.IsNullOrEmpty(title))
            {
                movie.Name = title;
            }

            var summary = FirstNonEmpty(page.Data?.Detail?.MemoUtf8, GetHtmlSummary(page.Document));
            if (!string.IsNullOrEmpty(summary))
            {
                movie.Overview = NormalizeNewlines(summary);
            }

            var releaseDate = GetReleaseDate(page.Data, page.Document);
            if (releaseDate != null)
            {
                movie.PremiereDate = releaseDate;
                movie.ProductionYear = releaseDate.Value.Year;
            }

            var actors = page.Data != null && !string.IsNullOrWhiteSpace(page.Data.ActUtf8)
                ? new[] { page.Data.ActUtf8.Trim() }
                : GetHtmlActors(page.Document);
            foreach (var actor in actors)
            {
                if (!string.IsNullOrEmpty(actor))
                {
                    result.AddPerson(new PersonInfo { Name = actor, Type = PlatformAdapter.Actor });
                }
            }

            var genres = page.Data != null && page.Data.Categories != null
                ? page.Data.Categories
                    .Where(IsMainCategory)
                    .Select(category => category.NameUtf8?.Trim() ?? string.Empty)
                    .Where(name => !string.IsNullOrEmpty(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : Array.Empty<string>();
            if (genres.Length == 0)
            {
                genres = GetHtmlGenres(page.Document);
            }

            foreach (var genre in genres)
            {
                AddGenre(movie, genre);
            }

            if (page.Data?.Detail?.Duration > 0)
            {
                movie.RunTimeTicks = TimeSpan.FromSeconds(page.Data.Detail.Duration).Ticks;
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (siteNum == null || sceneID == null || sceneID.Length == 0 || string.IsNullOrWhiteSpace(sceneID[0]))
            {
                return result;
            }

            var movieId = ParseMovieId(Helper.Decode(sceneID[0]));
            if (string.IsNullOrEmpty(movieId))
            {
                var relativeUrl = NormalizeUrl(Helper.Decode(sceneID[0]), Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)));
                movieId = ParseMovieId(relativeUrl);
            }

            if (string.IsNullOrEmpty(movieId))
            {
                return result;
            }

            var sceneUrl = GetMovieUrl(movieId);
            var page = await GetMoviePageAsync(sceneUrl, cancellationToken).ConfigureAwait(false);
            if (page == null)
            {
                return result;
            }

            var dataMovieId = NormalizeMovieId(page.Data?.MovieId);
            var poster = !string.IsNullOrEmpty(dataMovieId)
                ? GetThumbnailUrl(dataMovieId)
                : GetHtmlPoster(page.Document, sceneUrl);
            if (!string.IsNullOrEmpty(poster))
            {
                result.Add(new RemoteImageInfo { Url = poster, Type = ImageType.Primary });
            }

            if (page.Data != null)
            {
                var hasGallery = page.Data.Categories?.Any(category => category.KeyName == GalleryCategoryKey) == true;
                if (!hasGallery)
                {
                    return result;
                }

                if (string.IsNullOrEmpty(dataMovieId))
                {
                    AddHtmlGallery(result, page.Document, sceneUrl);
                    return result;
                }

                var gallery = GetGalleryUrls(dataMovieId);
                foreach (var url in gallery.Images)
                {
                    result.Add(new RemoteImageInfo { Url = url, Type = ImageType.Backdrop });
                }

                return result;
            }

            AddHtmlGallery(result, page.Document, sceneUrl);
            return result;
        }

        // mainCategoryLevel is the LEVEL of the categories shown on the movie page.
        // Ref: https://www.kin8tengoku.com/_next/static/chunks/app/%5Blocale%5D/movie/%5BmovieId%5D/page-2df76458528bd8b0.js
        // JS Code:
        // c=2517,d=40, // l1:()=>d
        // t.categories.map(e=>e.LEVEL!==$.l1?null:(0,i.jsx)(r(),{href:"/listpages/".concat(e.category_id,"_1"),children:"ja"===a?e.category_name_utf8:e.category_name_en}))
        private static bool IsMainCategory(MovieCategory category)
            => category.Level == MainCategoryLevel;

        // thumbnailURL ports the Japanese player cover builder.
        // Ref: https://www.kin8tengoku.com/_next/static/chunks/3778-8a0fcf58311a7a7e.js
        // JS Code:
        // let i=e=>{switch(e){case"ja":default:return"www.kin8tengoku.com";case"en":return"en.kin8tengoku.com"}}
        // r=(e,n)=>{let a=(0,t.Ib)(n);return"https://".concat(a,"/").concat(e,"/pht/").concat("ja"===n?"1":"main_en",".jpg")}
        private static string GetThumbnailUrl(string movieId)
            => string.IsNullOrEmpty(movieId)
                ? string.Empty
                : string.Format(CultureInfo.InvariantCulture, ThumbnailUrlFormat, movieId);

        // galleryImages returns the guest gallery: three full images and thumbnails of the locked rest.
        // Ref: https://www.kin8tengoku.com/_next/static/chunks/app/%5Blocale%5D/movie/%5BmovieId%5D/page-2df76458528bd8b0.js
        // JS Code:
        // let p=["2","3","4","5","6","7","8","9","10","11","12","13","14","15","16"]
        // A=(0,c.useMemo)(()=>Number(t)>=4075?p:p.slice(0,12),[t])
        // T=(0,c.useCallback)((e,a)=>{let i="".concat(t,"/pht/").concat(e,"_lg.jpg");return k?"https://".concat(N,"/members/").concat(i):a>2?"/images/movie/gallery-only-member-".concat(m,".png"):"https://".concat(N,"/").concat(i)},[N,k,m,t]);
        // A.map((e,a)=>(0,i.jsx)("button",{"data-src":T(e,a),children:(0,i.jsx)(l.default,{src:"https://".concat(N,"/").concat(t,"/pht/").concat(e,".jpg")})}))
        internal static (List<string> Images, List<string> Thumbnails) GetGalleryUrls(string movieId)
        {
            var images = new List<string>();
            var thumbnails = new List<string>();
            if (!int.TryParse(movieId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId))
            {
                return (images, thumbnails);
            }

            var items = Enumerable.Range(2, 15).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToList();
            if (numericId < 4075)
            {
                items = items.Take(12).ToList();
            }

            for (var i = 0; i < items.Count; i++)
            {
                var url = $"https://www.kin8tengoku.com/{movieId}/pht/{items[i]}";
                if (i <= 2)
                {
                    images.Add(url + "_lg.jpg");
                }
                else
                {
                    thumbnails.Add(url + ".jpg");
                }
            }

            return (images, thumbnails);
        }

        private static async Task<MoviePage> GetMoviePageAsync(string url, CancellationToken cancellationToken)
        {
            using var http = await HTTP.Request(url, cancellationToken, HtmlHeaders(), cookies: null, maxResponseBytes: Rsc.MaxPageBytes).ConfigureAwait(false);
            if (!http.IsOK)
            {
                return null;
            }

            return new MoviePage(HTML.ElementFromString(http.Content), GetRscMovie(http.Content));
        }

        private static MovieData GetRscMovie(string html)
        {
            try
            {
                var payload = Rsc.Extract(html);
                if (string.IsNullOrEmpty(payload))
                {
                    return null;
                }

                var data = new MovieData();
                Rsc.FindObject(payload, ref data, "movie_id");
                return data;
            }
            catch (RscException exception)
            {
                Logger.Debug($"KIN8 RSC parsing failed; using HTML fallback: {exception.Message}");
                return null;
            }
        }

        private static IDictionary<string, string> HtmlHeaders()
            => new Dictionary<string, string> { ["Accept"] = HtmlAccept };

        private static string GetTitle(MovieData data, HtmlNode document, int[] siteNum)
        {
            var title = FirstNonEmpty(data?.NameUtf8, GetHtmlTitle(document));
            return string.IsNullOrEmpty(title) ? string.Empty : Helper.ParseTitle(title.Split('/')[0].Trim(), siteNum);
        }

        private static string GetHtmlTitle(HtmlNode document)
        {
            var modernTitle = document.SelectSingleNode("//div[contains(@class,'Movie_Detail_title-img__')]/img");
            return FirstNonEmpty(
                modernTitle?.GetAttributeValue("alt", string.Empty),
                document.SelectSingleNode("//p[@class='sub_title']|//p[@class='sub_title_vip']")?.InnerText);
        }

        private static string GetHtmlSummary(HtmlNode document)
            => document.SelectSingleNode("//meta[@name='description']")?.GetAttributeValue("content", string.Empty);

        private static DateTime? GetReleaseDate(MovieData data, HtmlNode document)
        {
            if (DateTime.TryParse(data?.EcpStartDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate))
            {
                return releaseDate;
            }

            var dateNode = document.SelectSingleNode("//tr[./*[contains(., 'Date')]]//td[@class='movie_table_td2']");
            return DateParser.TryParseExact(dateNode?.InnerText.Trim(), "yyyy-MM-dd") is DateTime legacyDate
                ? legacyDate
                : null;
        }

        private static string[] GetHtmlActors(HtmlNode document)
        {
            var names = new List<string>();
            foreach (var container in document.SelectNodes("//div[contains(@class,'Movie_Detail_actor__')]") ?? Enumerable.Empty<HtmlNode>())
            {
                names.AddRange(container.SelectNodes("./a[not(img)]")?.Select(link => link.InnerText.Trim()) ?? Enumerable.Empty<string>());
            }

            if (names.Count == 0)
            {
                names.AddRange(document.SelectNodes("//tr[./*[contains(., 'Model')]]//a")
                    ?.Select(link => link.InnerText.Trim()) ?? Enumerable.Empty<string>());
            }

            return names.Where(name => !string.IsNullOrEmpty(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static string[] GetHtmlGenres(HtmlNode document)
        {
            var names = new List<string>();
            foreach (var container in document.SelectNodes("//div[contains(@class,'Movie_Detail_actor-type__')]") ?? Enumerable.Empty<HtmlNode>())
            {
                names.AddRange(container.SelectNodes("./a[not(img)]")?.Select(link => link.InnerText.Trim()) ?? Enumerable.Empty<string>());
            }

            if (names.Count == 0)
            {
                names.AddRange(document.SelectNodes("//tr[./*[contains(., 'Category')]]//a")
                    ?.Select(link => link.InnerText.Trim()) ?? Enumerable.Empty<string>());
            }

            return names.Where(name => !string.IsNullOrEmpty(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static string GetHtmlPoster(HtmlNode document, string baseUrl)
        {
            var poster = document.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", string.Empty);
            if (string.IsNullOrWhiteSpace(poster))
            {
                poster = document.SelectSingleNode("//div[@id='movie_photo']//img")?.GetAttributeValue("src", string.Empty);
            }

            return NormalizeUrl(poster, baseUrl);
        }

        private static void AddHtmlGallery(List<RemoteImageInfo> images, HtmlNode document, string baseUrl)
        {
            var urls = document.SelectNodes("//button[@data-src]")
                ?.Select(node => node.GetAttributeValue("data-src", string.Empty))
                .Where(url => !string.IsNullOrWhiteSpace(url)
                    && !url.Contains("/images/movie/gallery-only-member-", StringComparison.Ordinal))
                .ToArray();
            if (urls == null || urls.Length == 0)
            {
                urls = document.SelectNodes("//div[contains(@class,'photo-gallery')]//a")
                    ?.Select(node => node.GetAttributeValue("href", string.Empty))
                    .ToArray();
            }

            foreach (var url in urls ?? Array.Empty<string>())
            {
                var normalized = NormalizeUrl(url, baseUrl);
                if (!string.IsNullOrEmpty(normalized) && images.All(image => image.Url != normalized))
                {
                    images.Add(new RemoteImageInfo { Url = normalized, Type = ImageType.Backdrop });
                }
            }
        }

        private static string GetSearchLinkTitle(HtmlNode link)
        {
            var image = link.SelectSingleNode(".//img");
            var title = FirstNonEmpty(
                image?.GetAttributeValue("alt", string.Empty),
                link.GetAttributeValue("title", string.Empty),
                link.InnerText);
            if (!string.IsNullOrEmpty(title))
            {
                return WebUtility.HtmlDecode(title.Trim());
            }

            var parent = link.ParentNode;
            for (var depth = 0; depth < 3 && parent != null; depth++, parent = parent.ParentNode)
            {
                var parentImage = parent.SelectSingleNode(".//img");
                title = parentImage?.GetAttributeValue("alt", string.Empty);
                if (!string.IsNullOrEmpty(title))
                {
                    return WebUtility.HtmlDecode(title.Trim());
                }
            }

            return string.Empty;
        }

        private static string GetSearchLinkImage(HtmlNode link, string baseUrl)
        {
            var node = link.SelectSingleNode(".//img") ?? link;
            var image = Helper.GetImageURL(node, baseUrl);
            var parent = link.ParentNode;
            for (var depth = 0; depth < 3 && string.IsNullOrEmpty(image) && parent != null; depth++, parent = parent.ParentNode)
            {
                image = Helper.GetImageURL(parent, baseUrl);
            }

            return NormalizeUrl(image, baseUrl);
        }

        private static string ParseMovieId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            value = value.Trim();
            var storedMatch = StoredIdRegex.Match(value);
            if (storedMatch.Success)
            {
                return NormalizeMovieId(storedMatch.Groups["id"].Value);
            }

            var pathMatch = MoviePathRegex.Match(value);
            if (pathMatch.Success)
            {
                return NormalizeMovieId(pathMatch.Groups["id"].Value);
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                pathMatch = MoviePathRegex.Match(Uri.UnescapeDataString(uri.AbsolutePath));
                if (!pathMatch.Success)
                {
                    pathMatch = MoviePathRegex.Match(Uri.UnescapeDataString(uri.Query));
                }

                if (pathMatch.Success)
                {
                    return NormalizeMovieId(pathMatch.Groups["id"].Value);
                }
            }

            return string.Empty;
        }

        private static string NormalizeMovieId(string movieId)
            => long.TryParse(movieId, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
                ? movieId.PadLeft(4, '0')
                : string.Empty;

        private static string GetMovieUrl(string movieId)
            => string.Format(CultureInfo.InvariantCulture, MovieUrlFormat, movieId);

        private static string NormalizeUrl(string value, string baseUrl)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var absolute)
                && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
            {
                return absolute.AbsoluteUri;
            }

            return Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
                && Uri.TryCreate(baseUri, value, out var resolved)
                && (resolved.Scheme == Uri.UriSchemeHttp || resolved.Scheme == Uri.UriSchemeHttps)
                    ? resolved.AbsoluteUri
                    : string.Empty;
        }

        private static string FirstNonEmpty(params string[] values)
            => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

        private static string NormalizeNewlines(string value)
            => value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

        private static void AddGenre(Movie movie, string genre)
        {
            if (movie.Genres?.Contains(genre, StringComparer.OrdinalIgnoreCase) != true)
            {
                movie.AddGenre(genre);
            }
        }

        private sealed class MoviePage
        {
            public MoviePage(HtmlNode document, MovieData data)
            {
                Document = document;
                Data = data;
            }

            public HtmlNode Document { get; }

            public MovieData Data { get; }
        }

        private sealed class MovieData
        {
            [JsonProperty("movie_seq")]
            public int MovieSeq { get; set; }

            [JsonProperty("movie_id")]
            public string MovieId { get; set; }

            [JsonProperty("act_utf8")]
            public string ActUtf8 { get; set; }

            [JsonProperty("name_utf8")]
            public string NameUtf8 { get; set; }

            [JsonProperty("ecp_start_date")]
            public string EcpStartDate { get; set; }

            [JsonProperty("categories")]
            public List<MovieCategory> Categories { get; set; } = new List<MovieCategory>();

            [JsonProperty("detail")]
            public MovieDetail Detail { get; set; } = new MovieDetail();

            [JsonProperty("isPreRelease")]
            public bool IsPreRelease { get; set; }

            [JsonProperty("availableDays")]
            public int AvailableDays { get; set; }
        }

        private sealed class MovieCategory
        {
            [JsonProperty("category_name_utf8")]
            public string NameUtf8 { get; set; }

            [JsonProperty("category_key_name")]
            public string KeyName { get; set; }

            [JsonProperty("LEVEL")]
            public int Level { get; set; }
        }

        private sealed class MovieDetail
        {
            [JsonProperty("memo_utf8")]
            public string MemoUtf8 { get; set; }

            [JsonProperty("duration")]
            public int Duration { get; set; }
        }
    }
}
