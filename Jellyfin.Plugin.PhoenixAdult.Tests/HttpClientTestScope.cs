using System.Net.Http;
using System.Reflection;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Replaces the process-wide HTTP client for an offline test and restores it afterwards.
/// Tests using this scope must belong to <see cref="HttpSafetyTestCollection"/>.
/// </summary>
internal sealed class HttpClientTestScope : IDisposable
{
    private static readonly PropertyInfo HttpProperty = typeof(HTTP).GetProperty("Http", BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("HTTP.Http was not found.");

    private readonly HttpClient original;
    private readonly HttpClient replacement;

    public HttpClientTestScope(HttpMessageHandler handler)
    {
        TestInitializer.Init();
        _ = HTTP.ProxyInternal;
        original = (HttpClient)HttpProperty.GetValue(null)!;
        replacement = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(5),
        };
        HttpProperty.SetValue(null, replacement);
    }

    public void Dispose()
    {
        HttpProperty.SetValue(null, original);
        replacement.Dispose();
    }
}
