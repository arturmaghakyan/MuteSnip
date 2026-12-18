using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using MuteSnip.Annotations;
using MuteSnip.Cli;
using MuteSnip.Configuration;
using MuteSnip.Export;
using Xunit;

namespace MuteSnip.Tests;

public class V11QuickWinsTests
{
    // ==================== ScreenshotExporter ====================

    [Fact]
    public void FormatFileName_UsesFormatExtension_AndStripsExistingExtension()
    {
        var ts = new DateTime(2024, 1, 15, 10, 30, 0);

        Assert.Equal("MuteSnip_test.png", ScreenshotExporter.FormatFileName(ts, "MuteSnip_test", ExportImageFormat.Png));
        Assert.Equal("MuteSnip_test.jpg", ScreenshotExporter.FormatFileName(ts, "MuteSnip_test", ExportImageFormat.Jpeg));
        Assert.Equal("MuteSnip_test.jpg", ScreenshotExporter.FormatFileName(ts, "MuteSnip_test.png", ExportImageFormat.Jpeg));
        Assert.Equal("MuteSnip_test.png", ScreenshotExporter.FormatFileName(ts, "MuteSnip_test.jpg", ExportImageFormat.Png));
    }

    [Theory]
    [InlineData("jpeg", ExportImageFormat.Jpeg)]
    [InlineData("jpg", ExportImageFormat.Jpeg)]
    [InlineData("JPG", ExportImageFormat.Jpeg)]
    [InlineData("png", ExportImageFormat.Png)]
    [InlineData(null, ExportImageFormat.Png)]
    [InlineData("gif", ExportImageFormat.Png)]
    public void ParseFormat_MapsKnownValues(string? raw, ExportImageFormat expected)
    {
        Assert.Equal(expected, ScreenshotExporter.ParseFormat(raw));
    }

    [Fact]
    public void InferFormatFromPath_HandlesExtensionsAndFallback()
    {
        Assert.Equal(ExportImageFormat.Jpeg, ScreenshotExporter.InferFormatFromPath("a.jpg"));
        Assert.Equal(ExportImageFormat.Jpeg, ScreenshotExporter.InferFormatFromPath("a.JPEG"));
        Assert.Equal(ExportImageFormat.Png, ScreenshotExporter.InferFormatFromPath("a.png"));
        Assert.Equal(ExportImageFormat.Jpeg, ScreenshotExporter.InferFormatFromPath("a.gif", ExportImageFormat.Jpeg));
        Assert.Equal(ExportImageFormat.Png, ScreenshotExporter.InferFormatFromPath(null));
        Assert.Equal(ExportImageFormat.Png, ScreenshotExporter.InferFormatFromPath("no_ext"));
    }

    [Fact]
    public void Save_JpegQuality85_WritesValidJpeg_FlattensAlpha()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var src = new Bitmap(80, 80, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(src))
            {
                g.Clear(Color.Transparent);
                using var brush = new SolidBrush(Color.FromArgb(128, 255, 0, 0));
                g.FillEllipse(brush, 10, 10, 60, 60);
            }

            var exporter = new ScreenshotExporter(dir, "shot", ExportImageFormat.Jpeg, 85);
            var result = exporter.Save(src, new DateTime(2024, 1, 15, 10, 30, 0));

            Assert.True(File.Exists(result.FilePath));
            var bytes = File.ReadAllBytes(result.FilePath);
            Assert.True(bytes.Length >= 2);
            Assert.Equal(0xFF, bytes[0]);
            Assert.Equal(0xD8, bytes[1]);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    // ==================== AppSettings ====================

    [Fact]
    public void AppSettings_RoundTrip_PreservesExportSettings()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            var settings = new AppSettings
            {
                ExportFormat = "jpeg",
                JpegQuality = 75,
                AutoBlurOnSelect = true
            };
            settings.Save(path);

            var loaded = AppSettings.Load(path);

