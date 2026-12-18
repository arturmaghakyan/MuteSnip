using System.Drawing;
using System.Drawing.Imaging;
using MuteSnip.Context;
using MuteSnip.Export;
using Xunit;

namespace MuteSnip.Tests;

public class ContextExportTests
{
    private static QaContext CreateSampleContext() => new(
        Timestamp: new DateTime(2026, 12, 9, 13, 45, 10),
        OsVersion: "Windows 11 Pro 23H2 (Build 22631.4460)",
        ProcessName: "chrome",
        AppDisplayName: "Chrome",
        AppVersion: "131.0.6778.86",
        WindowTitle: "Checkout - Demo Store",
        BrowserUrl: "https://shop.example.com/checkout",
        ScreenWidth: 1920,
        ScreenHeight: 1080,
        DpiPercent: 125,
        SelectionWidth: 800,
        SelectionHeight: 450);

    [Fact]
    public void FormatMarkdown_ContainsAllEnvironmentFields()
    {
        var context = CreateSampleContext();
        string md = ContextFormatter.FormatMarkdown(context, "MuteSnip_2026-12-09_13-45-10.png");

        Assert.Contains("### Environment", md);
        Assert.Contains("- **Timestamp:** 2026-12-09 13:45:10", md);
        Assert.Contains("- **OS:** Windows 11 Pro 23H2 (Build 22631.4460)", md);
        Assert.Contains("- **App:** Chrome 131.0.6778.86", md);
        Assert.Contains("- **Window:** Checkout - Demo Store", md);
        Assert.Contains("- **URL:** https://shop.example.com/checkout", md);
        Assert.Contains("- **Screen:** 1920x1080 @ 125%", md);
        Assert.Contains("- **Capture:** 800x450 px", md);
        Assert.Contains("- **Screenshot:** `MuteSnip_2026-12-09_13-45-10.png`", md);
    }

    [Fact]
    public void FormatFooterLines_UsesUrlWhenAvailableAndFallsBackToWindowTitle()
    {
        var withUrl = CreateSampleContext();
        var (primary1, secondary1) = ContextFormatter.FormatFooterLines(withUrl);

        Assert.Contains("800x450 px", primary1);
        Assert.Contains("1920x1080 @ 125%", primary1);
        Assert.Equal("Chrome 131.0.6778.86  |  https://shop.example.com/checkout", secondary1);

        var withoutUrl = withUrl with { BrowserUrl = null };
        var (_, secondary2) = ContextFormatter.FormatFooterLines(withoutUrl);
        Assert.Equal("Chrome 131.0.6778.86  |  Checkout - Demo Store", secondary2);
    }

    [Fact]
    public void AppendFooter_IncreasesHeightAndPreservesSourceBitmap()
    {
        using var source = new Bitmap(320, 180, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var context = CreateSampleContext().WithSelectionSize(320, 180);
        using var withFooter = ContextFooterRenderer.AppendFooter(source, context);

        Assert.Equal(source.Width, withFooter.Width);
        Assert.True(withFooter.Height > source.Height);
        // Top source pixel stays untouched
        Assert.Equal(Color.White.ToArgb(), withFooter.GetPixel(10, 10).ToArgb());
        // Bottom footer background is dark slate (#0F172A)
        Assert.Equal(Color.FromArgb(15, 23, 42).ToArgb(), withFooter.GetPixel(2, withFooter.Height - 2).ToArgb());
    }
}
