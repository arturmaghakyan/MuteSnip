using System.Drawing.Imaging;
using MuteSnip.Capture;

namespace MuteSnip.Tests;

public class ScreenCapturerTests
{
    [Fact]
    public void ComputeCursorPlacement_SameDpi_SubtractsHotspotFromVirtualOffset()
    {
        var placement = ScreenCapturer.ComputeCursorPlacement(
            cursorPhysX: 520,
            cursorPhysY: 340,
            virtualLeft: 0,
            virtualTop: 0,
            srcWidth: 32,
            srcHeight: 32,
            hotspotX: 5,
            hotspotY: 3,
            monitorDpiX: 96,
            monitorDpiY: 96,
            systemDpi: 96);

        Assert.Equal(515, placement.DrawX);
        Assert.Equal(337, placement.DrawY);
        Assert.Equal(32, placement.DrawWidth);
        Assert.Equal(32, placement.DrawHeight);
    }

    [Fact]
    public void ComputeCursorPlacement_HigherMonitorDpi_ScalesCursorSizeAndHotspot()
    {
        var placement = ScreenCapturer.ComputeCursorPlacement(
            cursorPhysX: 2500,
            cursorPhysY: 600,
            virtualLeft: 0,
            virtualTop: 0,
            srcWidth: 32,
            srcHeight: 32,
            hotspotX: 6,
            hotspotY: 4,
            monitorDpiX: 144,
            monitorDpiY: 144,
            systemDpi: 96);

        Assert.Equal(48, placement.DrawWidth);
        Assert.Equal(48, placement.DrawHeight);
        Assert.Equal(2491, placement.DrawX);
        Assert.Equal(594, placement.DrawY);
    }

    [Fact]
    public void ComputeCursorPlacement_LowerMonitorDpi_ScalesCursorSizeAndHotspot()
    {
        var placement = ScreenCapturer.ComputeCursorPlacement(
            cursorPhysX: 1000,
            cursorPhysY: 500,
            virtualLeft: 0,
            virtualTop: 0,
            srcWidth: 48,
            srcHeight: 48,
            hotspotX: 9,
            hotspotY: 6,
            monitorDpiX: 96,
            monitorDpiY: 96,
            systemDpi: 144);

        Assert.Equal(32, placement.DrawWidth);
        Assert.Equal(32, placement.DrawHeight);
        Assert.Equal(994, placement.DrawX);
        Assert.Equal(496, placement.DrawY);
    }

    [Fact]
    public void ComputeCursorPlacement_NegativeVirtualOrigin_ComputesPositiveBitmapOffsets()
    {
        var placement = ScreenCapturer.ComputeCursorPlacement(
            cursorPhysX: -800,
            cursorPhysY: 120,
            virtualLeft: -1920,
            virtualTop: -120,
            srcWidth: 32,
            srcHeight: 32,
            hotspotX: 10,
            hotspotY: 8,
            monitorDpiX: 96,
            monitorDpiY: 96,
            systemDpi: 96);

        Assert.Equal(1110, placement.DrawX);
        Assert.Equal(232, placement.DrawY);
    }

    [Fact]
    public void ComputeCursorPlacement_ZeroDpi_FallsBackTo96Dpi()
    {
        var placement = ScreenCapturer.ComputeCursorPlacement(
            cursorPhysX: 100,
            cursorPhysY: 200,
            virtualLeft: 0,
            virtualTop: 0,
            srcWidth: 32,
            srcHeight: 32,
            hotspotX: 4,
            hotspotY: 4,
            monitorDpiX: 0,
            monitorDpiY: 0,
            systemDpi: 0);

        Assert.Equal(96, placement.DrawX);
        Assert.Equal(196, placement.DrawY);
        Assert.Equal(32, placement.DrawWidth);
        Assert.Equal(32, placement.DrawHeight);
    }

    [Fact]
    public void CaptureVirtualScreen_ReturnsOpaqueArgbBitmapMatchingBounds()
    {
        var capturer = new ScreenCapturer();
        using var captured = capturer.CaptureVirtualScreen(includeCursor: true);

        Assert.True(captured.PhysicalBounds.Width > 0);
        Assert.True(captured.PhysicalBounds.Height > 0);
        Assert.Equal(captured.PhysicalBounds.Width, captured.Image.Width);
        Assert.Equal(captured.PhysicalBounds.Height, captured.Image.Height);
        Assert.Equal(PixelFormat.Format32bppArgb, captured.Image.PixelFormat);

        Assert.Equal(255, captured.Image.GetPixel(0, 0).A);
        Assert.Equal(255, captured.Image.GetPixel(captured.Image.Width / 2, captured.Image.Height / 2).A);
        Assert.Equal(255, captured.Image.GetPixel(captured.Image.Width - 1, captured.Image.Height - 1).A);
    }
}
