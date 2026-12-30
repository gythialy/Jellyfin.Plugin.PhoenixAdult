using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline tests for the code to site routes in data/IdRoutes.json:
/// structure, regexes and site references.
/// </summary>
public class IdRoutesDataTests
{
    private static readonly string DataDir = TestPaths.DataDir;

    private static readonly string RoutesPath = Path.Combine(DataDir, "IdRoutes.json");

    private static readonly string SiteListPath = Path.Combine(DataDir, "SiteList.json");

    private static JsonDocument LoadRoutes()
    {
        Assert.True(File.Exists(RoutesPath), $"IdRoutes.json 不存在: {RoutesPath}");
        using var stream = File.OpenRead(RoutesPath);
        return JsonDocument.Parse(stream);
    }

    [Fact]
    public void IdRoutes_JsonStructureIsComplete()
    {
        using var doc = LoadRoutes();
        Assert.True(doc.RootElement.TryGetProperty("Routes", out var routes), "缺少 Routes 节点");
        Assert.True(routes.GetArrayLength() > 0, "Routes 为空");

        foreach (var route in routes.EnumerateArray())
        {
            Assert.True(route.TryGetProperty("Id", out var id) && !string.IsNullOrWhiteSpace(id.GetString()), "路由缺少 Id");
            Assert.True(route.TryGetProperty("Sites", out var sites), $"路由 {id} 缺少 Sites");
            Assert.True(sites.GetArrayLength() > 0, $"路由 {id} 的 Sites 为空");
        }
    }

    [Fact]
    public void IdRoutes_RouteIdsAreUnique()
    {
        using var doc = LoadRoutes();
        var ids = doc.RootElement.GetProperty("Routes").EnumerateArray()
            .Select(o => o.GetProperty("Id").GetString())
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void IdRoutes_SiteReferencesExistInSiteList()
    {
        using var routesDoc = LoadRoutes();
        using var siteDoc = JsonDocument.Parse(File.ReadAllText(SiteListPath));
        var sites = siteDoc.RootElement.GetProperty("Sites");

        foreach (var route in routesDoc.RootElement.GetProperty("Routes").EnumerateArray())
        {
            var routeId = route.GetProperty("Id").GetString();
            foreach (var site in route.GetProperty("Sites").EnumerateArray())
            {
                Assert.Equal(2, site.GetArrayLength());
                var group = site[0].GetInt32().ToString();
                var siteIndex = site[1].GetInt32().ToString();

                Assert.True(sites.TryGetProperty(group, out var groupSites), $"路由 {routeId} 引用了不存在的组 {group}");
                Assert.True(groupSites.TryGetProperty(siteIndex, out _), $"路由 {routeId} 引用了不存在的站点 {group}:{siteIndex}");
            }
        }
    }

    [Fact]
    public void IdRoutes_LabelRegexesCompile()
    {
        using var doc = LoadRoutes();
        foreach (var route in doc.RootElement.GetProperty("Routes").EnumerateArray())
        {
            var routeId = route.GetProperty("Id").GetString();
            var pattern = route.TryGetProperty("LabelRegex", out var rx) ? rx.GetString() : null;
            if (string.IsNullOrEmpty(pattern))
            {
                continue;
            }

            var ex = Record.Exception(() => new Regex(pattern, RegexOptions.IgnoreCase));
            Assert.True(ex == null, $"路由 {routeId} 的正则无效: {pattern} ({ex?.Message})");
        }
    }

    [Fact]
    public void IdRoutes_LabelListsAreValidAndUnique()
    {
        using var doc = LoadRoutes();
        foreach (var route in doc.RootElement.GetProperty("Routes").EnumerateArray())
        {
            if (!route.TryGetProperty("Labels", out var labels))
            {
                continue;
            }

            var routeId = route.GetProperty("Id").GetString();
            var values = labels.EnumerateArray().Select(o => o.GetString() ?? string.Empty).ToList();

            Assert.Equal(values.Count, values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (var label in values)
            {
                Assert.Matches("^[a-z0-9]+$", label);
            }
        }
    }

    [Fact]
    public void IdRoutes_MadouRouteCoversManyLabels()
    {
        using var doc = LoadRoutes();
        var madou = doc.RootElement.GetProperty("Routes").EnumerateArray()
            .First(o => o.GetProperty("Id").GetString() == "madou");

        var labels = madou.GetProperty("Labels").EnumerateArray().Select(o => o.GetString()).ToList();

        // Real labels go far beyond MD*/MTVQ*; scripts/harvest-madou-labels.sh collects them.
        Assert.True(labels.Count >= 200, $"madou 路由的厂牌名单过少（{labels.Count}）");
        Assert.Contains("mdx", labels);
        Assert.Contains("mdsr", labels);
        Assert.Contains("mtvq", labels);
    }

    [Fact]
    public void IdRoutes_DateStyleRoutesCoverCaribbeancomAndPondo()
    {
        using var doc = LoadRoutes();
        var routes = doc.RootElement.GetProperty("Routes").EnumerateArray().ToList();

        var caribbean = routes.Single(o => o.GetProperty("Id").GetString() == "caribbean");
        Assert.Matches(caribbean.GetProperty("LabelRegex").GetString()!, "062015");
        Assert.Contains(caribbean.GetProperty("Sites").EnumerateArray(), o => o[0].GetInt32() == 39 && o[1].GetInt32() == 0);

        var pondo = routes.Single(o => o.GetProperty("Id").GetString() == "pondo");
        Assert.Matches(pondo.GetProperty("LabelRegex").GetString()!, "102722_001");
        Assert.Contains(pondo.GetProperty("Sites").EnumerateArray(), o => o[0].GetInt32() == 236 && o[1].GetInt32() == 1);
    }

    [Fact]
    public void IdRoutes_LastRouteIsFallback()
    {
        using var doc = LoadRoutes();
        var routes = doc.RootElement.GetProperty("Routes").EnumerateArray().ToList();
        var last = routes[^1];

        var prefix = last.TryGetProperty("IdPrefix", out var p) ? p.GetString() : null;
        var pattern = last.TryGetProperty("LabelRegex", out var r) ? r.GetString() : null;

        Assert.True(string.IsNullOrEmpty(prefix) && string.IsNullOrEmpty(pattern), "最后一条路由必须是兜底（Prefix 与 LabelRegex 都为空）");
    }
}
