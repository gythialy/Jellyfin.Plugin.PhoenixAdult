using System.Collections.Generic;
using System.Linq;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// Lookup helpers over one SiteList group (site id to row).
    /// </summary>
    internal static class SiteRowExtensions
    {
        /// <summary>First non-empty value at a column across the group, in site order.</summary>
        /// <param name="group">Rows of one site group.</param>
        /// <param name="index">Column index.</param>
        /// <returns>The value, or null.</returns>
        public static string FirstValueAt(this Dictionary<int, string[]> group, int index)
            => group.Values
                .Where(row => row != null && row.Length > index && !string.IsNullOrEmpty(row[index]))
                .Select(row => row[index])
                .FirstOrDefault();
    }
}
