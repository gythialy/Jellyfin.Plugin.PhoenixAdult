using System.Diagnostics;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Site lookup and SiteList access: same answers as the old full scan, without its cost.
/// </summary>
public class SiteLookupTests
{
    [Fact]
    public void GetSiteFromTitle_LongestNormalisedPrefixWins()
    {
        TestInitializer.Init();

        var (siteNum, siteName) = Helper.GetSiteFromTitle("JavDB ABC-123");

        Assert.NotNull(siteNum);
        Assert.False(string.IsNullOrEmpty(siteName));

        // The matched name must be the longest site name that is a prefix, so no longer
        // prefix of the title can belong to another site.
        var clearTitle = System.Text.RegularExpressions.Regex.Replace("JavDB ABC-123", @"\W", string.Empty);
        var longer = global::PhoenixAdult.Helpers.Utils.Database.SiteList.Sites
            .SelectMany(g => g.Value.Select(s => new { Name = System.Text.RegularExpressions.Regex.Replace(s.Value[0] ?? string.Empty, @"\W", string.Empty) }))
            .Where(n => n.Name.Length > siteName.Length && clearTitle.StartsWith(n.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(longer);
    }

    [Fact]
    public void GetSiteFromTitle_UnknownTitle_ReturnsNull()
    {
        TestInitializer.Init();

        var (siteNum, siteName) = Helper.GetSiteFromTitle("zzzz-no-such-site-zzzz");

        Assert.Null(siteNum);
        Assert.Null(siteName);
    }

    [Fact]
    public void GetSiteFromTitle_BellesaFilms_UsesTheBellesaHandler()
    {
        TestInitializer.Init();

        var (siteNum, siteName) = Helper.GetSiteFromTitle("BellesaFilms.26.12.24.Iris.Leon.Ameena.Green.And.Ophelia.Fae.Christmas.Past.Meets.Presents.XXX.1080p.HEVC.x265.PRT");

        Assert.Equal(new[] { 76, 0 }, siteNum);
        Assert.Equal("BellesaFilms", siteName);
    }

    [Fact]
    public void SiteInfo_Group2_StillResolvesTheProject1SearchUrl()
    {
        TestInitializer.Init();

        // Property Sex carries the shared Project1 search URL; the other group 2 sites inherit it.
        foreach (var site in new[] { 2, 14 })
        {
            var info = SiteInfo.From(global::PhoenixAdult.Helpers.Utils.Database.SiteList, SiteKey.FromLegacy(new[] { 2, site }));

            Assert.Equal("https://site-api.project1service.com", info.SearchUrl);
        }
    }

    [Fact]
    public void SiteInfo_MissingSite_ReturnsEmptyInsteadOfThrowing()
    {
        TestInitializer.Init();

        var info = SiteInfo.From(global::PhoenixAdult.Helpers.Utils.Database.SiteList, new SiteKey(int.MaxValue, int.MaxValue));

        Assert.Equal(string.Empty, info.Name);
        Assert.Equal(string.Empty, info.BaseUrl);
        Assert.Equal(string.Empty, info.SearchUrl);
    }

    [Fact]
    public void SiteInfo_EverySite_MatchesLegacyAccessors()
    {
        TestInitializer.Init();
        var sites = global::PhoenixAdult.Helpers.Utils.Database.SiteList.Sites;
        var mismatches = new List<string>();

        foreach (var group in sites)
        {
            foreach (var site in group.Value.Keys)
            {
                var actual = SiteInfo.From(global::PhoenixAdult.Helpers.Utils.Database.SiteList, SiteKey.FromLegacy(new[] { group.Key, site }));
                var expected = LegacyView(sites, group.Key, site);

                if (expected.Name != actual.Name) { mismatches.Add($"{group.Key}:{site} name '{expected.Name}' != '{actual.Name}'"); }
                if (expected.BaseUrl != actual.BaseUrl) { mismatches.Add($"{group.Key}:{site} base '{expected.BaseUrl}' != '{actual.BaseUrl}'"); }
                if (expected.SearchUrl != actual.SearchUrl) { mismatches.Add($"{group.Key}:{site} search '{expected.SearchUrl}' != '{actual.SearchUrl}'"); }
            }
        }

        Assert.Empty(mismatches);
    }

    /// <summary>
    /// The pre-refactor Helper logic, kept verbatim as the oracle: row value when non-empty,
    /// otherwise the first non-empty value in the group; a relative search URL is prefixed with the base URL.
    /// </summary>
    private static (string Name, string BaseUrl, string SearchUrl) LegacyView(
        Dictionary<int, Dictionary<int, string[]>> sites, int groupId, int siteId)
    {
        var group = sites[groupId];
        var row = group[siteId];

        var name = row.ElementAtOrDefault(0);
        if (string.IsNullOrEmpty(name))
        {
            name = group.First().Value[0];
        }

        var baseUrl = row.ElementAtOrDefault(1);
        if (string.IsNullOrEmpty(baseUrl))
        {
            baseUrl = group.FirstOrDefault(o => o.Value.ElementAtOrDefault(1) != null).Value?.ElementAtOrDefault(1) ?? string.Empty;
        }

        var searchUrl = row.ElementAtOrDefault(2);
        if (string.IsNullOrEmpty(searchUrl))
        {
            searchUrl = group.FirstOrDefault(o => !string.IsNullOrEmpty(o.Value.ElementAtOrDefault(2))).Value?.ElementAtOrDefault(2) ?? string.Empty;
        }

        if (!string.IsNullOrEmpty(searchUrl) && !searchUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            searchUrl = baseUrl + searchUrl;
        }

        return (name, baseUrl, searchUrl);
    }

    [Fact]
    public void SiteInfo_RowWithEmptyField_FallsBackToGroupValue()
    {
        TestInitializer.Init();
        var siteList = global::PhoenixAdult.Helpers.Utils.Database.SiteList;
        var group = siteList.Sites.First(g => g.Value.Count > 1 && string.IsNullOrEmpty(g.Value.ElementAt(1).Value.ElementAtOrDefault(1)));
        var siteNum = new[] { group.Key, group.Value.ElementAt(1).Key };

        var info = SiteInfo.From(siteList, SiteKey.FromLegacy(siteNum));

        Assert.False(string.IsNullOrEmpty(info.BaseUrl));
        if (!string.IsNullOrEmpty(info.SearchUrl))
        {
            Assert.StartsWith("http", info.SearchUrl, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void SiteInfo_KnownSite_MatchesLegacyAccessors()
    {
        TestInitializer.Init();
        var siteNum = new[] { 48, 0 };

        var info = SiteInfo.From(global::PhoenixAdult.Helpers.Utils.Database.SiteList, SiteKey.FromLegacy(siteNum));

        Assert.Equal(Helper.GetSearchSiteName(siteNum), info.Name);
        Assert.Equal(Helper.GetSearchBaseURL(siteNum), info.BaseUrl);
        Assert.Equal(Helper.GetSearchSearchURL(siteNum), info.SearchUrl);
    }

    /// <summary>
    /// The lookup used to scan every site and rebuild a Regex per name (~56万 次比较).
    /// The index makes it constant-ish; this guards against a regression back to the scan.
    /// </summary>
    [Fact]
    public void GetSiteFromTitle_RepeatedLookups_StayFast()
    {
        TestInitializer.Init();
        Helper.GetSiteFromTitle("warm-up");
        var title = "JavDB ABC-123";

        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            Helper.GetSiteFromTitle(title);
        }

        stopwatch.Stop();
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"1000 次站点匹配用了 {stopwatch.ElapsedMilliseconds} ms");
    }
}
