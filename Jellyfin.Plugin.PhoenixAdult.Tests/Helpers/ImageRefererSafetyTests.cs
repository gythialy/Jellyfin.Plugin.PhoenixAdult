using PhoenixAdult.Helpers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

/// <summary>
/// A referer rule authorizes a host, never text that happens to occur elsewhere in the URL.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class ImageRefererSafetyTests
{
    public ImageRefererSafetyTests()
    {
        TestInitializer.Init();
    }

    [Theory]
    [InlineData("https://example.com/cover.jpg", "example.com", true)]
    [InlineData("https://cdn.example.com/cover.jpg", "example.com", true)]
    [InlineData("https://deep.cdn.example.com/cover.jpg", "example.com", true)]
    [InlineData("https://EXAMPLE.COM./cover.jpg", "example.com", true)]
    [InlineData("https://notexample.com/cover.jpg", "example.com", false)]
    [InlineData("https://example.com.attacker.test/cover.jpg", "example.com", false)]
    [InlineData("https://example.com@attacker.test/cover.jpg", "example.com", false)]
    [InlineData("https://attacker.test/path/example.com/cover.jpg", "example.com", false)]
    [InlineData("https://attacker.test/?next=https://example.com/cover.jpg", "example.com", false)]
    [InlineData("not a URL containing example.com", "example.com", false)]
    public void ResolveImageReferer_MatchesOnlyExactHostOrSubdomain(string url, string ruleHost, bool expected)
    {
        var referer = Helper.ResolveImageReferer(url, new[] { $"{ruleHost}=https://referer.test/" });

        Assert.Equal(expected ? "https://referer.test/" : null, referer);
    }

    [Fact]
    public void ResolveImageReferer_DisabledRuleDoesNotMatchSiblingOrImpostorHost()
    {
        var rules = new[] { "cdn.example.com=" };

        Assert.Null(Helper.ResolveImageReferer("https://cdn.example.com/cover.jpg", rules));
        Assert.Null(Helper.ResolveImageReferer("https://images.cdn.example.com/cover.jpg", rules));
        Assert.Equal("https://referer.test/", Helper.ResolveImageReferer("https://images.example.com/cover.jpg", rules.Append("example.com=https://referer.test/")));
        Assert.Equal("https://referer.test/", Helper.ResolveImageReferer("https://notcdn.example.com/cover.jpg", rules.Append("example.com=https://referer.test/")));
    }

    [Theory]
    [InlineData("https://cdn.example.com/cover.jpg")]
    [InlineData("https://images.cdn.example.com/cover.jpg")]
    public void ResolveImageReferer_UserRuleTakesPrecedenceOverBuiltInRule(string url)
    {
        var referer = Helper.ResolveImageReferer(url, new[] { "example.com=https://custom.test/" });

        Assert.Equal("https://custom.test/", referer);
    }
}
