using MuteSnip.Context;
using Xunit;

namespace MuteSnip.Tests;

public class QaContextCollectorTests
{
    [Theory]
    [InlineData("Windows 10 Pro", "23H2", "22631", 4460, "Windows 11 Pro 23H2 (Build 22631.4460)")]
    [InlineData("Windows 10 Pro", "22H2", "19045", 5000, "Windows 10 Pro 22H2 (Build 19045.5000)")]
    [InlineData("Windows 11 Enterprise", "24H2", "26100", null, "Windows 11 Enterprise 24H2 (Build 26100)")]
    public void FormatOsVersion_NormalizesWindows11BuildNumbers(
        string productName,
        string displayVersion,
        string buildNumber,
        int? ubr,
        string expected)
    {
        string result = QaContextCollector.FormatOsVersion(productName, displayVersion, buildNumber, ubr);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://example.com/checkout?step=2", "https://example.com/checkout?step=2")]
    [InlineData("github.com/user/repo", "https://github.com/user/repo")]
    [InlineData("localhost:5173/dashboard", "http://localhost:5173/dashboard")]
    [InlineData("127.0.0.1:8080/api", "http://127.0.0.1:8080/api")]
    [InlineData("C:/Projects/demo/sandbox.html?page=2&token=abc", "file:///C:/Projects/demo/sandbox.html?page=2&token=abc")]
    [InlineData(@"C:\Users\me\page.html", "file:///C:/Users/me/page.html")]
    [InlineData("file:///C:/Projects/demo/index.html", "file:///C:/Projects/demo/index.html")]
    [InlineData("not a url with spaces", null)]
    [InlineData("", null)]
    public void NormalizeBrowserUrl_HandlesRawAddressBarValues(string raw, string? expected)
    {
        string? result = QaContextCollector.NormalizeBrowserUrl(raw);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("131.0.6778.86+abc123", "131.0.6778.86")]
    [InlineData("1.95.0 (user setup)", "1.95.0")]
    [InlineData("   ", null)]
    public void NormalizeAppVersion_StripsBuildMetadata(string raw, string? expected)
    {
        string? result = QaContextCollector.NormalizeAppVersion(raw);
        Assert.Equal(expected, result);
    }
}
