using System.Reflection;
using Newtonsoft.Json;
using PhoenixAdult;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

[Collection(HttpSafetyTestCollection.Name)]
public class AnalyticsRedactionTests
{
    [Fact]
    public async Task Send_RedactsConfigurationRequestAndExceptionWithoutMutatingConfiguration()
    {
        TestInitializer.Init();
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousDisableAnalytics = configuration.DisableAnalytics;
        var previousEnableDebug = configuration.EnableDebug;
        const string proxyPassword = "proxy-password-secret";
        const string javDbCookie = "javdb-cookie-secret";
        const string metadataToken = "metadata-token-secret";
        const string tokenStorage = "token-storage-secret";
        configuration.DisableAnalytics = true;
        configuration.EnableDebug = false;
        configuration.ProxyPassword = proxyPassword;
        configuration.JavDBCookie = javDbCookie;
        configuration.MetadataAPIToken = metadataToken;
        configuration.TokenStorage = tokenStorage;
        try
        {
            await Analytics.Send(new AnalyticsExeption
            {
                Request = "https://user:password@example.com/path?token=url-secret",
                Exception = new InvalidOperationException($"request failed with {metadataToken}"),
            }, CancellationToken.None);

            var property = typeof(Analytics).GetProperty("AnalyticsData", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(property);
            var json = JsonConvert.SerializeObject(property.GetValue(null));

            Assert.DoesNotContain(proxyPassword, json);
            Assert.DoesNotContain(javDbCookie, json);
            Assert.DoesNotContain(metadataToken, json);
            Assert.DoesNotContain(tokenStorage, json);
            Assert.DoesNotContain("url-secret", json);
            Assert.DoesNotContain("user:password", json);
            Assert.Equal(proxyPassword, configuration.ProxyPassword);
            Assert.Equal(javDbCookie, configuration.JavDBCookie);
            Assert.Equal(metadataToken, configuration.MetadataAPIToken);
            Assert.Equal(tokenStorage, configuration.TokenStorage);
        }
        finally
        {
            configuration.DisableAnalytics = previousDisableAnalytics;
            configuration.EnableDebug = previousEnableDebug;
            configuration.ProxyPassword = string.Empty;
            configuration.JavDBCookie = string.Empty;
            configuration.MetadataAPIToken = string.Empty;
            configuration.TokenStorage = string.Empty;
        }
    }

    [Fact]
    public async Task Send_AcceptsReportWithoutException()
    {
        TestInitializer.Init();
        var configuration = global::PhoenixAdult.Plugin.Instance.Configuration;
        var previousDisableAnalytics = configuration.DisableAnalytics;
        var previousEnableDebug = configuration.EnableDebug;
        configuration.DisableAnalytics = true;
        configuration.EnableDebug = false;
        try
        {
            await Analytics.Send(new AnalyticsExeption
            {
                Request = "https://example.com/image.jpg",
            }, CancellationToken.None);

            var property = typeof(Analytics).GetProperty("AnalyticsData", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(property);
            var json = JsonConvert.SerializeObject(property.GetValue(null));

            Assert.Contains("example.com/image.jpg", json);
        }
        finally
        {
            configuration.DisableAnalytics = previousDisableAnalytics;
            configuration.EnableDebug = previousEnableDebug;
        }
    }
}
