using Xunit;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// HTTP tests replace process-wide clients and configuration, so they must not overlap other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HttpSafetyTestCollection
{
    public const string Name = "HTTP safety state";
}
