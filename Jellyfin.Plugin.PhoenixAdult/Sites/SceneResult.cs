using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers.Utils;

namespace PhoenixAdult.Sites
{
    /// <summary>
    /// Builders for the result objects every site repeats by hand:
    /// the empty <see cref="MetadataResult{T}"/> skeleton and a <see cref="RemoteSearchResult"/>
    /// with the provider id and an optional parsed date.
    /// </summary>
    internal static class SceneResult
    {
        /// <summary>An empty movie metadata result, as every Update starts with.</summary>
        /// <returns>The result with a new movie and a people list.</returns>
        public static MetadataResult<BaseItem> EmptyMetadata()
            => new MetadataResult<BaseItem>
            {
                Item = new Movie(),
                People = new List<PersonInfo>(),
            };

        /// <summary>An empty movie metadata result already marked as having metadata.</summary>
        /// <returns>The result with a new movie.</returns>
        public static MetadataResult<BaseItem> PopulatedMetadata()
        {
            var result = EmptyMetadata();
            result.HasMetadata = true;
            return result;
        }

        /// <summary>An empty person metadata result.</summary>
        /// <returns>The result with a new person.</returns>
        public static MetadataResult<BaseItem> EmptyPerson()
            => new MetadataResult<BaseItem> { Item = new Person(), HasMetadata = false };

        /// <summary>An empty person metadata result marked as having metadata.</summary>
        /// <returns>The result with a new person.</returns>
        public static MetadataResult<BaseItem> PopulatedPerson()
            => new MetadataResult<BaseItem> { Item = new Person(), HasMetadata = true };

        /// <summary>A search result carrying this plugin's provider id.</summary>
        /// <param name="sceneId">Site-specific scene id (already encoded).</param>
        /// <param name="name">Display title.</param>
        /// <param name="imageUrl">Poster URL, optional.</param>
        /// <returns>The search result.</returns>
        public static RemoteSearchResult Search(string sceneId, string name, string imageUrl = null)
            => new RemoteSearchResult
            {
                ProviderIds = { { Plugin.Instance.Name, sceneId } },
                Name = name?.Trim(),
                ImageUrl = imageUrl,
            };

        /// <summary>A search result whose premiere date is parsed from site text.</summary>
        /// <param name="sceneId">Site-specific scene id (already encoded).</param>
        /// <param name="name">Display title.</param>
        /// <param name="imageUrl">Poster URL, optional.</param>
        /// <param name="date">Raw date text, optional.</param>
        /// <param name="formats">Formats to try; defaults to <see cref="DateParser.CommonFormats"/>.</param>
        /// <returns>The search result.</returns>
        public static RemoteSearchResult SearchWithDate(
            string sceneId,
            string name,
            string imageUrl,
            string date,
            params string[] formats)
        {
            var result = Search(sceneId, name, imageUrl);
            var parsed = formats.Length > 0 ? DateParser.TryParseExact(date, formats) : DateParser.TryParseAny(date);
            if (parsed.HasValue)
            {
                result.PremiereDate = parsed;
            }

            return result;
        }
    }
}
