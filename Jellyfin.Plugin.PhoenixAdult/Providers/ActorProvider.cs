using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Configuration;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

#if __EMBY__
using MediaBrowser.Common.Net;
#else
using System.Net.Http;
#endif

namespace PhoenixAdult.Providers
{
    public class ActorProvider : IRemoteMetadataProvider<Person, PersonLookupInfo>
    {
        /// <summary>
        /// Actor metadata sources by priority: Freeones has the most fields,
        /// ThePornDB needs a token and returns empty without one.
        /// </summary>
        private static readonly (string SiteName, int Group)[] ActorProviders =
        {
            ("Freeones", 43),
            ("Babepedia", 231),
            ("AV-LEAGUE", 232),
            ("ThePornDB", 233),
        };

        public string Name => Plugin.Instance.Name;

        public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(PersonLookupInfo searchInfo, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();

            if (searchInfo == null || searchInfo.ProviderIds.Any(o => !string.IsNullOrEmpty(o.Value)))
            {
                return result;
            }

            var searchName = searchInfo.Name;
            if (Plugin.Instance.Configuration.PreferedActorNameSource == PreferedActorNameSource.LocalDatabase)
            {
                searchName = Actors.ResolveWithJapaneseStyle(searchName);
            }

            DateTime? searchDateObj = null;
            if (searchInfo.PremiereDate.HasValue)
            {
#if __EMBY__
                searchDateObj = searchInfo.PremiereDate.Value.DateTime;
#else
                searchDateObj = searchInfo.PremiereDate.Value;
#endif
            }

            // Sources run in parallel with a short per-source budget: one Cloudflare-walled
            // site used to hold the whole request for 120 seconds.
            var perSource = ActorProviders.Select(source => this.SearchSourceAsync(
                source.SiteName, source.Group, searchName, searchDateObj, cancellationToken));
            var sourceResults = await Task.WhenAll(perSource).ConfigureAwait(false);

            var collected = new List<RemoteSearchResult>();
            foreach (var source in sourceResults)
            {
                if (source.Results == null || source.Results.Count == 0)
                {
                    continue;
                }

                foreach (var scene in source.Results)
                {
                    scene.ProviderIds[this.Name] = $"{source.SiteNum[0]}#{source.SiteNum[1]}#" + scene.ProviderIds[this.Name];
                    scene.Name = (scene.Name ?? string.Empty).Trim();
                }

                collected.AddRange(source.Results);
            }

            // Merge: dedupe by name (first source wins), then sort by similarity;
            // OrderBy is stable, so ties keep the source priority.
            result = collected
                .GroupBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
                .Select(o => o.First())
                .OrderByDescending(o => 100 - LevenshteinDistance.Calculate(searchName, o.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return result;
        }

        // Babepedia needs ~40s behind Cloudflare when the clearance is cold; a shorter
        // budget cut it off while it would have returned results.
        private const int PerSourceTimeoutSeconds = 45;

        private async Task<(List<RemoteSearchResult> Results, int[] SiteNum)> SearchSourceAsync(
            string siteName,
            int group,
            string searchName,
            DateTime? searchDate,
            CancellationToken cancellationToken)
        {
            var siteNum = new[] { group, 0 };
            var label = $"{siteName} ({siteNum[0]}:{siteNum[1]})";
            var actorName = Helper.GetClearTitle($"{siteName} {searchName}", siteName);

            Logger.Info($"site: {siteNum[0]}:{siteNum[1]} ({siteName})");
            Logger.Info($"actorName: {actorName}");

            var provider = Helper.GetProviderBySiteID(siteNum[0]);
            if (provider == null)
            {
                return (new List<RemoteSearchResult>(), siteNum);
            }

            var elapsed = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(PerSourceTimeoutSeconds));

            try
            {
                // The token alone does nothing when the call is stuck on a connection or a
                // FlareSolverr lock, so a timer races it as a hard deadline.
                var search = provider.Search(SiteKey.FromLegacy(siteNum), actorName, searchDate, cts.Token);
                var first = await Task.WhenAny(search, Task.Delay(TimeSpan.FromSeconds(PerSourceTimeoutSeconds), cancellationToken)).ConfigureAwait(false);

                if (first != search)
                {
                    // Still running at the deadline: abandon it, its token is cancelled by cts.
                    _ = search.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    Logger.Warning($"Actor source {label} still running after {PerSourceTimeoutSeconds}s, abandoned");
                    return (new List<RemoteSearchResult>(), siteNum);
                }

                // It finished inside the deadline: the result, or the real reason it failed.
                var results = await search.ConfigureAwait(false);
                Logger.Debug($"Actor source {label} returned {results?.Count ?? 0} results in {elapsed.Elapsed.TotalSeconds:F1}s");
                return (results, siteNum);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                // A slow or blocked source must not fail the whole actor lookup.
                Logger.Warning($"Actor source {label} failed after {elapsed.Elapsed.TotalSeconds:F1}s: {e.GetType().Name}: {e.Message}");
                return (new List<RemoteSearchResult>(), siteNum);
            }
        }

        public async Task<MetadataResult<Person>> GetMetadata(PersonLookupInfo info, CancellationToken cancellationToken)
        {
            var result = new MetadataResult<Person>()
            {
                HasMetadata = false,
                Item = new Person(),
            };

            if (info == null)
            {
                return result;
            }

            string[] curID = null;
            var sceneID = info.ProviderIds;
            if (sceneID.TryGetValue(this.Name, out var externalID))
            {
                curID = externalID.Split('#');
            }

            if ((!sceneID.ContainsKey(this.Name) || curID == null || curID.Length < 3) && !Plugin.Instance.Configuration.DisableAutoIdentify)
            {
                var searchResults = await this.GetSearchResults(info, cancellationToken).ConfigureAwait(false);
                if (searchResults.Any())
                {
                    sceneID = searchResults.First().ProviderIds;

                    sceneID.TryGetValue(this.Name, out externalID);
                    curID = externalID.Split('#');
                }
            }

            if (curID == null || curID.Length < 3)
            {
                return result;
            }

            var siteNum = new int[2] { int.Parse(curID[0], CultureInfo.InvariantCulture), int.Parse(curID[1], CultureInfo.InvariantCulture) };

            var provider = Helper.GetProviderBySiteID(siteNum[0]);
            if (provider != null)
            {
                Logger.Info($"PhoenixAdult Actor ID: {externalID}");

                MetadataResult<BaseItem> res = null;
                try
                {
                    res = await provider.Update(SiteKey.FromLegacy(siteNum), curID.Skip(2).ToArray(), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    Logger.Error($"Actor Update error: \"{e}\"");

                    await Analytics.Send(
                        new AnalyticsExeption
                        {
                            Request = externalID,
                            SearchTitle = info.Name,
                            ProviderName = provider.ToString(),
                            Exception = e,
                        }, cancellationToken).ConfigureAwait(false);
                }

                if (res != null)
                {
                    result.HasMetadata = true;
                    result.Item = (Person)res.Item;
                }

                if (result.HasMetadata)
                {
                    result.Item.ProviderIds.Update(this.Name, sceneID[this.Name]);
                    result.Item.ProviderIds.Update(this.Name + "URL", result.Item.ExternalId);

                    var canonicalName = info.Name;
                    if (Plugin.Instance.Configuration.PreferedActorNameSource == PreferedActorNameSource.LocalDatabase)
                    {
                        canonicalName = Actors.ResolveWithJapaneseStyle(info.Name);
                    }

                    result.Item.OriginalTitle = WebUtility.HtmlDecode(result.Item.OriginalTitle);
                    var aliases = (result.Item.OriginalTitle ?? string.Empty).Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    var newAliases = new List<string>();
                    foreach (var name in aliases)
                    {
                        var actorName = name.Trim();

                        if (!string.IsNullOrEmpty(actorName) && !newAliases.Contains(actorName, StringComparer.Ordinal))
                        {
                            newAliases.Add(actorName);
                        }
                    }

                    var bornPlaceList = new List<string>();
                    if (result.Item.ProductionLocations != null && result.Item.ProductionLocations.Any())
                    {
                        foreach (var bornPlace in result.Item.ProductionLocations[0].Split(","))
                        {
                            var location = bornPlace.Trim();

                            if (!string.IsNullOrEmpty(location))
                            {
                                bornPlaceList.Add(location);
                            }
                        }

                        result.Item.ProductionLocations = new string[] { string.Join(", ", bornPlaceList) };
                    }

                    if (!string.IsNullOrEmpty(canonicalName)
                        && !newAliases.Contains(canonicalName, StringComparer.OrdinalIgnoreCase)
                        && !string.Equals(canonicalName, info.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        newAliases.Add(canonicalName);
                    }

                    if (!newAliases.Contains(info.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        result.HasMetadata = false;
                    }

                    result.Item.OriginalTitle = string.Join(", ", newAliases);

                    if (!string.IsNullOrEmpty(result.Item.Overview))
                    {
                        result.Item.Overview = HttpUtility.HtmlDecode(result.Item.Overview).Trim();
                    }

                    if (result.Item.PremiereDate.HasValue)
                    {
                        result.Item.ProductionYear = result.Item.PremiereDate.Value.Year;
                    }

                    if (Plugin.Instance.Configuration.TagActors)
                    {
                        result.Item.AddTag(Plugin.Instance.Configuration.TagActorValue);
                    }
                }
            }

            return result;
        }

#if __EMBY__
        public Task<HttpResponseInfo> GetImageResponse(string url, CancellationToken cancellationToken)
#else
        public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
#endif
        {
            return Helper.GetImageResponse(url, cancellationToken);
        }
    }
}
