using System.Windows;
using MuteSnip.Annotations;
using MuteSnip.Overlay;
using MuteSnip.Privacy;
using DrawingRectangle = System.Drawing.Rectangle;

namespace MuteSnip.Tests;

public class OverlayLayoutTests
{
    [Fact]
    public void ComputeFooterPreviewRect_MidScreenSelection_PlacesBelowSelection()
    {
        var selection = new Rect(200, 150, 600, 320);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);

        var footer = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 42);

        Assert.Equal(200, footer.Left);
        Assert.Equal(470, footer.Top);
        Assert.Equal(600, footer.Width);
        Assert.Equal(42, footer.Height);
    }

    [Fact]
    public void ComputeFooterPreviewRect_NearBottomSelection_ClampsInsideMonitorWorkArea()
    {
        var selection = new Rect(300, 700, 500, 325);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);

        var footer = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 42);

        Assert.True(footer.Bottom <= monitor.Bottom);
        Assert.True(footer.Top >= monitor.Top);
        Assert.Equal(983, footer.Top);
        Assert.Equal(300, footer.Left);
        Assert.Equal(500, footer.Width);
    }

    [Fact]
    public void ComputeFooterPreviewRect_FullscreenSingleMonitor_PlacesVisibleAtBottomOfWorkArea()
    {
        var selection = new Rect(0, 0, 1920, 1080);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);

        var footer = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 44);

        Assert.Equal(0, footer.Left);
        Assert.Equal(1920, footer.Width);
        Assert.Equal(988, footer.Top);
        Assert.Equal(1032, footer.Bottom);
    }

    [Fact]
    public void ComputeFooterPreviewRect_FullscreenMultiMonitor_ClampsToActiveMonitorBounds()
    {
        // Virtual screen spans two monitors: left monitor [-1920..0], primary [0..1920]
        var selection = new Rect(0, 0, 3840, 1080);
        var activeMonitor = new Rect(1920, 0, 1920, 1032);
        var window = new Rect(0, 0, 3840, 1080);

        var footer = OverlayWindow.ComputeFooterPreviewRect(selection, activeMonitor, window, footerHeight: 42);

        Assert.Equal(1920, footer.Left);
        Assert.Equal(1920, footer.Width);
        Assert.Equal(990, footer.Top);
        Assert.Equal(1032, footer.Bottom);
        Assert.True(activeMonitor.Contains(footer));
    }

    [Fact]
    public void ComputeToolbarPosition_NearBottomWithFooter_ShiftsToolbarAboveSelectionAndAvoidsFooter()
    {
        var selection = new Rect(300, 700, 500, 325);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);
        const double toolbarWidth = 640;
        const double toolbarHeight = 42;

        var footerRect = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 42);
        var toolbarPos = OverlayWindow.ComputeToolbarPosition(selection, monitor, toolbarWidth, toolbarHeight, footerRect);
        var toolbarRect = new Rect(toolbarPos.X, toolbarPos.Y, toolbarWidth, toolbarHeight);

        Assert.True(footerRect.Bottom <= monitor.Bottom);
        Assert.True(toolbarRect.Bottom <= selection.Top);
        Assert.False(toolbarRect.IntersectsWith(footerRect));
        Assert.True(monitor.Contains(toolbarRect));
    }

    [Fact]
    public void ComputeToolbarPosition_MidScreen_PlacesBelowFooterOrSelection()
    {
        var selection = new Rect(200, 150, 600, 320);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);
        const double toolbarWidth = 640;
        const double toolbarHeight = 42;

        var footerRect = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 42);
        var withFooterPos = OverlayWindow.ComputeToolbarPosition(selection, monitor, toolbarWidth, toolbarHeight, footerRect);
        var withFooterRect = new Rect(withFooterPos.X, withFooterPos.Y, toolbarWidth, toolbarHeight);

        Assert.Equal(footerRect.Bottom + 10, withFooterPos.Y);
        Assert.False(withFooterRect.IntersectsWith(footerRect));

        var withoutFooterPos = OverlayWindow.ComputeToolbarPosition(selection, monitor, toolbarWidth, toolbarHeight, null);
        Assert.Equal(selection.Bottom + 10, withoutFooterPos.Y);
    }

    [Fact]
    public void ComputeToolbarPosition_FullscreenWithFooter_DocksTopCenterWithoutOverlappingFooter()
    {
        var selection = new Rect(0, 0, 1920, 1080);
        var monitor = new Rect(0, 0, 1920, 1032);
        var window = new Rect(0, 0, 1920, 1080);
        const double toolbarWidth = 640;
        const double toolbarHeight = 42;

        var footerRect = OverlayWindow.ComputeFooterPreviewRect(selection, monitor, window, footerHeight: 44);
        var toolbarPos = OverlayWindow.ComputeToolbarPosition(selection, monitor, toolbarWidth, toolbarHeight, footerRect);
        var toolbarRect = new Rect(toolbarPos.X, toolbarPos.Y, toolbarWidth, toolbarHeight);

        Assert.Equal(monitor.Bottom, footerRect.Bottom);
        Assert.Equal(monitor.Top + 14, toolbarPos.Y);
        Assert.True(monitor.Contains(toolbarRect));
        Assert.False(toolbarRect.IntersectsWith(footerRect));
    }

    [Fact]
    public void AutoBlurRescanAfterResize_FormatsStarBadgeAndMergesWithoutDuplicates()
    {
        var doc = new AnnotationDocument();
        var leftHalfMatches = new[]
        {
            MakePiiMatch(20, 60, 140, 22, "API Key"),
            MakePiiMatch(20, 140, 140, 22, "Token")
        };

        int firstAdded = OverlayWindow.MergeDetectedPiiRegions(doc, leftHalfMatches, strength: 12);

        Assert.Equal(2, firstAdded);
        Assert.Equal(2, doc.AutoBlurRegionCount);
        Assert.Equal(
            "PII: 2",
            OverlayWindow.FormatAutoBlurButtonText(
                isScanning: false,
                needsRescan: false,
                hasScanned: true,
                piiTotal: doc.AutoBlurRegionCount,
                piiEnabled: doc.EnabledAutoBlurRegionCount));

        // Selection expands to the left/top by (-100, -20): annotations shift inside the new selection.
        doc.OffsetAll(100, 20);

        Assert.Equal(
            "PII: 2*",
            OverlayWindow.FormatAutoBlurButtonText(
                isScanning: false,
                needsRescan: true,
                hasScanned: true,
                piiTotal: doc.AutoBlurRegionCount,
                piiEnabled: doc.EnabledAutoBlurRegionCount));
        Assert.Equal(
            "PII*",
            OverlayWindow.FormatAutoBlurButtonText(
                isScanning: false,
                needsRescan: true,
                hasScanned: false,
                piiTotal: 0,
                piiEnabled: 0));

        var rescannedMatches = new[]
        {
            MakePiiMatch(122, 82, 140, 22, "API Key"),
            MakePiiMatch(118, 158, 140, 22, "Token"),
            MakePiiMatch(320, 80, 140, 22, "API Key"),
            MakePiiMatch(320, 160, 140, 22, "Token")
        };

        int rescanAdded = OverlayWindow.MergeDetectedPiiRegions(doc, rescannedMatches, strength: 12);

        Assert.Equal(2, rescanAdded);
        Assert.Equal(4, doc.AutoBlurRegionCount);
        Assert.Equal(
            "PII: 4",
            OverlayWindow.FormatAutoBlurButtonText(
                isScanning: false,
                needsRescan: false,
                hasScanned: true,
                piiTotal: doc.AutoBlurRegionCount,
                piiEnabled: doc.EnabledAutoBlurRegionCount));
    }

    [Fact]
    public void MergeDetectedPiiRegions_PartialOverlapBelowThresholdIsAddedAndReenablesBlur()
    {
        var doc = new AnnotationDocument();
        doc.AddBlurRegion(new DrawingRectangle(100, 100, 200, 40), strength: 12);
        doc.IsBlurEnabled = false;

        var partiallyOverlapping = new[]
        {
            MakePiiMatch(200, 100, 200, 40, "Secret")
        };

        Assert.False(OverlayWindow.HasOverlappingBlurRegion(doc.BlurRegions, partiallyOverlapping[0].Bounds));

        int added = OverlayWindow.MergeDetectedPiiRegions(doc, partiallyOverlapping, strength: 12);

        Assert.Equal(1, added);
        Assert.Equal(2, doc.BlurRegionCount);
        Assert.True(doc.IsBlurEnabled);
    }

    [Theory]
    [InlineData(true, false, false, 0, 0, "Scan...")]
    [InlineData(false, true, false, 0, 0, "PII*")]
    [InlineData(false, true, true, 3, 3, "PII: 3*")]
    [InlineData(false, false, true, 3, 3, "PII: 3")]
    [InlineData(false, false, true, 3, 1, "PII: 1/3")]
    [InlineData(false, false, true, 3, 0, "PII OFF (3)")]
    [InlineData(false, false, true, 0, 0, "PII: 0")]
    [InlineData(false, false, false, 0, 0, "PII")]
    public void FormatAutoBlurButtonText_CoversAllStates(
        bool isScanning,
        bool needsRescan,
        bool hasScanned,
        int piiTotal,
        int piiEnabled,
        string expected)
    {
        Assert.Equal(
            expected,
            OverlayWindow.FormatAutoBlurButtonText(isScanning, needsRescan, hasScanned, piiTotal, piiEnabled));
    }

    [Fact]
    public void ComputeHintBannerPosition_SingleMonitor_CentersNearTop()
    {
        var monitor = new Rect(0, 0, 1920, 1032);

        var pos = OverlayWindow.ComputeHintBannerPosition(monitor, bannerWidth: 460, bannerHeight: 36);

        Assert.Equal(730, pos.X);
        Assert.Equal(18, pos.Y);
    }

    [Fact]
    public void ComputeHintBannerPosition_DualMonitor_CentersWithinActiveMonitorWithoutSplittingBezel()
    {
        // Left monitor [0..1920], right monitor [1920..3840]
        var leftMonitor = new Rect(0, 0, 1920, 1032);
        var rightMonitor = new Rect(1920, 0, 1920, 1032);
        const double bannerWidth = 460;
        const double bannerHeight = 36;

        var leftPos = OverlayWindow.ComputeHintBannerPosition(leftMonitor, bannerWidth, bannerHeight);
        var rightPos = OverlayWindow.ComputeHintBannerPosition(rightMonitor, bannerWidth, bannerHeight);

        Assert.True(leftMonitor.Contains(new Rect(leftPos.X, leftPos.Y, bannerWidth, bannerHeight)));
        Assert.Equal(730, leftPos.X);

        Assert.True(rightMonitor.Contains(new Rect(rightPos.X, rightPos.Y, bannerWidth, bannerHeight)));
        Assert.Equal(1920 + 730, rightPos.X);
    }

    [Fact]
    public void ComputeHintBannerPosition_NarrowMonitor_ClampsInsideWorkArea()
    {
        var narrowMonitor = new Rect(1920, 40, 400, 300);

        var pos = OverlayWindow.ComputeHintBannerPosition(narrowMonitor, bannerWidth: 460, bannerHeight: 36);

        Assert.Equal(1932, pos.X);
        Assert.Equal(58, pos.Y);
    }

    [Fact]
    public void SnapArrowEndpoint_NearHorizontal_SnapsToHorizontal()
    {
        var result = OverlayWindow.SnapArrowEndpoint(new Point(100, 100), new Point(200, 108));

        Assert.True(Math.Abs(result.Y - 100) < 1e-6);
        Assert.True(result.X > 100);
    }

    [Fact]
    public void SnapArrowEndpoint_NearVertical_SnapsToVertical()
    {
        var result = OverlayWindow.SnapArrowEndpoint(new Point(100, 100), new Point(106, 220));

        Assert.True(Math.Abs(result.X - 100) < 1e-6);
        Assert.True(result.Y > 100);
    }

    [Fact]
    public void SnapArrowEndpoint_NearDiagonal_SnapsTo45Degrees()
    {
        var result = OverlayWindow.SnapArrowEndpoint(new Point(100, 100), new Point(180, 175));

        Assert.True(Math.Abs((result.X - 100) - (result.Y - 100)) < 1e-6);
        Assert.True(result.X > 100);
        Assert.True(result.Y > 100);
    }

    [Fact]
    public void SnapArrowEndpoint_ZeroLength_ReturnsEnd()
    {
        var result = OverlayWindow.SnapArrowEndpoint(new Point(100, 100), new Point(100, 100));

        Assert.Equal(100.0, result.X);
        Assert.Equal(100.0, result.Y);
    }

    [Theory]
    [InlineData(StrokeSize.Small, 120, StrokeSize.Medium)]
    [InlineData(StrokeSize.Medium, 120, StrokeSize.Large)]
    [InlineData(StrokeSize.Large, 120, StrokeSize.Large)]
    [InlineData(StrokeSize.Large, -120, StrokeSize.Medium)]
    [InlineData(StrokeSize.Medium, -120, StrokeSize.Small)]
    [InlineData(StrokeSize.Small, -120, StrokeSize.Small)]
    [InlineData(StrokeSize.Small, 0, StrokeSize.Small)]
    [InlineData(StrokeSize.Medium, 0, StrokeSize.Medium)]
    [InlineData(StrokeSize.Large, 0, StrokeSize.Large)]
    public void StepStrokeSize_MapsWheelDeltaToAnnotationSize(StrokeSize current, int delta, StrokeSize expected)
    {
        Assert.Equal(expected, OverlayWindow.StepStrokeSize(current, delta));
    }

    [Fact]
    public void ComputeTopCenteredToolbarPosition_NormalMonitor_CentersHorizontallyNearTop()
    {
        var monitor = new Rect(0, 0, 1920, 1032);

        var pos = OverlayWindow.ComputeTopCenteredToolbarPosition(monitor, toolbarWidth: 360, toolbarHeight: 40);

        Assert.Equal(780, pos.X);
        Assert.Equal(14, pos.Y);
    }

    [Fact]
    public void ComputeTopCenteredToolbarPosition_SecondMonitor_CentersWithinActiveMonitor()
    {
        // Left monitor [0..1920], right monitor [1920..3840]
        var rightMonitor = new Rect(1920, 0, 1920, 1032);
        const double toolbarWidth = 360;
        const double toolbarHeight = 40;

        var pos = OverlayWindow.ComputeTopCenteredToolbarPosition(rightMonitor, toolbarWidth, toolbarHeight);

        Assert.Equal(1920 + 780, pos.X);
        Assert.Equal(14, pos.Y);
        Assert.True(rightMonitor.Contains(new Rect(pos.X, pos.Y, toolbarWidth, toolbarHeight)));
    }

    [Fact]
    public void ComputeTopCenteredToolbarPosition_NarrowMonitor_ClampsInsideMonitor()
    {
        var narrowMonitor = new Rect(1920, 40, 400, 300);

        var pos = OverlayWindow.ComputeTopCenteredToolbarPosition(narrowMonitor, toolbarWidth: 460, toolbarHeight: 40);

        Assert.Equal(1930, pos.X);
        Assert.Equal(54, pos.Y);
    }

    [Theory]
    [InlineData(AnnotationTool.Blur, true)]
    [InlineData(AnnotationTool.Rectangle, false)]
    [InlineData(AnnotationTool.Ellipse, false)]
    [InlineData(AnnotationTool.Line, false)]
    [InlineData(AnnotationTool.Arrow, false)]
    [InlineData(AnnotationTool.StepBadge, false)]
    [InlineData(AnnotationTool.Highlighter, false)]
    [InlineData(AnnotationTool.Text, false)]
    public void ShouldShowDisabledBlurIndicators_OnlyWhenBlurToolIsActive(AnnotationTool activeTool, bool expected)
    {
        Assert.Equal(expected, OverlayWindow.ShouldShowDisabledBlurIndicators(activeTool));
    }

    [Theory]
    [InlineData(AnnotationTool.Rectangle, true)]
    [InlineData(AnnotationTool.Ellipse, true)]
    [InlineData(AnnotationTool.Line, true)]
    [InlineData(AnnotationTool.Arrow, true)]
    [InlineData(AnnotationTool.Blur, false)]
    [InlineData(AnnotationTool.StepBadge, false)]
    [InlineData(AnnotationTool.Highlighter, false)]
    [InlineData(AnnotationTool.Text, false)]
    public void IsShapeTool_MatchesOnlyShapeTools(AnnotationTool tool, bool expected)
    {
        Assert.Equal(expected, OverlayWindow.IsShapeTool(tool));
    }

    [Theory]
    [InlineData("S", 70)]
    [InlineData("M", 100)]
    [InlineData("L", 150)]
    [InlineData(" s ", 70)]
    [InlineData("70%", 70)]
    [InlineData("120%", 120)]
    [InlineData("120", 120)]
    [InlineData("50%", 50)]
    [InlineData("200%", 200)]
    [InlineData("20%", 50)]
    [InlineData("300%", 200)]
    [InlineData("", 100)]
    [InlineData("   ", 100)]
    [InlineData(null, 100)]
    [InlineData("bogus", 100)]
    public void ParseAnnotationSizePercent_MapsLegacyCodesAndPercentageStrings(string? raw, int expected)
    {
        Assert.Equal(expected, OverlayWindow.ParseAnnotationSizePercent(raw));
    }

    [Theory]
    [InlineData(120, 120, 1.0)]
    [InlineData(120, 168, 120.0 / 168.0)]
    [InlineData(168, 96, 1.75)]
    [InlineData(0, 168, 1.0)]
    [InlineData(120, 0, 1.0)]
    [InlineData(20, 168, 0.4)]
    [InlineData(400, 96, 2.5)]
    public void ComputeChromeDpiCompensationScale_CompensatesMixedDpiMonitorsSafely(
        double monitorDpi,
        double windowDpi,
        double expected)
    {
        double actual = OverlayWindow.ComputeChromeDpiCompensationScale(monitorDpi, windowDpi);
        Assert.Equal(expected, actual, precision: 4);
    }

    [Fact]
    public void PrepareOpenedBitmapStage_SmallImage_PadsToMinStageAndCentersExactSelection()
    {
        using var small = new System.Drawing.Bitmap(400, 240, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        small.SetPixel(0, 0, System.Drawing.Color.FromArgb(255, 12, 34, 56));
        small.SetPixel(399, 239, System.Drawing.Color.FromArgb(255, 78, 90, 123));

        var monitor = new DrawingRectangle(0, 0, 1920, 1080);
        var staged = App.PrepareOpenedBitmapStage(small, monitor, out var selectionRect);

        try
        {
            Assert.NotSame(small, staged);
            Assert.Equal(960, staged.Width);
            Assert.Equal(640, staged.Height);
            Assert.NotNull(selectionRect);
            Assert.Equal(new DrawingRectangle(280, 200, 400, 240), selectionRect.Value);
            Assert.Equal(System.Drawing.Color.FromArgb(255, 12, 34, 56), staged.GetPixel(280, 200));
            Assert.Equal(System.Drawing.Color.FromArgb(255, 78, 90, 123), staged.GetPixel(679, 439));
        }
        finally
        {
            if (!ReferenceEquals(staged, small))
            {
                staged.Dispose();
            }
        }
    }

    [Fact]
    public void PrepareOpenedBitmapStage_LargeImage_ReturnsOriginalWithoutPadding()
    {
        using var large = new System.Drawing.Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var monitor = new DrawingRectangle(0, 0, 1920, 1080);

        var staged = App.PrepareOpenedBitmapStage(large, monitor, out var selectionRect);

        Assert.Same(large, staged);
        Assert.Null(selectionRect);
    }

    private static PiiMatch MakePiiMatch(int x, int y, int width, int height, string category) =>
        new(category, "sample", new DrawingRectangle(x, y, width, height));
}
