using PhoenixAdult;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline checks for static constant strings that end up in HTTP headers.
/// </summary>
public class ConstsTests
{
    [Fact]
    public void PluginVersion_IsAscii()
    {
        TestInitializer.Init();

        var version = Consts.PluginVersion;

        Assert.False(string.IsNullOrEmpty(version));
        Assert.All(version, ch => Assert.InRange((int)ch, 32, 126));
    }
}
