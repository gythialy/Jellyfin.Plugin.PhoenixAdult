using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using PhoenixAdult.Providers;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Sources with no cast (for example a JavDB page whose 演員 row is N/A) must not wipe the
/// stored actors: Jellyfin clears them for an empty people list, so the result reports null.
/// </summary>
public class MovieProviderCastTests
{
    [Fact]
    public void EmptyPeopleBecomesNull()
    {
        var result = new MetadataResult<Movie>
        {
            HasMetadata = true,
            Item = new Movie(),
            People = new List<PersonInfo>(),
        };

        MovieProvider.KeepStoredCastWhenSourceListsNone(result);

        Assert.Null(result.People);
    }

    [Fact]
    public void ExistingPeopleAreKept()
    {
        var people = new List<PersonInfo> { new PersonInfo { Name = "アリス" } };
        var result = new MetadataResult<Movie>
        {
            HasMetadata = true,
            Item = new Movie(),
            People = people,
        };

        MovieProvider.KeepStoredCastWhenSourceListsNone(result);

        var kept = Assert.Single(result.People);
        Assert.Equal("アリス", kept.Name);
    }

    [Fact]
    public void NullPeopleStaysNull()
    {
        var result = new MetadataResult<Movie> { HasMetadata = true, Item = new Movie(), People = null };

        MovieProvider.KeepStoredCastWhenSourceListsNone(result);

        Assert.Null(result.People);
    }
}
