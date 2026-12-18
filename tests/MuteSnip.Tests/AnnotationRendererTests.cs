using System.Drawing;
using System.Drawing.Imaging;
using MuteSnip.Annotations;

namespace MuteSnip.Tests;

public class AnnotationRendererTests
{
    private static Bitmap CreateCheckerboardBitmap(int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool isWhite = ((x / 2) + (y / 2)) % 2 == 0;
                bmp.SetPixel(x, y, isWhite ? Color.White : Color.Black);
            }
        }
        return bmp;
    }

    [Fact]
    public void Render_BlurIsNonDestructiveAndRespectsToggle()
    {
        using var source = CreateCheckerboardBitmap(64, 64);
        var originalPixel = source.GetPixel(10, 10);

        var doc = new AnnotationDocument();
        doc.AddBlurRegion(new Rectangle(0, 0, 32, 32), strength: 16);

        // With blur enabled: pixels in region are averaged (neither pure black nor pure white)
        using (var blurred = AnnotationRenderer.Render(source, doc))
        {
            var blurredPixel = blurred.GetPixel(10, 10);
            Assert.NotEqual(Color.Black.ToArgb(), blurredPixel.ToArgb());
            Assert.NotEqual(Color.White.ToArgb(), blurredPixel.ToArgb());
        }

        // Source bitmap must remain untouched
        Assert.Equal(originalPixel.ToArgb(), source.GetPixel(10, 10).ToArgb());

        // With global blur disabled: output matches source pixel-for-pixel
        doc.ToggleAllBlur();
        using (var unblurred = AnnotationRenderer.Render(source, doc))
        {
            Assert.Equal(source.GetPixel(10, 10).ToArgb(), unblurred.GetPixel(10, 10).ToArgb());
            Assert.Equal(source.GetPixel(12, 10).ToArgb(), unblurred.GetPixel(12, 10).ToArgb());
        }
    }

    [Fact]
    public void Render_DrawsVectorAnnotationsWithoutMutatingSource()
    {
        using var source = new Bitmap(120, 120, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var doc = new AnnotationDocument();
        doc.AddRectangle(new Rectangle(10, 10, 40, 40), Color.Red, 3f);
        doc.AddArrow(new Point(20, 90), new Point(100, 90), Color.Blue, 4f);
        doc.AddStepBadge(new Point(80, 30), Color.Green, 14f);

        using var rendered = AnnotationRenderer.Render(source, doc);

        // Rectangle border should be red
        var rectPixel = rendered.GetPixel(10, 25);
        Assert.True(rectPixel.R > 200 && rectPixel.G < 80);

        // Arrow shaft should be blue
        var arrowPixel = rendered.GetPixel(50, 90);
        Assert.True(arrowPixel.B > 200 && arrowPixel.R < 80);

        // Step badge fill (off-center inside radius) should be green
        var badgePixel = rendered.GetPixel(80, 20);
        Assert.True(badgePixel.G > 80 && badgePixel.R < 80);

        // Source stays pure white
        Assert.Equal(Color.White.ToArgb(), source.GetPixel(10, 25).ToArgb());
    }

    [Fact]
    public void Render_SolidRedactionFillsUniformOpaqueBlock()
    {
        using var source = CreateCheckerboardBitmap(64, 64);
        var doc = new AnnotationDocument
        {
            RedactionStyle = RedactionStyle.Solid
        };
        doc.AddBlurRegion(new Rectangle(4, 4, 24, 24));

        using var rendered = AnnotationRenderer.Render(source, doc);

        var expected = Color.FromArgb(255, 15, 23, 42).ToArgb();
        Assert.Equal(expected, rendered.GetPixel(10, 10).ToArgb());
        Assert.Equal(expected, rendered.GetPixel(12, 12).ToArgb());
        Assert.Equal(source.GetPixel(40, 40).ToArgb(), rendered.GetPixel(40, 40).ToArgb());
    }

    [Fact]
    public void Render_HighlighterAndTextAnnotations_RenderWithoutMutatingSource()
    {
        using var source = new Bitmap(160, 100);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var doc = new AnnotationDocument();
        doc.AddHighlight(new Rectangle(10, 10, 60, 20), Color.FromArgb(245, 158, 11));
        doc.AddText(new Point(10, 45), "Bug here", Color.FromArgb(239, 68, 68), 18f);

        using var rendered = AnnotationRenderer.Render(source, doc);

        // Highlight blends amber onto white (semi-transparent, not opaque white)
        var hlPixel = rendered.GetPixel(25, 20);
        Assert.True(hlPixel.R > 230 && hlPixel.B < 200);

        // Outlined red text pixels should be present in the text bounding region without an opaque dark box
        bool hasRedTextPixel = false;
        for (int y = 45; y < 70 && !hasRedTextPixel; y++)
        {
            for (int x = 10; x < 110; x++)
            {
                var px = rendered.GetPixel(x, y);
                if (px.R > 180 && px.G < 100 && px.B < 100)
                {
                    hasRedTextPixel = true;
                    break;
                }
            }
        }

        Assert.True(hasRedTextPixel);

        // Source remains untouched white
        Assert.Equal(Color.White.ToArgb(), source.GetPixel(25, 20).ToArgb());
    }
}
