using System;
using System.Globalization;
using System.Linq;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Providers
{
    /// <summary>
    /// Turns a movie name (or file path) into the site to query, the cleaned search title
    /// and the search date. Pure: no HTTP, no plugin state except configuration reads.
    /// </summary>
    internal static class TitleResolver
    {
        /// <summary>Resolved search inputs.</summary>
        /// <param name="SiteNum">Matched site, null when none.</param>
        /// <param name="SiteName">Matched site name.</param>
        /// <param name="SearchTitle">Title to search with.</param>
        /// <param name="SearchDate">Date to search with, optional.</param>
        /// <param name="ExplicitSite">True only when the site came from the title itself, not from a fallback.</param>
        internal readonly record struct Resolved(int[] SiteNum, string SiteName, string SearchTitle, DateTime? SearchDate, bool ExplicitSite);

        /// <summary>
        /// Resolve from a path first (when enabled), then from the name and abbreviations.
        /// </summary>
        /// <param name="name">Movie name.</param>
        /// <param name="path">File path, optional.</param>
        /// <param name="premiereDate">Premiere date from the item, optional.</param>
        /// <param name="useFilePath">Whether the path is used for site detection.</param>
        /// <param name="defaultSiteName">Configured default site name, may be empty.</param>
        /// <returns>The resolved inputs; SiteNum is null when nothing matched.</returns>
        public static Resolved Resolve(string name, string path, DateTime? premiereDate, bool useFilePath, string defaultSiteName)
        {
            var title = string.Empty;
            (int[] siteNum, string siteName) site = (null, null);
            var explicitSite = false;

            if (useFilePath && !string.IsNullOrEmpty(path))
            {
                Logger.Info($"searchInfo.Path: {path}");
                var full = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetFileNameWithoutExtension(path));
                foreach (var segment in full.Split(System.IO.Path.DirectorySeparatorChar).Reverse())
                {
                    title = $"{segment} {title}";
                    site = Helper.GetSiteFromTitle(segment);
                    if (site.siteNum != null)
                    {
                        explicitSite = true;
                        break;
                    }
                }
            }

            if (site.siteNum == null)
            {
                title = Helper.ReplaceAbbrieviation(name);
                site = Helper.GetSiteFromTitle(title);
                explicitSite = site.siteNum != null;
            }

            if (site.siteNum == null)
            {
                var newTitle = !string.IsNullOrEmpty(defaultSiteName)
                    ? $"{defaultSiteName} {name}"
                    : Helper.GetSiteNameFromTitle(name);

                if (!string.IsNullOrEmpty(newTitle) && !newTitle.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Info($"newTitle: {newTitle}");
                    title = Helper.ReplaceAbbrieviation(newTitle);
                    site = Helper.GetSiteFromTitle(title);
                }
            }

            if (site.siteNum == null)
            {
                return new Resolved(null, null, null, null, false);
            }

            var searchTitle = Helper.GetClearTitle(title, site.siteName);
            var fromTitle = Helper.GetDateFromTitle(searchTitle);
            searchTitle = fromTitle.searchTitle;
            var searchDate = fromTitle.searchDateObj ?? premiereDate;

            return string.IsNullOrEmpty(searchTitle)
                ? new Resolved(site.siteNum, site.siteName, null, null, explicitSite)
                : new Resolved(site.siteNum, site.siteName, searchTitle, searchDate, explicitSite);
        }

        /// <summary>Date text for logs and ordering, invariant format.</summary>
        /// <param name="date">Date, optional.</param>
        /// <returns>yyyy-MM-dd, or empty.</returns>
        public static string Format(DateTime? date)
            => date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
    }
}
