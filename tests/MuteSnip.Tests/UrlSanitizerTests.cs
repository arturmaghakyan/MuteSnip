using MuteSnip.Privacy;

namespace MuteSnip.Tests;

public class UrlSanitizerTests
{
    [Fact]
    public void Sanitize_RedactsSensitiveQueryParamsAndPreservesSafeParams()
    {
        string url = "https://app.example.com/orders?page=2&token=abc123&api_key=sk-test-999&sort=asc&email=qa%40example.com";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal(
            "https://app.example.com/orders?page=2&token=[REDACTED]&api_key=[REDACTED]&sort=asc&email=[REDACTED]",
            result);
    }

    [Fact]
    public void Sanitize_FileUrlFromSandboxPage_RedactsSecretsAndKeepsSafeParams()
    {
        string url = "file:///C:/Projects/demo/sandbox.html?page=2&token=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abc123456789&api_key=sk-test-987654321&email=qa.lead%40example.org&tab=orders#access_token=oauth_live_secret_999&view=details";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal(
            "file:///C:/Projects/demo/sandbox.html?page=2&token=[REDACTED]&api_key=[REDACTED]&email=[REDACTED]&tab=orders#access_token=[REDACTED]&view=details",
            result);
    }

    [Fact]
    public void Sanitize_RedactsUserInfoAndOAuthFragmentTokens()
    {
        string url = "https://admin:supersecret@staging.example.com:8443/callback#access_token=xyz987&token_type=bearer&tab=overview";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal(
            "https://[REDACTED]@staging.example.com:8443/callback#access_token=[REDACTED]&token_type=[REDACTED]&tab=overview",
            result);
    }

    [Fact]
    public void Sanitize_RedactsJwtAndEmailInPathOrArbitraryParam()
    {
        string url = "https://app.example.com/users/qa@example.com/verify/eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abc123456789?ref=ghp_1234567890abcdef";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal(
            "https://app.example.com/users/[REDACTED]/verify/[REDACTED]?ref=[REDACTED]",
            result);
    }

    [Fact]
    public void Sanitize_HandlesSchemeLessBrowserAddressBarUrls()
    {
        string url = "app.example.com/login?code=998877&lang=en";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal("app.example.com/login?code=[REDACTED]&lang=en", result);
    }

    [Fact]
    public void Sanitize_LeavesCleanUrlUntouched()
    {
        string url = "https://shop.example.com/catalog/items?tab=overview";

        string? result = UrlSanitizer.Sanitize(url);

        Assert.Equal(url, result);
    }
}
