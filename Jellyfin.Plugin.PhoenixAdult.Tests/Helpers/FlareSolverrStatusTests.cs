using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

/// <summary>
/// Solution-status acceptance of the FlareSolverr client: TRAWL (a FlareSolverr-compatible server)
/// answers a repeated GET with 304 while still filling the response body, so 304 has to count as
/// success alongside 2xx.
/// </summary>
public class FlareSolverrStatusTests
{
    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(204)]
    [InlineData(299)]
    [InlineData(304)]
    public void IsSuccessStatus_Accepts2xxAnd304(int status)
    {
        Assert.True(FlareSolverr.IsSuccessStatus(status));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(199)]
    [InlineData(300)]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public void IsSuccessStatus_RejectsEverythingElse(int status)
    {
        Assert.False(FlareSolverr.IsSuccessStatus(status));
    }
}
