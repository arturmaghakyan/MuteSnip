using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using MuteSnip.Configuration;
using MuteSnip.Context;
using MuteSnip.Evidence;
using MuteSnip.Export;
using MuteSnip.Overlay;
using MuteSnip.Settings;

namespace MuteSnip.Tests;

public class ScreenshotExporterTests
{
    [Fact]
    public void FormatFileName_UsesDefaultNeutralMask()
    {
        var timestamp = new DateTime(2026, 12, 8, 15, 30, 45);

        string result = ScreenshotExporter.FormatFileName(timestamp);

        Assert.Equal("MuteSnip_2026-12-08_15-30-45.png", result);
    }

    [Fact]
    public void FormatFileName_SupportsCustomMaskAndSanitizesInvalidChars()
    {
        var timestamp = new DateTime(2026, 12, 8, 9, 5, 3);

        string result = ScreenshotExporter.FormatFileName(timestamp, "QA:{yyyy-MM-dd}_{HH-mm-ss}");

        Assert.Equal("QA_2026-12-08_09-05-03.png", result);
    }

    [Fact]
    public void FormatFileName_DoesNotDuplicatePngExtension()
    {
        var timestamp = new DateTime(2026, 12, 8, 9, 5, 3);

        string result = ScreenshotExporter.FormatFileName(timestamp, "shot_{HH-mm-ss}.png");

        Assert.Equal("shot_09-05-03.png", result);
    }

    [Fact]
    public void SetFileNameMask_UpdatesMaskAndFallsBackToDefaultWhenEmpty()
    {
        var exporter = new ScreenshotExporter(@"C:\Temp", "Custom_{yyyy-MM-dd}");

        exporter.SetFileNameMask("Bug_{HH-mm-ss}");
        Assert.Equal("Bug_{HH-mm-ss}", exporter.FileNameMask);

        exporter.SetFileNameMask("   ");
        Assert.Equal(ScreenshotExporter.DefaultMask, exporter.FileNameMask);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(800, 600, true)]
    [InlineData(2560, 1440, true)]
    [InlineData(2561, 1440, false)]
    [InlineData(2560, 1441, false)]
    [InlineData(3840, 2160, false)]
    [InlineData(0, 100, false)]
    [InlineData(100, 0, false)]
    public void CanUpscale2x_EnforcesSafeResolutionCap(int width, int height, bool expected)
    {
        Assert.Equal(expected, ScreenshotExporter.CanUpscale2x(width, height));
    }

    [Fact]
    public void PrepareForExport_ReturnsOriginalWhenUpscaleDisabled()
    {
        using var src = new Bitmap(40, 30, PixelFormat.Format32bppArgb);

        var result = ScreenshotExporter.PrepareForExport(src, upscale2x: false, out bool owns);

        Assert.False(owns);
        Assert.Same(src, result);
    }

    [Fact]
    public void PrepareForExport_Upscale2xDoublesSizeAndPreservesFlatColorAndAlpha()
    {
        using var src = new Bitmap(32, 24, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.FromArgb(200, 42, 128, 210));
        }

