using System;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// One row of data/SiteList.json with named fields:
    /// display name, base URL and search URL.
    /// </summary>
    public sealed record SiteInfo(string Name, string BaseUrl, string SearchUrl)
    {
        /// <summary>
        /// Read the entry for a site; a missing group or site yields empty fields instead of throwing,
        /// and a field missing from the row falls back to the first site in the group that has it.
        /// </summary>
        /// <param name="siteList">Loaded SiteList data.</param>
        /// <param name="site">Site identity.</param>
        /// <returns>The site's entry.</returns>
        internal static SiteInfo From(Database.SiteListStructure siteList, SiteKey site)
        {
            if (siteList.Sites == null
                || !siteList.Sites.TryGetValue(site.Group, out var group)
                || group == null)
            {
                return new SiteInfo(string.Empty, string.Empty, string.Empty);
            }

            group.TryGetValue(site.Site, out var row);

            var name = ValueAt(row, 0) ?? group.FirstValueAt(0) ?? string.Empty;
            var baseUrl = ValueAt(row, 1) ?? group.FirstValueAt(1) ?? string.Empty;
            var searchUrl = ValueAt(row, 2) ?? group.FirstValueAt(2) ?? string.Empty;

            // Relative search URLs hang off the base URL.
            if (!string.IsNullOrEmpty(searchUrl)
                && !searchUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                searchUrl = baseUrl + searchUrl;
            }

            return new SiteInfo(name, baseUrl, searchUrl);
        }

        // An empty string counts as missing, matching the IsNullOrEmpty checks this replaced.
        private static string ValueAt(string[] row, int index)
            => row != null && row.Length > index && !string.IsNullOrEmpty(row[index]) ? row[index] : null;
    }
}
