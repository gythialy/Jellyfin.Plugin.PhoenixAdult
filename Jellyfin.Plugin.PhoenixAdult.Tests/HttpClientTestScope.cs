using System.Net.Http;
using System.Reflection;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Replaces the process-wide HTTP client for an offline test and restores it afterwards.
/// It also installs the handler as HTTP.Interceptor, so clients that build their own
/// (captcha, FlareSolverr, search fallbacks) see the same recorded responses instead of the network.
/// Tests using this scope must belong to <see cref="HttpSafetyTestCollection"/>.
/// </summary>
internal sealed class HttpClientTestScope : IDisposable
{
    private static readonly PropertyInfo InterceptorProperty =
        typeof(HTTP).GetProperty("Interceptor", BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("HTTP.Interceptor was not found.");

    private readonly HttpClient original;
    private readonly HttpClient replacement;
    private readonly HttpMessageHandler originalInterceptor;

    public HttpClientTestScope(HttpMessageHandler handler)
    {
        TestInitializer.Init();
        _ = HTTP.ProxyInternal;

        original = HTTP.Client;
        originalInterceptor = (HttpMessageHandler)InterceptorProperty.GetValue(null);
        replacement = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(5),
        };
        HTTP.Client = replacement;
        InterceptorProperty.SetValue(null, handler);
    }

    public void Dispose()
    {
        InterceptorProperty.SetValue(null, originalInterceptor);
        HTTP.Client = original;
        replacement.Dispose();
    }
}
