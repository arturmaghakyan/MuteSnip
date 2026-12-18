using MuteSnip.Export;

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
}
