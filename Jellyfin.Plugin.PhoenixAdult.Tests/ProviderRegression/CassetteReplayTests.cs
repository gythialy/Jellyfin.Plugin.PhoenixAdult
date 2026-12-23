using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Sdk;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// Offline replay of recorded provider cases: same handler, same inputs, recorded HTTP responses,
/// and every observable result field compared against the recording.
/// Recording is done by <see cref="CassetteRecordingTests"/>; a case without a cassette is not run here.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class CassetteReplayTests
{
    /// <summary>
    /// Every recorded cassette, including ones whose case left the catalog: those fail instead of
    /// being silently skipped, so a renamed case cannot quietly drop its coverage.
    /// </summary>
    public static IEnumerable<object[]> Cases
        => CassetteStore.RecordedCaseIds().Select(id => new object[] { id });

    [Theory(DisplayName = "Provider 录制回放")]
    [MemberData(nameof(Cases))]
    public async Task Replay_Case(string caseId)
    {
        var c = ProviderCaseCatalog.Current.Cases.FirstOrDefault(o => o.Id == caseId)!;
        Assert.True(c != null, $"{caseId}: cassette 在用例目录里没有对应用例（改名或删除后请同步 cassette）");

        var cassette = CassetteStore.Load(c!.Id);
        Assert.NotNull(cassette);

        var provider = ProviderRegressionRunner.ResolveProvider(c);
        var handler = CassetteHandler.Replay(c.Id, cassette!);
        using var scope = new HttpClientTestScope(handler);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));

        try
        {
            switch (c.Kind)
            {
                case ProviderCaseKind.Update:
                    var update = await ProviderRegressionRunner.UpdateByUrlAsync(provider, c, timeout.Token);
                    Assert.Equal(CaseSnapshot.Canonical(cassette!.Update), CaseSnapshot.Canonical(CaseSnapshot.FromMetadata(update)));
                    break;

                case ProviderCaseKind.Search:
                    var outcome = await ProviderRegressionRunner.SearchAsync(provider, c, timeout.Token);
                    Assert.Equal(CaseSnapshot.Canonical(cassette!.Search), CaseSnapshot.Canonical(CaseSnapshot.FromSearch(outcome.Results)));
                    if (c.Chain && outcome.Results.Count > 0)
                    {
                        var sceneId = ProviderRegressionRunner.SceneIdFrom(outcome.Results[0]);
                        var meta = await ProviderRegressionRunner.UpdateWithSceneIdAsync(provider, c, sceneId, timeout.Token);
                        Assert.Equal(CaseSnapshot.Canonical(cassette.Update), CaseSnapshot.Canonical(CaseSnapshot.FromMetadata(meta)));
                        var images = await provider.GetImages(c.SiteNum, sceneId, meta.Item, timeout.Token);
                        Assert.Equal(CaseSnapshot.Canonical(cassette.Images), CaseSnapshot.Canonical(CaseSnapshot.FromImages(images)));
                    }

                    break;

                case ProviderCaseKind.E2e:
                    var e2e = await ProviderRegressionRunner.RunE2eAsync(c, timeout.Token);
                    Assert.Equal(CaseSnapshot.Canonical(cassette!.Search), CaseSnapshot.Canonical(CaseSnapshot.FromSearch(e2e.SearchResults)));
                    break;

                default:
                    throw new InvalidOperationException($"{c.Id}: kind {c.Kind} 不支持回放");
            }

            // A request the recording does not know means the code changed, not just the output.
            var extra = handler.Requests
                .GroupBy(u => u, StringComparer.Ordinal)
                .Where(g => g.Count() > cassette!.Responses.Count(e => e.Url == g.Key))
                .Select(g => $"{g.Key} x{g.Count() - cassette!.Responses.Count(e => e.Url == g.Key)}")
                .OrderBy(u => u, StringComparer.Ordinal)
                .ToList();
            Assert.True(extra.Count == 0, $"{c.Id}: 录制的请求之外多发了 {extra.Count} 个: {string.Join(", ", extra)}");
            Assert.Empty(handler.UnmatchedRequests);
        }
        catch (XunitException ex)
        {
            throw new XunitException($"{c.Id}: {ex.Message}");
        }
    }
}
