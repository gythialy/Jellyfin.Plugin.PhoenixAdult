using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

#if __EMBY__
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Configuration;
#else
using System.Net.Http;
#endif

namespace PhoenixAdult.Providers
{
    public class MovieImageProvider : IRemoteImageProvider
    {
        public string Name => Plugin.Instance.Name;

        public bool Supports(BaseItem item) => item is Movie;

        public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
            => new List<ImageType>
            {
                ImageType.Primary,
                ImageType.Backdrop,
                ImageType.Logo,
            };

#if __EMBY__
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, LibraryOptions libraryOptions, CancellationToken cancellationToken)
#else
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
#endif
        {
            return await GetImagesCore(item, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Host-independent image lookup, callable from sites on both hosts.</summary>
        /// <param name="item">Item with this plugin's provider id.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The remote images.</returns>
        public async Task<IEnumerable<RemoteImageInfo>> GetImagesCore(BaseItem item, CancellationToken cancellationToken)
        {
            IEnumerable<RemoteImageInfo> images = new List<RemoteImageInfo>();
            if (item == null)
            {
                return images;
            }

            if (!item.ProviderIds.TryGetValue(this.Name, out var externalID))
            {
                return images;
            }

            var curID = externalID.Split('#');
            if (curID.Length < 3)
            {
                return images;
            }

            var siteNum = new int[2] { int.Parse(curID[0], CultureInfo.InvariantCulture), int.Parse(curID[1], CultureInfo.InvariantCulture) };

            var provider = Helper.GetProviderBySiteID(siteNum[0]);
            if (provider != null)
            {
                try
                {
                    images = await provider.GetImages(SiteKey.FromLegacy(siteNum), curID.Skip(2).ToArray(), item, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    Logger.Error($"GetImages error: \"{e}\"");

                    await Analytics.Send(
                        new AnalyticsExeption
                        {
                            Request = string.Join("#", curID.Skip(2)),
                            SiteNum = siteNum,
                            Exception = e,
                        }, cancellationToken).ConfigureAwait(false);
                }

                // Complete protocol relative URLs; Uri parsing throws on them.
                images = NormalizeUrls(images);
                images = await AddSiteLogoFallback(images, siteNum, provider, cancellationToken).ConfigureAwait(false);
                images = await ImageHelper.GetImagesSizeAndValidate(images, cancellationToken).ConfigureAwait(false);

                // Referer protected images must go through the plugin proxy.
                images = ImageProxyUrl.WrapForDownload(images);
            }

            return images;
        }

        /// <summary>
        /// Site handlers without a logo of their own borrow a ThePornDB site logo.
        /// ThePornDB itself already resolves its scene site logo in GetImages.
        /// </summary>
        private static async Task<IEnumerable<RemoteImageInfo>> AddSiteLogoFallback(IEnumerable<RemoteImageInfo> images, int[] siteNum, IProviderBase provider, CancellationToken cancellationToken)
        {
            var normalized = images.ToList();
            if (provider is NetworkThePornDB || normalized.Any(o => o.Type == ImageType.Logo && !string.IsNullOrEmpty(o.Url)))
            {
                return normalized;
            }

            string logoUrl;
            try
            {
                logoUrl = await NetworkThePornDB.GetSiteLogo(Helper.GetSearchSiteName(siteNum), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Logger.Error($"GetSiteLogo error: \"{e}\"");
                return normalized;
            }

            if (!string.IsNullOrEmpty(logoUrl))
            {
                normalized.Add(new RemoteImageInfo
                {
                    Url = logoUrl,
                    Type = ImageType.Logo,
                    ProviderName = Plugin.Instance.Name,
                });
            }

            return normalized;
        }

        private static IEnumerable<RemoteImageInfo> NormalizeUrls(IEnumerable<RemoteImageInfo> images)
        {
            if (images == null)
            {
                return Array.Empty<RemoteImageInfo>();
            }

            var normalized = new List<RemoteImageInfo>();
            foreach (var image in images)
            {
                if (image == null || string.IsNullOrEmpty(image.Url))
                {
                    continue;
                }

                if (image.Url.StartsWith("//", StringComparison.Ordinal))
                {
                    image.Url = "https:" + image.Url;
                }

                normalized.Add(image);
            }

            return normalized;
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
