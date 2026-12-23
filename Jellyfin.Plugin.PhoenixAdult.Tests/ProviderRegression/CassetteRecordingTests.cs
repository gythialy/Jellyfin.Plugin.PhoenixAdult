using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Sdk;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// Records cassettes for the provider regression cases (hits real sites).
/// Enabled only with PHOENIX_RECORD_CASSETTES=1 so a normal online run never rewrites them;
/// afterwards <see cref="CassetteReplayTests"/> runs the same cases offline.
/// </summary>
[Trait("Category", "Online")]
public class CassetteRecordingTests
{
    private const string EnableVariable = "PHOENIX_RECORD_CASSETTES";

    /// <summary>Every catalog case that can be recorded.</summary>
    public static IEnumerable<object[]> Cases
        => ProviderCaseCatalog.Current.Cases
            .Where(c => c.Kind is ProviderCaseKind.Search or ProviderCaseKind.Update or ProviderCaseKind.E2e)
            .Select(c => new object[] { c });

    [Theory(DisplayName = "Provider 录制（写 cassette）")]
    [MemberData(nameof(Cases))]
    public async Task Record_Case(ProviderCase c)
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
        {
            Console.WriteLine($"ℹ️ {c.Id} :: 未设置 {EnableVariable}=1，跳过录制");
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));

        try
        {
            await CassetteRecorder.RecordAsync(c, timeout.Token);
            Console.WriteLine($"🗄️ {c.Id} ({c.Handler}) recorded");
        }
        catch (Exception ex) when (ProviderRegressionRunner.IsEnvironmentSkip(ex))
        {
            Console.WriteLine($"ℹ️ {c.Id} :: SKIP 环境依赖");
        }
        catch (XunitException ex)
        {
            Console.WriteLine($"❌ {c.Id} :: {ProviderRegressionRunner.FirstLine(ex.Message)}");
            throw;
        }
    }
}