            Assert.Equal("jpeg", loaded.ExportFormat);
            Assert.Equal(75, loaded.JpegQuality);
            Assert.True(loaded.AutoBlurOnSelect);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void AppSettings_Load_NormalizesInvalidValues()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            var settings = new AppSettings
            {
                ExportFormat = "webp",
                JpegQuality = 10
            };
            settings.Save(path);

            var loadedLow = AppSettings.Load(path);
            Assert.Equal("png", loadedLow.ExportFormat);
            Assert.Equal(50, loadedLow.JpegQuality);

            settings.JpegQuality = 200;
            settings.Save(path);

            var loadedHigh = AppSettings.Load(path);
            Assert.Equal(100, loadedHigh.JpegQuality);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    // ==================== CliCommandParser ====================

    [Fact]
    public void CliParser_CaptureFormatAndQuality_Parsed()
    {
        var r = CliCommandParser.Parse(new[] { "capture", "--format", "jpeg", "--quality", "80" });
        Assert.Equal(CliCommandKind.Capture, r.Kind);
        Assert.Equal(ExportImageFormat.Jpeg, r.ExportFormat);
        Assert.Equal(80, r.JpegQuality);
    }

    [Fact]
    public void CliParser_RedactFormatAndQuality_Parsed()
    {
        var r = CliCommandParser.Parse(new[] { "redact", "--in", "a.png", "--out", "b.jpg", "--format", "jpeg", "--quality", "95" });
        Assert.Equal(CliCommandKind.Redact, r.Kind);
        Assert.Equal("a.png", r.InputPath);
        Assert.Equal("b.jpg", r.OutputPath);
        Assert.Equal(ExportImageFormat.Jpeg, r.ExportFormat);
        Assert.Equal(95, r.JpegQuality);
    }

    [Fact]
    public void CliParser_InvalidFormat_ReturnsError()
    {
        var r = CliCommandParser.Parse(new[] { "capture", "--format", "webp" });
        Assert.Equal(CliCommandKind.Error, r.Kind);
    }

    [Fact]
    public void CliParser_InvalidQualityLow_ReturnsError()
    {
        var r = CliCommandParser.Parse(new[] { "capture", "--quality", "20" });
        Assert.Equal(CliCommandKind.Error, r.Kind);
    }

    [Fact]
    public void CliParser_InvalidQualityHigh_ReturnsError()
    {
        var r = CliCommandParser.Parse(new[] { "capture", "--quality", "200" });
        Assert.Equal(CliCommandKind.Error, r.Kind);
    }

    // ==================== AnnotationDocument + AnnotationRenderer ====================

    [Fact]
    public void AnnotationDocument_OffsetAll_ShiftsItems()
    {
        var doc = new AnnotationDocument();
        var ellipse = doc.AddEllipse(new Rectangle(10, 10, 50, 50), Color.Blue);
        var line = doc.AddLine(new Point(0, 0), new Point(10, 0), Color.Red);

        doc.OffsetAll(5, 7);

        Assert.Equal(new Rectangle(15, 17, 50, 50), ((EllipseAnnotation)doc.FindById(ellipse.Id)!).Bounds);
        var shiftedLine = (LineAnnotation)doc.FindById(line.Id)!;
        Assert.Equal(new Point(5, 7), shiftedLine.Start);
        Assert.Equal(new Point(15, 7), shiftedLine.End);
    }

