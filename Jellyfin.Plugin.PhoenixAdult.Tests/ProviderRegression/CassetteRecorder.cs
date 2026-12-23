using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// Records one provider regression case: runs the same calls as the online suite with the HTTP
/// client replaced by a recording handler, then stores the responses and the result snapshots.
/// </summary>
internal static class CassetteRecorder
{
    /// <summary>
    /// Record a case. Search cases record the first hit and, when <see cref="ProviderCase.Chain"/>
    /// is set, the Update and GetImages that follow it.
    /// </summary>
    public static async Task RecordAsync(ProviderCase c, CancellationToken cancellationToken = default)
    {
        var provider = ProviderRegressionRunner.ResolveProvider(c);
        var handler = CassetteHandler.Record(c.Id);
        var cassette = new Cassette
        {
            CaseId = c.Id,
            RecordedAtUtc = DateTime.UtcNow,
        };

        using var scope = new HttpClientTestScope(handler);

        // A failed run still records what it got: replaying it keeps the failure observable,
        // and a later real fix shows up as a cassette mismatch instead of silently dropping the case.
        try
        {

            switch (c.Kind)
            {
                case ProviderCaseKind.Update:
                    var update = await ProviderRegressionRunner.UpdateByUrlAsync(provider, c, cancellationToken).ConfigureAwait(false);
                    cassette.Update = CaseSnapshot.FromMetadata(update);
                    break;

                case ProviderCaseKind.Search:
                    var outcome = await ProviderRegressionRunner.SearchAsync(provider, c, cancellationToken).ConfigureAwait(false);
                    cassette.Search = CaseSnapshot.FromSearch(outcome.Results);
                    if (c.Chain && outcome.Results.Count > 0)
                    {
                        var sceneId = ProviderRegressionRunner.SceneIdFrom(outcome.Results[0]);
                        var meta = await ProviderRegressionRunner.UpdateWithSceneIdAsync(provider, c, sceneId, cancellationToken).ConfigureAwait(false);
                        cassette.Update = CaseSnapshot.FromMetadata(meta);
                        var images = await provider.GetImages(c.SiteNum, sceneId, meta.Item, cancellationToken).ConfigureAwait(false);
                        cassette.Images = CaseSnapshot.FromImages(images);
                    }

                    break;

                case ProviderCaseKind.E2e:
                    var e2e = await ProviderRegressionRunner.RunE2eAsync(c, cancellationToken).ConfigureAwait(false);
                    cassette.Search = CaseSnapshot.FromSearch(e2e.SearchResults);
                    if (e2e.Meta != null)
                    {
                        cassette.Update = new MetadataSnapshot(
                            e2e.Meta.Item.Name,
                            e2e.Meta.Item.OriginalTitle,
                            e2e.Meta.Item.Overview,
                            e2e.Meta.Item.PremiereDate,
                            e2e.Meta.Item.ProductionYear,
                            e2e.Meta.Item.RunTimeTicks,
                            e2e.Meta.Item.CommunityRating,
                            e2e.Meta.Item.OfficialRating,
                            e2e.Meta.Item.Genres ?? Array.Empty<string>(),
                            e2e.Meta.Item.Tags ?? Array.Empty<string>(),
                            e2e.Meta.Item.Studios ?? Array.Empty<string>(),
                            e2e.Meta.Item.ExternalId,
                            CaseSnapshot.ProviderIdPairs(e2e.Meta.Item.ProviderIds),
                            e2e.Meta.People.Select(p => new PersonSnapshot(p.Name, p.Type.ToString(), p.Role)).ToArray());
                    }

                    break;

                default:
                    throw new InvalidOperationException($"{c.Id}: kind {c.Kind} 不支持录制");
            }
        }
        catch (Exception e) when (e is not InvalidOperationException)
        {
            cassette.Search ??= new List<SearchResultSnapshot>();
            Console.WriteLine($"⚠️ {c.Id} :: 录制时失败，保存已收到的响应: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            cassette.Responses.AddRange(handler.Recorded);
            CassetteStore.Save(cassette);
        }
    }

    /// <summary>Case ids grouped by handler, for coverage reports.</summary>
    public static string CoverageLine()
    {
        var ids = CassetteStore.RecordedCaseIds().ToList();
        return string.Format(CultureInfo.InvariantCulture, "{0} cassettes recorded", ids.Count);
    }
}
