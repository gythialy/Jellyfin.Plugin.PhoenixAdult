using System;
using MediaBrowser.Model.Providers;
using PhoenixAdult.Providers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Site / title / date resolution, the pure part of MovieProvider.
/// </summary>
public class TitleResolverTests
{
    [Fact]
    public void Resolve_EmptyName_ReturnsNoSite()
    {
        TestInitializer.Init();

        var resolved = TitleResolver.Resolve(string.Empty, null, null, useFilePath: false, defaultSiteName: string.Empty);

        Assert.Null(resolved.SiteNum);
        Assert.Null(resolved.SearchTitle);
    }

    [Fact]
    public void Resolve_KnownSiteName_MatchesAndClearsTitle()
    {
        TestInitializer.Init();

        var resolved = TitleResolver.Resolve("JavDB ABC-123", null, null, useFilePath: false, defaultSiteName: string.Empty);

        Assert.NotNull(resolved.SiteNum);
        Assert.NotNull(resolved.SiteName);
        Assert.False(string.IsNullOrEmpty(resolved.SearchTitle));
        Assert.DoesNotContain(resolved.SiteName, resolved.SearchTitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_UnknownName_UsesDefaultSiteName()
    {
        TestInitializer.Init();
        var defaultSite = global::PhoenixAdult.Helpers.Helper.GetSearchSiteName(new[] { 48, 0 });

        var resolved = TitleResolver.Resolve("qqzzxx something", null, null, useFilePath: false, defaultSiteName: defaultSite);

        Assert.NotNull(resolved.SiteNum);
        Assert.Equal(48, resolved.SiteNum![0]);
    }

    [Fact]
    public void Resolve_NameIsOnlyTheSiteName_HasNoSearchTitle()
    {
        TestInitializer.Init();

        // "JavDB" alone clears to an empty title; the old code stopped there instead of searching.
        var resolved = TitleResolver.Resolve("JavDB", null, null, useFilePath: false, defaultSiteName: string.Empty);

        Assert.Null(resolved.SearchTitle);
    }

    [Fact]
    public void Resolve_FallbackSite_IsNotExplicit()
    {
        TestInitializer.Init();
        var defaultSite = global::PhoenixAdult.Helpers.Helper.GetSearchSiteName(new[] { 48, 0 });

        var resolved = TitleResolver.Resolve("qqzzxx something", null, null, useFilePath: false, defaultSiteName: defaultSite);

        // The site came from the default, so a code search must still query every source.
        Assert.NotNull(resolved.SiteNum);
        Assert.False(resolved.ExplicitSite);
    }

    [Fact]
    public void Resolve_SiteFromTitle_IsExplicit()
    {
        TestInitializer.Init();

        var resolved = TitleResolver.Resolve("JavDB ABC-123", null, null, useFilePath: false, defaultSiteName: string.Empty);

        Assert.NotNull(resolved.SiteNum);
        Assert.True(resolved.ExplicitSite);
    }

    [Fact]
    public void Resolve_PremiereDate_UsedWhenTitleHasNoDate()
    {
        TestInitializer.Init();
        var premiere = new DateTime(2020, 5, 6);

        var resolved = TitleResolver.Resolve("JavDB ABC-123", null, premiere, useFilePath: false, defaultSiteName: string.Empty);

        Assert.Equal(premiere, resolved.SearchDate);
    }

    [Fact]
    public void Resolve_DateInTitle_WinsOverPremiereDate()
    {
        TestInitializer.Init();
        var premiere = new DateTime(2020, 5, 6);

        var resolved = TitleResolver.Resolve("JavDB ABC-123 2021 03 04", null, premiere, useFilePath: false, defaultSiteName: string.Empty);

        Assert.Equal(new DateTime(2021, 3, 4), resolved.SearchDate);
    }

    [Fact]
    public void FallbackTitle_DropsTheSiteName()
    {
        TestInitializer.Init();
        var resolved = TitleResolver.Resolve("JavDB ABC-123", null, null, useFilePath: false, defaultSiteName: string.Empty);

        // The fallback source is ThePornDB, so a site prefix would only narrow its search.
        var bare = global::PhoenixAdult.Helpers.Helper.GetClearTitle(resolved.SearchTitle!, resolved.SiteName!);

        Assert.DoesNotContain(resolved.SiteName!, bare, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrEmpty(bare));
    }

    [Fact]
    public void Format_Invariant()
    {
        Assert.Equal("2021-03-04", TitleResolver.Format(new DateTime(2021, 3, 4)));
        Assert.Equal(string.Empty, TitleResolver.Format(null));
    }
}