    [Fact]
    public void AnnotationRenderer_RendersEllipseAndLine()
    {
        using var src = new Bitmap(200, 200);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.White);
        }

        var doc = new AnnotationDocument();
        doc.AddEllipse(new Rectangle(20, 20, 100, 100), Color.Blue, 3f);
        doc.AddLine(new Point(20, 170), new Point(170, 170), Color.Red, 3f);

        using var rendered = AnnotationRenderer.Render(src, doc);

        bool ellipseHasPixel = false;
        for (int y = 15; y < 125 && !ellipseHasPixel; y++)
        {
            for (int x = 15; x < 125; x++)
            {
                if (rendered.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                {
                    ellipseHasPixel = true;
                    break;
                }
            }
        }
        Assert.True(ellipseHasPixel);

        bool lineHasPixel = false;
        for (int y = 168; y <= 172 && !lineHasPixel; y++)
        {
            for (int x = 20; x < 170; x++)
            {
                if (rendered.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                {
                    lineHasPixel = true;
                    break;
                }
            }
        }
        Assert.True(lineHasPixel);
    }

    [Fact]
    public void AddText_Multiline_PreservesNewlines_AndRendersBothLines()
    {
        var doc = new AnnotationDocument();
        var text = doc.AddText(new Point(10, 10), "Line 1\r\nLine 2", Color.Red, 20f);
        Assert.Equal("Line 1\nLine 2", text.Text);

        using var src = new Bitmap(200, 120);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.White);
        }

        using var rendered = AnnotationRenderer.Render(src, doc);

        bool topLineHasPixel = false;
        for (int y = 8; y < 33 && !topLineHasPixel; y++)
        {
            for (int x = 0; x < 160; x++)
            {
                if (rendered.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                {
                    topLineHasPixel = true;
                    break;
                }
            }
        }
        Assert.True(topLineHasPixel);

        bool bottomLineHasPixel = false;
        for (int y = 40; y < 62 && !bottomLineHasPixel; y++)
        {
            for (int x = 0; x < 160; x++)
            {
                if (rendered.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                {
                    bottomLineHasPixel = true;
                    break;
                }
            }
        }
        Assert.True(bottomLineHasPixel);
    }

    [Fact]
    public void MoveItem_Undo_RestoresCoordinates_ThenRemovesItem()
    {
        var doc = new AnnotationDocument();
        var rect = doc.AddRectangle(new Rectangle(10, 10, 50, 50), Color.Blue);
        Assert.Single(doc.Items);

        Assert.True(doc.MoveItem(rect.Id, 20, 30));
        var moved = (RectangleAnnotation)doc.FindById(rect.Id)!;
        Assert.Equal(new Rectangle(30, 40, 50, 50), moved.Bounds);

        Assert.True(doc.Undo());
        var restored = (RectangleAnnotation)doc.FindById(rect.Id)!;
        Assert.Equal(new Rectangle(10, 10, 50, 50), restored.Bounds);
        Assert.Single(doc.Items);

        Assert.True(doc.Undo());
        Assert.Empty(doc.Items);
    }

    [Fact]
    public void MoveItem_Undo_WorksForEllipseAndLine()
    {
        var doc = new AnnotationDocument();
        var ellipse = doc.AddEllipse(new Rectangle(10, 10, 40, 40), Color.Blue);
        Assert.True(doc.MoveItem(ellipse.Id, 5, 5));
        Assert.Equal(new Rectangle(15, 15, 40, 40), ((EllipseAnnotation)doc.FindById(ellipse.Id)!).Bounds);
        Assert.True(doc.Undo());
        Assert.Equal(new Rectangle(10, 10, 40, 40), ((EllipseAnnotation)doc.FindById(ellipse.Id)!).Bounds);

        var doc2 = new AnnotationDocument();
        var line = doc2.AddLine(new Point(0, 0), new Point(10, 10), Color.Red);
        Assert.True(doc2.MoveItem(line.Id, 3, 4));
        var movedLine = (LineAnnotation)doc2.FindById(line.Id)!;
        Assert.Equal(new Point(3, 4), movedLine.Start);
        Assert.Equal(new Point(13, 14), movedLine.End);
        Assert.True(doc2.Undo());
        var restoredLine = (LineAnnotation)doc2.FindById(line.Id)!;
        Assert.Equal(new Point(0, 0), restoredLine.Start);
        Assert.Equal(new Point(10, 10), restoredLine.End);
    }

    [Fact]
    public void FindTopmostItemAt_HitsEachItemType()
    {
        var doc = new AnnotationDocument();

        var rect = doc.AddRectangle(new Rectangle(10, 10, 100, 100), Color.Blue);
        Assert.Equal(rect.Id, doc.FindTopmostItemAt(new Point(10, 50))?.Id);
        Assert.Null(doc.FindTopmostItemAt(new Point(60, 60))); // hollow interior lets user draw inside

        var ellipse = doc.AddEllipse(new Rectangle(200, 10, 100, 100), Color.Blue);
        Assert.Equal(ellipse.Id, doc.FindTopmostItemAt(new Point(250, 10))?.Id);
        Assert.Null(doc.FindTopmostItemAt(new Point(250, 60))); // hollow interior lets user draw inside

        var line = doc.AddLine(new Point(10, 200), new Point(200, 200), Color.Blue);
        Assert.Equal(line.Id, doc.FindTopmostItemAt(new Point(100, 200))?.Id);

        var arrow = doc.AddArrow(new Point(10, 250), new Point(200, 250), Color.Blue);
        Assert.Equal(arrow.Id, doc.FindTopmostItemAt(new Point(100, 250))?.Id);

        var badge = doc.AddStepBadge(new Point(300, 300), Color.Blue);
        Assert.Equal(badge.Id, doc.FindTopmostItemAt(new Point(300, 300))?.Id);

        var blur = doc.AddBlurRegion(new Rectangle(400, 10, 80, 80));
        Assert.Equal(blur.Id, doc.FindTopmostItemAt(new Point(440, 50))?.Id);

        var highlight = doc.AddHighlight(new Rectangle(500, 10, 80, 80), Color.Yellow);
        Assert.Equal(highlight.Id, doc.FindTopmostItemAt(new Point(540, 50))?.Id);

        var text = doc.AddText(new Point(10, 400), "Line 1\nLine 2", Color.Black, 20f);
        Assert.Equal(text.Id, doc.FindTopmostItemAt(new Point(30, 410))?.Id);
    }

    [Fact]
    public void FindTopmostItemAt_ReturnsTopmost_WhenOverlapping()
    {
        var doc = new AnnotationDocument();
        doc.AddRectangle(new Rectangle(10, 10, 100, 100), Color.Blue);
        var top = doc.AddHighlight(new Rectangle(20, 20, 80, 80), Color.Yellow);

        var hit = doc.FindTopmostItemAt(new Point(50, 50));
        Assert.NotNull(hit);
        Assert.Equal(top.Id, hit!.Id);
    }

    [Fact]
    public void ComputeToolbarPosition_StaysInsideWindow_WhenPreSelectedImageFillsWindow()
    {
        var windowBounds = new System.Windows.Rect(0, 0, 800, 600);
        var pos = MuteSnip.Overlay.OverlayWindow.ComputeToolbarPosition(
            selectionUiRect: windowBounds,
            monitorUiRect: windowBounds,
            toolbarWidth: 520,
            toolbarHeight: 40,
            footerUiRect: null);

        Assert.InRange(pos.X, 0, windowBounds.Width - 520);
        Assert.InRange(pos.Y, 0, windowBounds.Height - 40);
    }

    [Fact]
    public void ScreenshotExporter_SetExportFormat_SwitchesFromPngToJpeg()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var src = new Bitmap(40, 40, PixelFormat.Format32bppArgb);
            var exporter = new ScreenshotExporter(dir, "shot", ExportImageFormat.Png, 90);
            exporter.SetExportFormat(ExportImageFormat.Jpeg, 85);

            var result = exporter.Save(src, new DateTime(2024, 1, 15, 10, 30, 0));

            Assert.EndsWith(".jpg", result.FilePath, StringComparison.OrdinalIgnoreCase);
            var bytes = File.ReadAllBytes(result.FilePath);
            Assert.Equal(0xFF, bytes[0]);
            Assert.Equal(0xD8, bytes[1]);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup of temp directory
        }
    }
}
