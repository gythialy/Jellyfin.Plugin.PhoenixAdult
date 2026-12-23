using System;
using System.Collections.Generic;
using System.Globalization;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// Site identity: group id plus site id inside the group.
    /// Replaces the int[] { group, site } passed through the provider interface.
    /// </summary>
    public readonly record struct SiteKey(int Group, int Site)
    {
        /// <summary>Convert from the legacy array form (null becomes default).</summary>
        /// <param name="siteNum">Legacy { group, site } array.</param>
        /// <returns>The key, or default when the array is null or short.</returns>
        public static SiteKey FromLegacy(int[] siteNum)
            => siteNum == null || siteNum.Length < 2 ? default : new SiteKey(siteNum[0], siteNum[1]);

        /// <summary>Convert back to the legacy array form.</summary>
        /// <returns>A new { group, site } array.</returns>
        public int[] ToLegacy() => new[] { this.Group, this.Site };

        /// <inheritdoc/>
        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "{0}:{1}", this.Group, this.Site);
    }
}
