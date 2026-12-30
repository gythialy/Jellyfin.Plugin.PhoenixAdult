using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline tests for actress name normalisation from data/Actors.json:
/// CJK to romaji, reversed order, unknown names unchanged.
/// </summary>
public class ActorResolveTests
{
    public ActorResolveTests()
    {
        TestInitializer.Init();
    }

    [Theory]
    [InlineData("百多えみり", "Emiri Momota")]
    [InlineData("加藤えま", "Ema Kato")]
    [InlineData("Kato Ema", "Ema Kato")]
    [InlineData("Emiri Mizusawa", "Sumire Mizukawa")]
    [InlineData("水川スミレ", "Sumire Mizukawa")]
    [InlineData("Abby Rains", "Abbey Rain")]
    [InlineData("Emiri Momota", "Emiri Momota")]
    public void Resolve_MapsAliasesToCanonical(string input, string expected)
    {
        Assert.Equal(expected, Actors.Resolve(input));
    }

    [Theory]
    [InlineData("Kato Ema", "Ema Kato")]
    [InlineData("加藤えま", "Ema Kato")]
    [InlineData("Unknown Person", "Unknown Person")]
    [InlineData("Single", "Single")]
    public void ResolveWithJapaneseStyle_HandlesWordOrder(string input, string expected)
    {
        Assert.Equal(expected, Actors.ResolveWithJapaneseStyle(input));
    }

    [Fact]
    public void Resolve_EmptyInput_ReturnsInput()
    {
        Assert.Equal(string.Empty, Actors.Resolve(string.Empty));
    }

    [Fact]
    public void Resolve_AppliesTheActorSubstitutionTableLast()
    {
        WithSubstitution(
            true,
            "Yui Hatano=波多野結衣\n\nEma Kato=加藤えま",
            () =>
            {
                Assert.Equal("波多野結衣", Actors.Resolve("Yui Hatano"));
                Assert.Equal("波多野結衣", Actors.Resolve("yui hatano"));

                // The table wins over the built-in database canonical name.
                Assert.Equal("加藤えま", Actors.Resolve("Kato Ema"));
            });
    }

    [Fact]
    public void Resolve_SkipsSubstitutionWhenDisabledOrEmpty()
    {
        WithSubstitution(
            false,
            "Yui Hatano=波多野結衣",
            () => Assert.Equal("Yui Hatano", Actors.Resolve("Yui Hatano")));

        WithSubstitution(
            true,
            string.Empty,
            () => Assert.Equal("Ema Kato", Actors.Resolve("Kato Ema")));
    }

    private static void WithSubstitution(bool enabled, string table, Action assertions)
    {
        var config = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousEnabled = config.EnableActorSubstitution;
        var previousTable = config.ActorRawSubstitutionTable;
        try
        {
            config.EnableActorSubstitution = enabled;
            config.ActorRawSubstitutionTable = table;
            assertions();
        }
        finally
        {
            config.EnableActorSubstitution = previousEnabled;
            config.ActorRawSubstitutionTable = previousTable;
        }
    }
}
