using System.Net.Http;
using System.Net.Http.Headers;
using PhoenixAdult.Helpers.Utils;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.Helpers;

[Collection(HttpSafetyTestCollection.Name)]
public class LogRedactionTests
{
    [Fact]
    public void SanitizeHeaders_RedactsCredentialsAndSensitiveQueryValues()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com/cover?token=query-secret");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "authorization-secret");
        request.Headers.TryAddWithoutValidation("Cookie", "session=cookie-secret");
        request.Headers.TryAddWithoutValidation("X-Api-Key", "api-key-secret");
        request.Headers.TryAddWithoutValidation("Referer", "https://example.com/?password=referer-secret");
        request.Headers.TryAddWithoutValidation("User-Agent", "test-agent");

        var sanitized = LogRedaction.SanitizeHeaders(request);

        Assert.DoesNotContain("authorization-secret", sanitized);
        Assert.DoesNotContain("cookie-secret", sanitized);
        Assert.DoesNotContain("api-key-secret", sanitized);
        Assert.DoesNotContain("query-secret", sanitized);
        Assert.DoesNotContain("referer-secret", sanitized);
        Assert.Contains("[redacted]", sanitized);
        Assert.Contains("test-agent", sanitized);
    }

    [Fact]
    public void SanitizeUrl_RemovesUserInfoQueryAndFragment()
    {
        var sanitized = LogRedaction.SanitizeUrl("https://user:password@example.com:8443/cover.jpg?token=secret#fragment");

        Assert.Equal("https://example.com:8443/cover.jpg", sanitized);
    }

    [Fact]
    public void SanitizeBody_NeverLogsRawPostBody()
    {
        using var content = new StringContent("{\"username\":\"user\",\"password\":\"body-secret\"}");

        var sanitized = LogRedaction.SanitizeBody(content);

        Assert.Equal("[redacted]", sanitized);
    }

    [Fact]
    public void SanitizeException_RemovesUrlSecretsAndConfiguredCredentials()
    {
        TestInitializer.Init();
        var previousToken = global::PhoenixAdult.Plugin.Instance.Configuration.MetadataAPIToken;
        global::PhoenixAdult.Plugin.Instance.Configuration.MetadataAPIToken = "configured-token-secret";
        try
        {
            var exception = new HttpRequestException("https://user:password@example.com/path?token=url-secret configured-token-secret");

            var sanitized = LogRedaction.SanitizeException(exception);

            Assert.DoesNotContain("user:password", sanitized);
            Assert.DoesNotContain("url-secret", sanitized);
            Assert.DoesNotContain("configured-token-secret", sanitized);
            Assert.Contains("example.com/path", sanitized);
        }
        finally
        {
            global::PhoenixAdult.Plugin.Instance.Configuration.MetadataAPIToken = previousToken;
        }
    }

}
