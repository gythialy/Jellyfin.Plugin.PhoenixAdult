using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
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
using Newtonsoft.Json;
using PhoenixAdult.Configuration;
using PhoenixAdult.Extensions;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// HEYZO metadata API with the legacy movie page as a compatibility fallback.
    /// </summary>
    public class NetworkHeyzo : IProviderBase
    {
        private const string ApiUrlFormat = "https://www.heyzo.com/api/v1/movie?movieId={0}";
        private const string MovieUrlFormat = "https://www.heyzo.com/movie/{0}";
        private const string GalleryUrlFormat = "https://www.heyzo.com/contents/3000/{0}/gallery/{1}.jpg";
        private const string GalleryThumbnailUrlFormat = "https://www.heyzo.com/contents/3000/{0}/gallery/thumbnail_{1}.jpg";
        private const string HtmlAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

        private const int GalleryImageCount = 21;
        private const int GuestFullImageCount = 3;
        private const int CategoryLevelFlag = 3;
        private const int CategoryLevelSeries = 10;
        private const int AttributeKeywords = 1;
        private const int AttributeDuration = 19;

        private static readonly Regex MovieIdRegex = new Regex(
            @"^(?:HEYZO[-_])?(?<id>[0-9]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex MoviePathRegex = new Regex(
            @"/movie(?:pages)?/(?<id>[0-9]+)(?:/|$)",
            RegexOptions.CultureInvariant);

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (siteNum == null || string.IsNullOrEmpty(searchTitle))
            {
                return result;
            }

            var splitedSearchTitle = searchTitle.Split();
            var movieID = string.Empty;
            if (int.TryParse(splitedSearchTitle[0], out var searchNumber))
            {
                // Detail pages use a four digit number (/moviepages/0929/), so pad three digit codes.
                movieID = searchNumber.ToString(CultureInfo.InvariantCulture).PadLeft(4, '0');
            }

            if (!string.IsNullOrEmpty(movieID))
            {
                // Keep the stored ProviderId stable for existing libraries; Update accepts both URL forms.
                var sceneURL = new Uri(Helper.GetSearchBaseURL(siteNum) + $"/moviepages/{movieID}/index.html");
                var sceneID = new string[] { Helper.Encode(sceneURL.AbsolutePath) };

                var searchResult = await Helper.GetSearchResultsFromUpdate(this, siteNum, sceneID, searchDate, cancellationToken).ConfigureAwait(false);
                if (searchResult.Any())
                {
                    result.AddRange(searchResult);
                }
            }
            else
            {
                var url = string.Format(CultureInfo.InvariantCulture, Helper.GetSearchSearchURL(siteNum), searchTitle);
                var data = await HTML.ElementFromURL(url, cancellationToken).ConfigureAwait(false);

                var searchResults = data.SelectNodesSafe("//div[@id='movies']//div[contains(@class, 'movie')]");
                foreach (var searchResult in searchResults)
                {
                    var sceneURL = new Uri(Helper.GetSearchBaseURL(siteNum) + $"/en/?v={searchResult.SelectSingleText(".//a/@href")}");
                    string curID = Helper.Encode(sceneURL.AbsolutePath),
                        sceneName = searchResult.SelectSingleText(".//a[@class='actor']"),
                        sceneDate = searchResult.SelectSingleText(".//p[@class='release']").Replace("Release:", string.Empty, StringComparison.OrdinalIgnoreCase).Trim(),
                        scenePoster = Helper.GetSearchBaseURL(siteNum) + searchResult.SelectSingleText(".//img/@data-original");

                    var res = new RemoteSearchResult
                    {
                        ProviderIds = { { Plugin.Instance.Name, curID } },
                        Name = sceneName,
                        ImageUrl = scenePoster,
                    };

                    if (DateTime.TryParseExact(sceneDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sceneDateObj))
                    {
                        res.PremiereDate = sceneDateObj;
                    }

                    result.Add(res);
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = new MetadataResult<BaseItem>()
            {
                Item = new Movie(),
                People = new List<PersonInfo>(),
            };

            if (sceneID == null || sceneID.Length == 0 || string.IsNullOrWhiteSpace(sceneID[0]))
            {
                return result;
            }

            var sceneUrl = GetSceneUrl(siteNum, sceneID[0]);
            var movieId = ParseMovieId(sceneUrl);
            if (string.IsNullOrEmpty(movieId))
            {
                Logger.Error($"Invalid HEYZO scene URL: '{LogRedaction.SanitizeUrl(sceneUrl)}'.");
                return result;
            }

            result.Item.ExternalId = GetMovieUrl(movieId);
            var data = await GetMovieAsync(movieId, sceneUrl, cancellationToken).ConfigureAwait(false);
            if (data == null)
            {
                return result;
            }

            ApplyMovie(result, data, movieId);
            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (sceneID == null || sceneID.Length == 0 || string.IsNullOrWhiteSpace(sceneID[0]))
            {
                return result;
            }

            var sceneUrl = GetSceneUrl(siteNum, sceneID[0]);
            var movieId = ParseMovieId(sceneUrl);
            if (string.IsNullOrEmpty(movieId))
            {
                return result;
            }

            var data = await GetMovieAsync(movieId, sceneUrl, cancellationToken).ConfigureAwait(false);
            if (data == null)
            {
                return result;
            }

            var poster = NormalizeUrl(data.Poster, GetMovieUrl(movieId));
            if (string.IsNullOrEmpty(poster))
            {
                // The final upstream API does not always carry the player poster.
                var page = await GetHtmlDocumentAsync(GetMovieUrl(movieId), cancellationToken).ConfigureAwait(false);
                poster = GetPoster(page, GetMovieUrl(movieId));
            }

            if (!string.IsNullOrEmpty(poster))
            {
                result.Add(new RemoteImageInfo { Url = poster, Type = ImageType.Primary });
            }

            // Guest gallery rules from the redesigned frontend: bonus/limited titles and
            // pages without actors have no gallery; guests see 3 full images and 18 thumbnails.
            if (data.IsBonus || data.IsLimited || data.Actors.Count == 0)
            {
                return result;
            }

            for (var i = 1; i <= GalleryImageCount; i++)
            {
                var index = i.ToString(CultureInfo.InvariantCulture).PadLeft(3, '0');
                var url = i <= GuestFullImageCount
                    ? string.Format(CultureInfo.InvariantCulture, GalleryUrlFormat, movieId, index)
                    : string.Format(CultureInfo.InvariantCulture, GalleryThumbnailUrlFormat, movieId, index);
                result.Add(new RemoteImageInfo { Url = url, Type = ImageType.Backdrop });
            }

            return result;
        }

        internal static string ParseMovieId(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                return string.Empty;
            }

            var value = rawUrl.Trim();
            var idMatch = MovieIdRegex.Match(value);
            if (idMatch.Success)
            {
                return NormalizeMovieId(idMatch.Groups["id"].Value);
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return string.Empty;
            }

            var pathMatch = MoviePathRegex.Match(uri.AbsolutePath);
            if (!pathMatch.Success)
            {
                // Older search results stored /en/?v=/moviepages/{id}/index.html.
                pathMatch = MoviePathRegex.Match(Uri.UnescapeDataString(uri.Query));
            }

            return pathMatch.Success ? NormalizeMovieId(pathMatch.Groups["id"].Value) : string.Empty;
        }

        private static string NormalizeMovieId(string movieId)
            => movieId.PadLeft(4, '0');

        private static string GetMovieUrl(string movieId)
            => string.Format(CultureInfo.InvariantCulture, MovieUrlFormat, movieId);

        private static string GetSceneUrl(int[] siteNum, string encodedSceneId)
        {
            var sceneUrl = Helper.Decode(encodedSceneId);
            if (Uri.TryCreate(sceneUrl, UriKind.Absolute, out var absolute)
                && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
            {
                return absolute.AbsoluteUri;
            }

            var baseUrl = Helper.GetSearchBaseURL(siteNum);
            return Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
                ? new Uri(baseUri, sceneUrl).AbsoluteUri
                : sceneUrl;
        }

        private static async Task<MovieResponse> GetMovieAsync(string movieId, string sceneUrl, CancellationToken cancellationToken)
        {
            var apiMovie = await GetApiMovieAsync(movieId, cancellationToken).ConfigureAwait(false);
            return apiMovie ?? await GetHtmlMovieAsync(movieId, sceneUrl, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<MovieResponse> GetApiMovieAsync(string movieId, CancellationToken cancellationToken)
        {
            var apiUrl = string.Format(CultureInfo.InvariantCulture, ApiUrlFormat, movieId);
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "application/json",
                ["Referer"] = GetMovieUrl(movieId),
            };

            try
            {
                using var response = await HTTP.Request(apiUrl, cancellationToken, headers).ConfigureAwait(false);
                if (!response.IsOK)
                {
                    Logger.Error($"HEYZO API returned {(int)response.StatusCode} for movie '{movieId}'; trying the HTML page.");
                    return null;
                }

                var data = JsonConvert.DeserializeObject<MovieResponse>(response.Content);
                if (data == null || data.MovieSeq <= 0 || string.IsNullOrWhiteSpace(data.MovieId) || string.IsNullOrWhiteSpace(data.Name))
                {
                    Logger.Error($"HEYZO API returned an invalid movie payload for '{movieId}'; trying the HTML page.");
                    return null;
                }

                data.Detail ??= new MovieDetail();
                data.Actors ??= new List<MovieActor>();
                data.Categories ??= new List<MovieCategory>();
                data.Attributes ??= new List<MovieAttribute>();
                data.Download ??= new MovieDownload();
                data.Download.Whole ??= new List<MovieDownloadFile>();
                return data;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException exception)
            {
                Logger.Error($"HEYZO API timed out for movie '{movieId}'; trying the HTML page: {LogRedaction.SanitizeException(exception)}");
                return null;
            }
            catch (Exception exception) when (exception is HttpRequestException or TimeoutException or JsonException)
            {
                Logger.Error($"HEYZO API failed for movie '{movieId}'; trying the HTML page: {LogRedaction.SanitizeException(exception)}");
                return null;
            }
        }

        private static async Task<MovieResponse> GetHtmlMovieAsync(string movieId, string sceneUrl, CancellationToken cancellationToken)
        {
            var document = await GetHtmlDocumentAsync(sceneUrl, cancellationToken).ConfigureAwait(false);
            if (document == null)
            {
                return null;
            }

            var title = document.SelectSingleNode("//h1")
                ?.InnerText.Trim().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(title))
            {
                Logger.Error($"HEYZO HTML page for movie '{movieId}' has no title.");
                return null;
            }

            var data = new MovieResponse
            {
                MovieSeq = 1,
                MovieId = movieId,
                Name = title,
                Detail = new MovieDetail
                {
                    Memo = document.SelectSingleText("//meta[@name='description']/@content")
                        ?? document.SelectSingleText("//meta[@property='og:description']/@content"),
                },
                Poster = GetPoster(document, sceneUrl),
            };

            foreach (var row in document.SelectNodesSafe("//table[@class='movieInfo']//tr"))
            {
                var cells = row.SelectNodesSafe("./td");
                if (cells.Count < 2)
                {
                    continue;
                }

                switch (cells[0].InnerText.Trim())
                {
                    case "Released":
                        data.MonthlyStartDate = cells[1].InnerText.Trim();
                        break;

                    case "Sex Styles":
                        foreach (var link in cells[1].SelectNodesSafe(".//a[contains(@href, 'category')]"))
                        {
                            data.Categories.Add(new MovieCategory { CategoryName = link.InnerText.Trim() });
                        }

                        break;

                    case "Actress(es)":
                        foreach (var link in cells[1].SelectNodesSafe(".//a[contains(@href, 'actor')]"))
                        {
                            data.Actors.Add(new MovieActor { ActorName = link.InnerText.Trim() });
                        }

                        break;
                }
            }

            return data;
        }

        private static async Task<HtmlNode> GetHtmlDocumentAsync(string url, CancellationToken cancellationToken)
        {
            var headers = new Dictionary<string, string> { ["Accept"] = HtmlAccept };
            try
            {
                using var response = await HTTP.Request(url, cancellationToken, headers).ConfigureAwait(false);
                if (!response.IsOK)
                {
                    Logger.Error($"HEYZO HTML request failed for '{LogRedaction.SanitizeUrl(url)}' ({(int)response.StatusCode}).");
                    return null;
                }

                return HTML.ElementFromString(response.Content);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException exception)
            {
                Logger.Error($"HEYZO HTML request timed out for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(exception)}");
                return null;
            }
            catch (Exception exception) when (exception is HttpRequestException or TimeoutException)
            {
                Logger.Error($"HEYZO HTML request failed for '{LogRedaction.SanitizeUrl(url)}': {LogRedaction.SanitizeException(exception)}");
                return null;
            }
        }

        private static void ApplyMovie(MetadataResult<BaseItem> result, MovieResponse data, string movieId)
        {
            var movie = (Movie)result.Item;
            movie.Name = data.Name.Trim();
            movie.Overview = NormalizeNewlines(data.Detail.Memo);
            movie.ExternalId = GetMovieUrl(movieId);
            movie.AddStudio("HEYZO");

            if (DateTime.TryParse(data.MonthlyStartDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate))
            {
                movie.PremiereDate = releaseDate;
                movie.ProductionYear = releaseDate.Year;
            }

            foreach (var actor in data.Actors)
            {
                var name = FormatActorName(actor.ActorName);
                if (!string.IsNullOrEmpty(name))
                {
                    result.AddPerson(new PersonInfo { Name = name });
                }
            }

            string series = null;
            foreach (var category in data.Categories)
            {
                var name = category.CategoryName?.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                switch (category.Level)
                {
                    case CategoryLevelFlag:
                        break;

                    case CategoryLevelSeries:
                        series ??= name;
                        break;

                    default:
                        AddGenre(movie, name);
                        break;
                }
            }

            if (!string.IsNullOrEmpty(series))
            {
                movie.AddCollection(series);
            }

            TimeSpan runtime = TimeSpan.Zero;
            foreach (var attribute in data.Attributes)
            {
                switch (attribute.AttributeId)
                {
                    case AttributeKeywords:
                        foreach (var keyword in attribute.AttributeValue.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                        {
                            movie.AddTag(keyword);
                        }

                        break;

                    case AttributeDuration when runtime == TimeSpan.Zero:
                        try
                        {
                            var duration = JsonConvert.DeserializeObject<MovieDuration>(attribute.AttributeValue);
                            runtime = ParseRuntime(duration?.Full);
                        }
                        catch (JsonException exception)
                        {
                            Logger.Error($"Invalid HEYZO duration attribute for movie '{movieId}': {LogRedaction.SanitizeException(exception)}");
                        }

                        break;
                }
            }

            if (runtime == TimeSpan.Zero)
            {
                foreach (var file in data.Download.Whole)
                {
                    runtime = ParseRuntime(file.Duration);
                    if (runtime > TimeSpan.Zero)
                    {
                        break;
                    }
                }
            }

            if (runtime > TimeSpan.Zero)
            {
                movie.RunTimeTicks = runtime.Ticks;
            }

            if (data.Detail.RvScore > 0)
            {
                movie.CommunityRating = (float)data.Detail.RvScore;
            }

            var poster = NormalizeUrl(data.Poster, GetMovieUrl(movieId));
            if (!string.IsNullOrEmpty(poster))
            {
                movie.SetImage(new ItemImageInfo { Path = poster, Type = ImageType.Primary }, 0);
            }
        }

        private static string FormatActorName(string actorName)
        {
            var name = WebUtility.HtmlDecode(actorName?.Trim() ?? string.Empty);
            if (Plugin.Instance.Configuration.JAVActorNamingStyle == JAVActorNamingStyle.JapaneseStyle
                && !string.IsNullOrEmpty(name))
            {
                name = string.Join(" ", name.Split().Reverse());
            }

            return name;
        }

        private static void AddGenre(Movie movie, string genre)
        {
            if (movie.Genres?.Contains(genre, StringComparer.OrdinalIgnoreCase) != true)
            {
                movie.AddGenre(genre);
            }
        }

        private static string NormalizeNewlines(string value)
            => (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

        private static TimeSpan ParseRuntime(string value)
        {
            if (TimeSpan.TryParseExact(
                    value?.Trim() ?? string.Empty,
                    new[] { @"h\:mm\:ss", @"m\:ss" },
                    CultureInfo.InvariantCulture,
                    out var runtime))
            {
                return runtime;
            }

            return TimeSpan.Zero;
        }

        private static string GetPoster(HtmlNode document, string baseUrl)
        {
            if (document == null)
            {
                return string.Empty;
            }

            var poster = document.SelectSingleText("//video[@poster]/@poster")
                ?? document.SelectSingleText("//meta[@property='og:image']/@content")
                ?? document.SelectSingleText("//div[@id='movie_photo']//img/@src");
            return NormalizeUrl(poster, baseUrl);
        }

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

            return Uri.TryCreate(new Uri(baseUrl), value, out var resolved)
                && (resolved.Scheme == Uri.UriSchemeHttp || resolved.Scheme == Uri.UriSchemeHttps)
                    ? resolved.AbsoluteUri
                    : string.Empty;
        }

        private sealed class MovieResponse
        {
            [JsonProperty("movie_seq")]
            public int MovieSeq { get; set; }

            [JsonProperty("movie_id")]
            public string MovieId { get; set; }

            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("monthly_start_date")]
            public string MonthlyStartDate { get; set; }

            [JsonProperty("isBonus")]
            public bool IsBonus { get; set; }

            [JsonProperty("isLimited")]
            public bool IsLimited { get; set; }

            [JsonProperty("detail")]
            public MovieDetail Detail { get; set; } = new MovieDetail();

            [JsonProperty("actors")]
            public List<MovieActor> Actors { get; set; } = new List<MovieActor>();

            [JsonProperty("categories")]
            public List<MovieCategory> Categories { get; set; } = new List<MovieCategory>();

            [JsonProperty("attributes")]
            public List<MovieAttribute> Attributes { get; set; } = new List<MovieAttribute>();

            [JsonProperty("download")]
            public MovieDownload Download { get; set; } = new MovieDownload();

            // Optional when supplied by the API; otherwise use the page player poster.
            [JsonProperty("poster")]
            public string Poster { get; set; }
        }

        private sealed class MovieDetail
        {
            [JsonProperty("memo")]
            public string Memo { get; set; }

            [JsonProperty("rv_score")]
            public double RvScore { get; set; }
        }

        private sealed class MovieActor
        {
            [JsonProperty("actor_name")]
            public string ActorName { get; set; }
        }

        private sealed class MovieCategory
        {
            [JsonProperty("category_name")]
            public string CategoryName { get; set; }

            [JsonProperty("LEVEL")]
            public int Level { get; set; }
        }

        private sealed class MovieAttribute
        {
            [JsonProperty("attribute_id")]
            public int AttributeId { get; set; }

            [JsonProperty("attribute_value")]
            public string AttributeValue { get; set; }
        }

        private sealed class MovieDownload
        {
            [JsonProperty("whole")]
            public List<MovieDownloadFile> Whole { get; set; } = new List<MovieDownloadFile>();
        }

        private sealed class MovieDownloadFile
        {
            [JsonProperty("duration")]
            public string Duration { get; set; }
        }

        private sealed class MovieDuration
        {
            [JsonProperty("full")]
            public string Full { get; set; }
        }
    }
}
