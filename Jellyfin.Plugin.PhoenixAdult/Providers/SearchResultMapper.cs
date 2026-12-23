using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Providers
{
    /// <summary>
    /// Post-processing of raw search results: provider id prefixing, date/year fill and ordering.
    /// Moved out of MovieProvider so the ordering rules can be read (and tested) on their own.
    /// </summary>
    internal static class SearchResultMapper
    {
        /// <summary>
        /// Prefix each result's provider id with "group#site#", fill a missing date from the query
        /// and derive the production year.
        /// </summary>
        /// <param name="results">Results to rewrite in place.</param>
        /// <param name="providerName">This plugin's provider name.</param>
        /// <param name="siteNum">Site the search ran against.</param>
        /// <param name="searchDate">Date used for the search, optional.</param>
        public static void Normalize(IList<RemoteSearchResult> results, string providerName, int[] siteNum, DateTime? searchDate)
        {
            foreach (var scene in results)
            {
                scene.ProviderIds[providerName] = $"{siteNum[0]}#{siteNum[1]}#" + scene.ProviderIds[providerName];
                scene.Name = scene.Name.Trim();
                if (!scene.PremiereDate.HasValue && searchDate.HasValue)
                {
                    scene.PremiereDate = searchDate;
                }

                if (scene.PremiereDate.HasValue)
                {
                    scene.ProductionYear = scene.PremiereDate.Value.Year;
                }
            }
        }

        /// <summary>
        /// Order by index number, else by date distance when every result has a date,
        /// else by title similarity.
        /// </summary>
        /// <param name="results">Results to order.</param>
        /// <param name="searchTitle">Title the search used.</param>
        /// <param name="searchDate">Date the search used, optional.</param>
        /// <returns>The ordered list.</returns>
        public static List<RemoteSearchResult> Order(IEnumerable<RemoteSearchResult> results, string searchTitle, DateTime? searchDate)
        {
            var list = results as List<RemoteSearchResult> ?? results.ToList();
            if (list.Any(scene => scene.IndexNumber.HasValue))
            {
                return list.OrderByDescending(o => o.IndexNumber.HasValue).ThenByDescending(o => o.IndexNumber).ToList();
            }

            if (searchDate.HasValue
                && list.All(o => o.PremiereDate.HasValue)
                && list.Any(o => o.PremiereDate.Value != searchDate))
            {
                return list.OrderBy(o => Math.Abs((searchDate - o.PremiereDate).Value.TotalDays)).ToList();
            }

            return list
                .OrderByDescending(o => 100 - LevenshteinDistance.Calculate(searchTitle, Helper.GetClearTitle(o.Name), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }
}
