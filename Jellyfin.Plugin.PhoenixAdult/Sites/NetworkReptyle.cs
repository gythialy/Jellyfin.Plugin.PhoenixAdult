using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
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
    internal class NetworkReptyle : IProviderBase
    {
        private static readonly HashSet<string> FamilystrokesDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Ask Your Mother", "Black Step Dad", "Dad Crush", "Family Strokes", "Family Strokes Features",
            "Foster Tapes", "Not My Grandpa", "Perv Mom", "Perv Nana", "Sis Loves Me", "Tiny Sis",
        };

        private static readonly HashSet<string> FreeuseDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Freaky Fembots", "FreeUse", "FreeUse Fantasy", "FreeUse MILF", "FreeUse Singles", "Use POV",
        };

        private static readonly HashSet<string> MylfDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Anal Mom", "BBC Paradise", "Blue Collar Babes", "Full Of JOI", "Got MYLF", "Hijab MYLFs",
            "Hookup Pad", "Lone MILF", "MILF Body", "Milfty", "Mom Drips", "Mom Shoot", "Mommy's Little Man",
            "MYLF", "MYLF After Dark", "MYLF Blows", "MYLF Boss", "MYLF Features", "MYLF of the Month",
            "MYLF Singles", "Mylfdom", "Mylfed", "MylfWood", "New MYLFs", "Oye Mami", "Secrets", "Shag Street",
            "Stay Home MILF", "Tiger Moms",
        };

        private static readonly HashSet<string> PervzDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Charmed", "MILF Taxi", "Perv Doctor", "Perv Driver", "Perv Massage", "Perv Principal",
            "Perv Singles", "Perv Therapy", "Pervz", "Pervz Features", "Shoplyfter MYLF", "Shoplyfter",
        };

        private static readonly HashSet<string> SwappzDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Daughter Swap", "Mom Swap", "Sis Swap", "Swappz",
        };

        private static readonly HashSet<string> TeamskeetDB = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "After Dark", "Anal Euro", "Bad MILFs", "BFFs", "Black Valley Girls", "Brace Faced", "Brat Tamer",
            "Breeding Material", "CFNM Teens", "Ciao Bella", "Daddy Pounds", "Dyked", "Exxxtra Small", "Ginger Patch",
            "Glowupz", "Her Freshman Year", "Hijab Hookup", "Hussie Pass", "I Made Porn", "Innocent High", "Kissing Sis",
            "Latina Team", "Little Asians", "Lust HD", "Messy Jessy", "Mormon Girlz", "My Babysitters Club", "My Dirty Uncle",
            "My First", "MYLF Classics", "MYLF Labs", "Our Little Secret", "Oye Loca", "Passport Bros", "Petite Teens 18",
            "POV Life", "Reptyle Classics", "Reptyle Labs", "Rub A Teen", "Self Desire", "Sex and Grades",
            "She's New", "Solo Interviews", "Spanish 18", "Stay Home POV", "Step Siblings", "TeamSkeet AllStars",
            "TeamSkeet Classics", "TeamSkeet Extras", "TeamSkeet Features", "TeamSkeet Labs", "TeamSkeet Singles",
            "TeamSkeet VIP", "TeamSkeet", "Teen Curves", "Teen JOI", "Teen Pies", "Teens Do Porn", "Teens Love Anal",
            "Teens Love Black Cocks", "Teens Love Money", "Teeny Black", "The Loft", "The Real Workout", "Thickumz",
            "This Girl Sucks", "Titty Attack", "Tomboyz",
        };

        private static readonly Dictionary<string, string[]> Data18ManualMappings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "169646", new[] { "thats-better-than-stealing-it" } },
            { "1313219", new[] { "delicious-firsts" } },
            { "1349311", new[] { "thanksgiving-the-hijab-way" } },
            { "1341218", new[] { "the-vamp-next-door" } },
            { "1341212", new[] { "home-for-the-holidays" } },
        };

        private static readonly Dictionary<string, string> AgeCookie = new Dictionary<string, string> { { "age_verified", "yes" } };

        /// <summary>
        /// Site name to Elasticsearch index alias,
        /// following the TPDB endpoint table:
        /// each alias only holds scene ids of its own domain.
        /// </summary>
        /// <param name="searchNetwork">Sub-network name, e.g. "TeamSkeet".</param>
        /// <returns>ES alias.</returns>
        private string GetBundle(string searchNetwork)
            => (searchNetwork ?? string.Empty).ToLowerInvariant() switch
            {
                "teamskeet" => "ts_network",
                "mylf" => "network_mylf",
                "swappz" => "swap_bundle",
                "freeuse" => "freeusebundle",
                "pervz" => "pervbundle",
                "family strokes" => "familybundle",

                // Ask Your Mother belongs to familystrokes.com; the default bundle would match
                // across sites and build scene URLs for a retired domain.
                "ask your mother" => "familybundle",
                _ => "reptyle_bundle",
            };

        public async Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            string directURL = searchTitle.Replace("'", string.Empty).Slugify();

            string subSite = Regex.Replace(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)), @"\W", string.Empty);
            string searchNetwork = this.GetSubNetwork(subSite, "search");
            if (string.IsNullOrEmpty(searchNetwork))
            {
                searchNetwork = "Reptyle";
            }

            // Elasticsearch search hits reliably by actor name; WebSearch depends on Google/DDG.
            var bundle = this.GetBundle(searchNetwork);
            var nameTerms = searchTitle.ToLowerInvariant()
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => !new[] { "and", "the", "with", "feat", "vs" }.Contains(w))
                .Select(w => $"models.name:{w}")
                .Distinct()
                .ToList();
            if (nameTerms.Count > 0)
            {
                var esQuery = $"(type:video AND {string.Join(" AND ", nameTerms)})";
                var esURL = $"https://tours-store.psmcdn.net/{bundle}/_search?q={Uri.EscapeDataString(esQuery)}&sort=publishedDate:desc&size=10";
                var esHttp = await HTTP.Request(esURL, cancellationToken).ConfigureAwait(false);
                if (esHttp.IsOK)
                {
                    try
                    {
                        var esJson = JObject.Parse(esHttp.Content);
                        var esHits = esJson["hits"]?["hits"] as JArray;
                        if (esHits != null)
                        {
                            foreach (var hit in esHits)
                            {
                                var src = hit["_source"];
                                string sceneId = (string)src["id"];
                                if (string.IsNullOrEmpty(sceneId))
                                {
                                    continue;
                                }

                                string titleNoFormatting = Helper.ParseTitle((string)src["title"], siteNum);
                                string releaseDate = string.Empty;
                                DateTime? premiereDate = null;
                                if (src["publishedDate"] != null && DateParser.TryParseInvariant((string)src["publishedDate"], out var parsedDate))
                                {
                                    releaseDate = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                                    premiereDate = parsedDate;
                                }

                                string imageUrl = src["img"]?.ToString() ?? string.Empty;

                                result.Add(new RemoteSearchResult
                                {
                                    ProviderIds = { { Plugin.Instance.Name, $"{sceneId}|{releaseDate}|videosContent" } },
                                    Name = $"{titleNoFormatting} [{this.GetSubSite(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)))}] {releaseDate}",
                                    SearchProviderName = Plugin.Instance.Name,
                                    PremiereDate = premiereDate,
                                    ImageUrl = imageUrl,
                                });
                            }
                        }
                    }
                    catch (Exception e) when (!cancellationToken.IsCancellationRequested)
                    {
                        Logger.Error($"Reptyle ES search error: {e.Message}");
                    }
                }
            }

            if (result.Any())
            {
                return result;
            }

            string searchNetworkCleanLower = Regex.Replace(searchNetwork, @"\W", string.Empty).ToLowerInvariant();

            string directURL1 = Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + directURL;
            string directURL2 = $"https://www.{searchNetworkCleanLower}.com/movies/{directURL}";

            var searchResultsURLs = new List<string> { directURL1 };
            if (directURL1 != directURL2)
            {
                searchResultsURLs.Add(directURL2);
            }

            var googleResults = await WebSearch.GetSearchResults(searchTitle, siteNum, cancellationToken);
            foreach (var sceneURL in googleResults)
            {
                var cleanURL = sceneURL.Split('?')[0];
                if (!searchResultsURLs.Contains(cleanURL) && cleanURL.Contains("/movies/"))
                {
                    searchResultsURLs.Add(cleanURL);
                }
            }

            foreach (var sceneURL in searchResultsURLs)
            {
                var content = await this.GetJSONfromPage(sceneURL, cancellationToken);
                if (content != null)
                {
                    string sceneType = null;
                    foreach (var type in new[] { "moviesContent", "videosContent" })
                    {
                        if (content[type] != null && content[type].HasValues)
                        {
                            sceneType = type;
                            break;
                        }
                    }

                    if (sceneType != null)
                    {
                        var section = content[sceneType] as JObject;
                        string curID = section.Properties().First().Name;
                        var details = section[curID];
                        if (details == null)
                        {
                            continue;
                        }

                        string titleNoFormatting = Helper.ParseTitle(details["title"]?.ToString(), siteNum);
                        string detailsSubSite = details["site"]?["name"]?.ToString() ?? Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));

                        string releaseDate = string.Empty;
                        if (details["publishedDate"] != null)
                        {
                            if (DateParser.TryParseInvariant(details["publishedDate"].ToString(), out var parsedDate))
                            {
                                releaseDate = parsedDate.ToString("yyyy-MM-dd");
                            }
                        }
                        else if (searchDate.HasValue)
                        {
                            releaseDate = searchDate.Value.ToString("yyyy-MM-dd");
                        }

                        var score = 100 - LevenshteinDistance.Calculate(searchTitle, titleNoFormatting, StringComparison.OrdinalIgnoreCase);

                        DateTime? premiereDate = null;
                        if (!string.IsNullOrEmpty(releaseDate)
                            && DateParser.TryParseExact(releaseDate, "yyyy-MM-dd") is DateTime releaseDateObj)
                        {
                            premiereDate = releaseDateObj;
                        }

                        result.Add(new RemoteSearchResult
                        {
                            ProviderIds = { { Plugin.Instance.Name, $"{curID}|{releaseDate}|{sceneType}" } },
                            Name = $"{titleNoFormatting} [{this.GetSubSite(detailsSubSite)}] {releaseDate}",
                            SearchProviderName = Plugin.Instance.Name,
                            PremiereDate = premiereDate,
                        });
                    }
                }
            }

            return result;
        }

        public async Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken)
        {
            var result = SceneResult.EmptyMetadata();

            // The scene id is "{id}|{date}|type": three parts.
            // The old length checks left the date empty and the type at its default.
            string[] idParts = sceneID[0].Split('|');
            string sceneName = idParts[0];
            string sceneDate = idParts.Length > 1 ? idParts[1] : string.Empty;
            string sceneType = idParts.Length > 2 && !string.IsNullOrEmpty(idParts[2])
                ? idParts[2].Replace("content", "Content")
                : "moviesContent";

            // The newer tour pages no longer embed window.__INITIAL_STATE__,
            // but Elasticsearch still holds the full metadata,
            // so prefer ES and keep HTML parsing as the fallback.
            var esScene = await this.GetSceneFromElasticsearch(siteNum, sceneName, cancellationToken).ConfigureAwait(false);
            if (esScene != null)
            {
                this.FillFromElasticsearch(result, siteNum, esScene);
                return result;
            }

            string searchNetwork = this.GetSubNetwork(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)), "search");
            if (string.IsNullOrEmpty(searchNetwork))
            {
                searchNetwork = "Reptyle";
            }

            string searchNetworkCleanLower = Regex.Replace(searchNetwork, @"\W", string.Empty).ToLowerInvariant();

            var detailsPageJson = await this.GetJSONfromPage(Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + sceneName, cancellationToken);
            JToken detailsPageElements = null;

            if (detailsPageJson != null)
            {
                if (detailsPageJson[sceneType] != null && detailsPageJson[sceneType][sceneName] != null)
                {
                    detailsPageElements = detailsPageJson[sceneType][sceneName];
                }
                else if (detailsPageJson["videosContent"] != null && detailsPageJson["videosContent"][sceneName] != null)
                {
                    detailsPageElements = detailsPageJson["videosContent"][sceneName];
                }
            }

            if (detailsPageElements == null)
            {
                var fallbackJson = await this.GetJSONfromPage($"https://www.{searchNetworkCleanLower}.com/movies/{sceneName}", cancellationToken);
                if (fallbackJson != null)
                {
                    if (fallbackJson[sceneType] != null && fallbackJson[sceneType][sceneName] != null)
                    {
                        detailsPageElements = fallbackJson[sceneType][sceneName];
                    }
                    else if (fallbackJson["videosContent"] != null && fallbackJson["videosContent"][sceneName] != null)
                    {
                        detailsPageElements = fallbackJson["videosContent"][sceneName];
                    }
                }
            }

            if (detailsPageElements == null)
            {
                return result;
            }

            string detailsSubSite = detailsPageElements["site"]?["name"]?.ToString() ?? Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            string subSite = this.GetSubSite(detailsSubSite);
            string subNetwork = this.GetSubNetwork(subSite);

            var movie = (Movie)result.Item;
            movie.ExternalId = $"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/movies/{sceneName}";
            movie.Name = Helper.ParseTitle(detailsPageElements["title"]?.ToString(), siteNum);
            movie.Overview = HTML.StripHtml(detailsPageElements["description"]?.ToString() ?? string.Empty);
            movie.AddStudio(string.IsNullOrEmpty(subNetwork) ? "Reptyle" : subNetwork);

            if (subSite != subNetwork)
            {
                movie.AddStudio(subSite);
            }

            movie.AddCollection(subSite);

            if (DateParser.TryParseInvariant(sceneDate, out var date))
            {
                movie.PremiereDate = date;
                movie.ProductionYear = date.Year;
            }
            else if (detailsPageElements["publishedDate"] != null && DateParser.TryParseInvariant(detailsPageElements["publishedDate"].ToString(), out var parsedDate))
            {
                movie.PremiereDate = parsedDate;
                movie.ProductionYear = parsedDate.Year;
            }

            var models = detailsPageElements["models"] as JArray;
            if (models != null)
            {
                foreach (var model in models)
                {
                    string actorID = model["modelId"]?.ToString() ?? model["id"]?.ToString();
                    string actorName = model["modelName"]?.ToString() ?? model["name"]?.ToString();
                    if (string.IsNullOrEmpty(actorName))
                    {
                        continue;
                    }

                    string actorPhotoURL = string.Empty;
                    try
                    {
                        var actorData = await this.GetJSONfromPage($"{Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum))}/models/{actorID}", cancellationToken);
                        if (actorData != null && actorData["modelsContent"] != null && actorData["modelsContent"][actorID] != null)
                        {
                            actorPhotoURL = actorData["modelsContent"][actorID]["img"]?.ToString();
                        }
                    }
                    catch
                    {
                        // ignored
                    }

                    if (string.IsNullOrEmpty(actorPhotoURL))
                    {
                        try
                        {
                            var actorData = await this.GetJSONfromPage($"https://www.{searchNetworkCleanLower}.com/models/{actorID}", cancellationToken);
                            if (actorData != null && actorData["modelsContent"] != null && actorData["modelsContent"][actorID] != null)
                            {
                                actorPhotoURL = actorData["modelsContent"][actorID]["img"]?.ToString();
                            }
                        }
                        catch
                        {
                            // ignored
                        }
                    }

                    ((List<PersonInfo>)result.People).Add(new PersonInfo { Name = actorName, Type = PlatformAdapter.Actor, ImageUrl = actorPhotoURL });
                }
            }

            var tags = detailsPageElements["tags"] as JArray;
            if (tags != null)
            {
                foreach (var tag in tags)
                {
                    string genreName = tag?.ToString().Trim();
                    if (!string.IsNullOrEmpty(genreName))
                    {
                        movie.AddGenre(genreName);
                    }
                }
            }

            if (models != null && models.Count > 1 && subSite != "Mylfed")
            {
                movie.AddGenre("Threesome");
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var images = new List<RemoteImageInfo>();
            string[] idParts = sceneID[0].Split('|');
            string sceneName = idParts[0];
            string sceneType = idParts.Length > 2 ? idParts[2].Replace("content", "Content") : "moviesContent";

            // Covers come from ES too (same source as Update).
            var esScene = await this.GetSceneFromElasticsearch(siteNum, sceneName, cancellationToken).ConfigureAwait(false);
            if (esScene != null)
            {
                string esImage = esScene["img"]?.ToString();
                if (!string.IsNullOrEmpty(esImage))
                {
                    images.Add(new RemoteImageInfo { Url = esImage, Type = ImageType.Primary });
                }

                return images;
            }

            var detailsPageJson = await this.GetJSONfromPage(Helper.GetSearchSearchURL(SiteKey.FromLegacy(siteNum)) + sceneName, cancellationToken);
            JToken detailsPageElements = null;

            if (detailsPageJson != null)
            {
                if (detailsPageJson[sceneType] != null && detailsPageJson[sceneType][sceneName] != null)
                {
                    detailsPageElements = detailsPageJson[sceneType][sceneName];
                }
                else if (detailsPageJson["videosContent"] != null && detailsPageJson["videosContent"][sceneName] != null)
                {
                    detailsPageElements = detailsPageJson["videosContent"][sceneName];
                }
            }

            if (detailsPageElements != null)
            {
                string imageUrl = detailsPageElements["img"]?.ToString();
                if (!string.IsNullOrEmpty(imageUrl))
                {
                    images.Add(new RemoteImageInfo { Url = imageUrl, Type = ImageType.Primary });
                }
            }

            return images;
        }

        private string GetSubNetwork(string subSite, string type = null)
        {
            string subSiteLower = subSite.Replace(" ", string.Empty).ToLowerInvariant();

            if (subSiteLower.StartsWith("teamskeetx") || (type == "search" && subSiteLower.StartsWith("mylfx")))
            {
                return "TeamSkeet";
            }

            if (type == null && subSiteLower.StartsWith("mylfx"))
            {
                return "MYLF";
            }

            var databases = new (HashSet<string> db, string name)[]
            {
                (MylfDB, "MYLF"),
                (TeamskeetDB, "TeamSkeet"),
                (SwappzDB, "Swappz"),
                (FreeuseDB, "FreeUse"),
                (PervzDB, "Pervz"),
                (FamilystrokesDB, "Family Strokes"),
            };

            var cleanSubSite = Regex.Replace(subSite, @"\W", string.Empty).ToLowerInvariant();
            foreach (var (db, name) in databases)
            {
                if (db.Any(x => Regex.Replace(x, @"\W", string.Empty).ToLowerInvariant() == cleanSubSite))
                {
                    return name;
                }
            }

            return null;
        }

        private string GetSubSite(string subSite)
        {
            var databases = new[] { MylfDB, TeamskeetDB, SwappzDB, FreeuseDB, PervzDB, FamilystrokesDB };
            var cleanSubSite = Regex.Replace(subSite, @"\W", string.Empty).ToLowerInvariant();
            foreach (var db in databases)
            {
                foreach (var site in db)
                {
                    if (Regex.Replace(site, @"\W", string.Empty).ToLowerInvariant() == cleanSubSite)
                    {
                        return site;
                    }
                }
            }

            return subSite;
        }

        /// <summary>
        /// Full scene document (_source) from Elasticsearch;
        /// the tour pages no longer embed the metadata.
        /// </summary>
        /// <param name="siteNum">Site numbers.</param>
        /// <param name="sceneName">Scene id (slug).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Scene _source, or null.</returns>
        private async Task<JObject> GetSceneFromElasticsearch(int[] siteNum, string sceneName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(sceneName))
            {
                return null;
            }

            string searchNetwork = this.GetSubNetwork(Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum)), "search");
            if (string.IsNullOrEmpty(searchNetwork))
            {
                searchNetwork = "Reptyle";
            }

            string bundle = this.GetBundle(searchNetwork);
            string esURL = $"https://tours-store.psmcdn.net/{bundle}/_search?q={Uri.EscapeDataString($"id:\"{sceneName}\"")}&size=1";

            var httpResult = await HTTP.Request(esURL, cancellationToken).ConfigureAwait(false);
            if (!httpResult.IsOK)
            {
                return null;
            }

            try
            {
                var json = JObject.Parse(httpResult.Content);
                if (json["hits"]?["hits"] is JArray hits && hits.Count > 0)
                {
                    return hits[0]["_source"] as JObject;
                }
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                Logger.Error($"Reptyle ES detail error: {e.Message}");
            }

            return null;
        }

        /// <summary>
        /// Fill metadata from the ES document (title, description, date, site, actors, tags, images).
        /// </summary>
        /// <param name="result">Result to fill.</param>
        /// <param name="siteNum">Site numbers.</param>
        /// <param name="scene">ES _source。</param>
        private void FillFromElasticsearch(MetadataResult<BaseItem> result, int[] siteNum, JObject scene)
        {
            // ES titles come from HTML sources, so decode entities before ParseTitle.
            string title = Helper.ParseTitle(
                System.Net.WebUtility.HtmlDecode(scene["title"]?.ToString() ?? string.Empty),
                siteNum);
            if (string.IsNullOrEmpty(title))
            {
                return;
            }

            var movie = (Movie)result.Item;
            string sceneId = scene["id"]?.ToString() ?? string.Empty;
            string detailsSubSite = scene["site"]?["name"]?.ToString() ?? Helper.GetSearchSiteName(SiteKey.FromLegacy(siteNum));
            string subSite = this.GetSubSite(detailsSubSite);
            string subNetwork = this.GetSubNetwork(subSite);

            string baseUrl = Helper.GetSearchBaseURL(SiteKey.FromLegacy(siteNum)).TrimEnd('/');
            movie.ExternalId = $"{baseUrl}/movies/{sceneId}";
            movie.Name = title;

            string overview = HTML.StripHtml(scene["description"]?.ToString() ?? string.Empty);
            if (!string.IsNullOrEmpty(overview))
            {
                movie.Overview = overview;
            }

            movie.AddStudio(string.IsNullOrEmpty(subNetwork) ? "Reptyle" : subNetwork);
            if (subSite != subNetwork)
            {
                movie.AddStudio(subSite);
            }

            movie.AddCollection(subSite);

            if (scene["publishedDate"] != null && DateParser.TryParseInvariant(scene["publishedDate"].ToString(), out var publishedDate))
            {
                movie.PremiereDate = publishedDate;
                movie.ProductionYear = publishedDate.Year;
            }

            if (scene["models"] is JArray models)
            {
                foreach (var model in models)
                {
                    string actorName = model["title"]?.ToString();
                    if (string.IsNullOrEmpty(actorName))
                    {
                        continue;
                    }

                    result.AddPerson(new PersonInfo
                    {
                        Name = actorName,
                        ImageUrl = model["img"]?.ToString(),
                        Type = PlatformAdapter.Actor,
                    });
                }
            }

            if (scene["tags"] is JArray tags)
            {
                foreach (var tag in tags)
                {
                    string tagName = tag.ToString();
                    if (!string.IsNullOrEmpty(tagName))
                    {
                        movie.AddGenre(tagName);
                    }
                }
            }

            result.HasMetadata = true;
        }

        private async Task<JObject> GetJSONfromPage(string url, CancellationToken cancellationToken)
        {
            var httpResult = await HTTP.Request(url, HttpMethod.Get, cancellationToken, null, AgeCookie);
            if (httpResult.IsOK)
            {
                var match = Regex.Match(httpResult.Content, @"window\.__INITIAL_STATE__\s*=\s*(.*?);\s*(?:window\b|<\/script>)", RegexOptions.Singleline);
                if (match.Success)
                {
                    try
                    {
                        var json = JObject.Parse(match.Groups[1].Value);
                        return json["content"] as JObject;
                    }
                    catch
                    {
                        // ignored
                    }
                }
            }

            return null;
        }
    }
}