        var result = ScreenshotExporter.PrepareForExport(src, upscale2x: true, out bool owns);
        try
        {
            Assert.True(owns);
            Assert.Equal(64, result.Width);
            Assert.Equal(48, result.Height);

            var center = result.GetPixel(32, 24);
            Assert.Equal(200, center.A);
            Assert.InRange(center.R, 40, 44);
            Assert.InRange(center.G, 126, 130);
            Assert.InRange(center.B, 208, 212);
        }
        finally
        {
            if (owns)
            {
                result.Dispose();
            }
        }
    }

    [Fact]
    public void PrepareForExport_SkipsUpscaleWhenSourceExceedsCap()
    {
        using var src = new Bitmap(ScreenshotExporter.MaxUpscaleSourceWidth + 1, 10, PixelFormat.Format32bppArgb);

        var result = ScreenshotExporter.PrepareForExport(src, upscale2x: true, out bool owns);

        Assert.False(owns);
        Assert.Same(src, result);
    }

    [Fact]
    public void Save_WithUpscale2x_WritesDoubledBitmapToDisk()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "MuteSnip_UpscaleTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var exporter = new ScreenshotExporter(tempDir, "Shot_{HH-mm-ss}", ExportImageFormat.Png, 90, upscale2x: true);
            using var src = new Bitmap(50, 40, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(src))
            {
                g.Clear(Color.White);
                g.FillRectangle(Brushes.Black, 10, 10, 20, 20);
            }

            var exported = exporter.Save(src, new DateTime(2026, 12, 30, 12, 0, 0));

            Assert.Equal(100, exported.Width);
            Assert.Equal(80, exported.Height);
            Assert.True(File.Exists(exported.FilePath));

            using var saved = new Bitmap(exported.FilePath);
            Assert.Equal(100, saved.Width);
            Assert.Equal(80, saved.Height);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void EvidenceSession_AddStep_RespectsUpscale2x()
    {
        var session = new EvidenceSession();
        var ctx = new QaContext(
            Timestamp: new DateTime(2026, 12, 30, 12, 15, 0),
            OsVersion: "Windows 11",
            ProcessName: "demo",
            AppDisplayName: "Demo",
            AppVersion: "1.0",
            WindowTitle: "Demo",
            BrowserUrl: null,
            ScreenWidth: 1920,
            ScreenHeight: 1080,
            DpiPercent: 100,
            SelectionWidth: 60,
            SelectionHeight: 40);

        using var src = new Bitmap(60, 40, PixelFormat.Format32bppArgb);
        var step = session.AddStep(src, ctx, ExportImageFormat.Png, caption: "Small text", upscale2x: true);

        Assert.Equal(120, step.Width);
        Assert.Equal(80, step.Height);
    }

    [Fact]
    public void AppSettings_ExportUpscale2x_DefaultsFalseAndRoundTripsAndClones()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_upscale_{Guid.NewGuid():N}.json");
        try
        {
            var defaults = new AppSettings();
            Assert.False(defaults.ExportUpscale2x);

            defaults.ExportUpscale2x = true;
            defaults.Save(tempFile);

            var loaded = AppSettings.Load(tempFile);
            Assert.True(loaded.ExportUpscale2x);

            var cloned = SettingsWindow.CloneSettings(loaded);
            Assert.True(cloned.ExportUpscale2x);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void NormalizeOpenImagePaths_FiltersEmptyAndDeduplicatesCaseInsensitively()
    {
        var normalized = App.NormalizeOpenImagePaths(
        [
            "",
            "   ",
            @"C:\Projects\demo\step1.png",
            @"C:\PROJECTS\DEMO\STEP1.PNG",
            @"  C:\Projects\demo\step2.jpg  ",
            @"C:\Projects\demo\step3.png"
        ]);

        Assert.Equal(
            [
                @"C:\Projects\demo\step1.png",
                @"C:\Projects\demo\step2.jpg",
                @"C:\Projects\demo\step3.png"
            ],
            normalized);
    }

    [Theory]
    [InlineData(OverlayAction.Copy, 0, 3, true)]
    [InlineData(OverlayAction.Save, 0, 3, true)]
    [InlineData(OverlayAction.AddEvidenceStep, 1, 3, true)]
    [InlineData(OverlayAction.Copy, 2, 3, false)]
    [InlineData(OverlayAction.Cancel, 0, 3, false)]
    [InlineData(OverlayAction.FinishEvidence, 0, 3, false)]
    [InlineData(OverlayAction.Save, 0, 1, false)]
    public void ShouldContinueImageQueue_MatchesExpectedFlow(
        OverlayAction action,
        int currentIndex,
        int totalCount,
        bool expected)
    {
        Assert.Equal(expected, App.ShouldContinueImageQueue(action, currentIndex, totalCount));
    }

    [Theory]
    [InlineData(1, 1, 2, 2)]
    [InlineData(13, 17, 26, 34)]
    public void Upscale2xSharpen_HandlesTinyAndOddDimensions(int srcW, int srcH, int expectedW, int expectedH)
    {
        using var src = new Bitmap(srcW, srcH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.FromArgb(255, 20, 20, 20));
            if (srcW >= 4 && srcH >= 4)
            {
                g.FillRectangle(Brushes.White, 2, 2, srcW - 4, srcH - 4);
            }
        }

        using var upscaled = ScreenshotExporter.Upscale2xSharpen(src);

        Assert.Equal(expectedW, upscaled.Width);
        Assert.Equal(expectedH, upscaled.Height);
    }
}
