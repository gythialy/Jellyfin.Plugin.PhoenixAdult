using System.Text.Json;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// Projects provider results onto the fields that matter, so replay compares what the handler
/// produced instead of object identity.
/// </summary>
internal static class CaseSnapshot
{
    /// <summary>Search results.</summary>
    public static List<SearchResultSnapshot> FromSearch(IEnumerable<RemoteSearchResult> results)
        => results.Select(r => new SearchResultSnapshot(
                r.Name,
                r.ImageUrl,
                r.PremiereDate,
                r.ProductionYear,
                r.IndexNumber,
                r.IndexNumberEnd,
                r.SearchProviderName,
                ProviderIdPairs(r.ProviderIds)))
            .ToList();

    /// <summary>Update result.</summary>
    public static MetadataSnapshot FromMetadata(MetadataResult<BaseItem> result)
        => new(
            result.Item.Name,
            result.Item.OriginalTitle,
            result.Item.Overview,
            result.Item.PremiereDate,
            result.Item.ProductionYear,
            result.Item.RunTimeTicks,
            result.Item.CommunityRating,
            result.Item.OfficialRating,
            result.Item.Genres ?? Array.Empty<string>(),
            result.Item.Tags ?? Array.Empty<string>(),
            result.Item.Studios ?? Array.Empty<string>(),
            result.Item.ExternalId,
            ProviderIdPairs(result.Item.ProviderIds),
            result.People.Select(p => new PersonSnapshot(p.Name, p.Type.ToString(), p.Role)).ToArray());

    /// <summary>
    /// Canonical text of a snapshot: records hold arrays, whose default equality is by reference,
    /// so results are compared as JSON instead.
    /// </summary>
    public static string Canonical<T>(T value)
        => JsonSerializer.Serialize(value, CassetteStore.Options);

    /// <summary>Provider ids as "k=v" pairs in ordinal key order.</summary>
    public static string[] ProviderIdPairs(IDictionary<string, string> ids)
        => ids.OrderBy(o => o.Key, StringComparer.Ordinal)
            .Select(o => $"{o.Key}={o.Value}")
            .ToArray();

    /// <summary>Images.</summary>
    public static List<ImageSnapshot> FromImages(IEnumerable<RemoteImageInfo> images)
        => images.Select(i => new ImageSnapshot(i.Url, i.Type.ToString(), i.Language)).ToList();
}
