using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Providers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Ordering and normalisation rules applied to raw search results.
/// </summary>
public class SearchResultMapperTests
{
    private const string Provider = "PhoenixAdult";

    [Fact]
    public void Normalize_PrefixesProviderIdAndFillsDateYear()
    {
        var date = new DateTime(2022, 7, 8);
        var results = new List<RemoteSearchResult>
        {
            new() { Name = " a ", ProviderIds = { { Provider, "id1" } } },
            new() { Name = "b", ProviderIds = { { Provider, "id2" } }, PremiereDate = new DateTime(2019, 1, 2) },
        };

        SearchResultMapper.Normalize(results, Provider, new[] { 48, 3 }, date);

        Assert.Equal("48#3#id1", results[0].ProviderIds[Provider]);
        Assert.Equal("a", results[0].Name);
        Assert.Equal(date, results[0].PremiereDate);
        Assert.Equal(2022, results[0].ProductionYear);
        Assert.Equal(2019, results[1].ProductionYear);
    }

    [Fact]
    public void Order_IndexNumberFirst()
    {
        var results = new List<RemoteSearchResult>
        {
            new() { Name = "no index" },
            new() { Name = "two", IndexNumber = 2 },
            new() { Name = "one", IndexNumber = 1 },
        };

        var ordered = SearchResultMapper.Order(results, "title", null);

        Assert.Equal(new[] { "two", "one", "no index" }, ordered.Select(o => o.Name));
    }

    [Fact]
    public void Order_ByDateDistanceWhenEveryResultHasADate()
    {
        var searchDate = new DateTime(2020, 1, 1);
        var results = new List<RemoteSearchResult>
        {
            new() { Name = "far", PremiereDate = new DateTime(2021, 1, 1) },
            new() { Name = "near", PremiereDate = new DateTime(2020, 1, 5) },
        };

        var ordered = SearchResultMapper.Order(results, "title", searchDate);

        Assert.Equal(new[] { "near", "far" }, ordered.Select(o => o.Name));
    }

    [Fact]
    public void Order_MissingDateFallsBackToTitleSimilarity()
    {
        var results = new List<RemoteSearchResult>
        {
            new() { Name = "unrelated words" },
            new() { Name = "JavDB ABC-123" },
        };

        var ordered = SearchResultMapper.Order(results, "JavDB ABC-123", new DateTime(2020, 1, 1));

        Assert.Equal("JavDB ABC-123", ordered[0].Name);
    }

    [Fact]
    public void Order_EmptyInput()
    {
        Assert.Empty(SearchResultMapper.Order(Array.Empty<RemoteSearchResult>(), "title", null));
    }
}
