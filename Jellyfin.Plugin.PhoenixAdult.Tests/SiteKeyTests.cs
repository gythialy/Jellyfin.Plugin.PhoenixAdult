namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// SiteKey round-trips the legacy int[] contract without losing a null.
/// </summary>
public class SiteKeyTests
{
    [Fact]
    public void FromLegacy_NullOrShort_ReturnsDefault()
    {
        Assert.Equal(default, global::PhoenixAdult.Sites.SiteKey.FromLegacy(null));
        Assert.Equal(default, global::PhoenixAdult.Sites.SiteKey.FromLegacy(new[] { 5 }));
    }

    [Fact]
    public void FromLegacy_ToLegacy_RoundTrips()
    {
        var key = global::PhoenixAdult.Sites.SiteKey.FromLegacy(new[] { 48, 3 });

        Assert.Equal(48, key.Group);
        Assert.Equal(3, key.Site);
        Assert.Equal(new[] { 48, 3 }, key.ToLegacy());
        Assert.Equal("48:3", key.ToString());
    }
}
