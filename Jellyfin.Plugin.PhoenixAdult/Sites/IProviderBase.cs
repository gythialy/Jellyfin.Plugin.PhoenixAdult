using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;

namespace PhoenixAdult.Sites
{
    internal interface IProviderBase
    {
        Task<List<RemoteSearchResult>> Search(int[] siteNum, string searchTitle, DateTime? searchDate, CancellationToken cancellationToken);

        Task<MetadataResult<BaseItem>> Update(int[] siteNum, string[] sceneID, CancellationToken cancellationToken);

        Task<IEnumerable<RemoteImageInfo>> GetImages(int[] siteNum, string[] sceneID, BaseItem item, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Typed entry points over the legacy array contract. Sites keep implementing
    /// <see cref="IProviderBase"/>; callers use these so a site identity is never an int[] index.
    /// </summary>
    internal static class ProviderBaseExtensions
    {
        public static Task<List<RemoteSearchResult>> Search(
            this IProviderBase provider,
            SiteKey site,
            string searchTitle,
            DateTime? searchDate,
            CancellationToken cancellationToken)
            => provider.Search(site.ToLegacy(), searchTitle, searchDate, cancellationToken);

        public static Task<MetadataResult<BaseItem>> Update(
            this IProviderBase provider,
            SiteKey site,
            string[] sceneID,
            CancellationToken cancellationToken)
            => provider.Update(site.ToLegacy(), sceneID, cancellationToken);

        public static Task<IEnumerable<RemoteImageInfo>> GetImages(
            this IProviderBase provider,
            SiteKey site,
            string[] sceneID,
            BaseItem item,
            CancellationToken cancellationToken)
            => provider.GetImages(site.ToLegacy(), sceneID, item, cancellationToken);
    }
}
