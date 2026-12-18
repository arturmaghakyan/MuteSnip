using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MuteSnip.Annotations;

public static class AnnotationRenderer
{
    public static Bitmap Render(Bitmap source, AnnotationDocument document)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(document);

        var output = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(output))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(source, 0, 0, source.Width, source.Height);
        }

        if (document.Items.Count == 0)
        {
            return output;
        }

        // 1. Apply enabled blur / redaction regions first (non-destructively on the cloned output)
        if (document.IsBlurEnabled)
        {
            foreach (var item in document.Items)
            {
                if (item is BlurRegionAnnotation { IsEnabled: true } blur)
                {
                    if (document.RedactionStyle == RedactionStyle.Solid)
                    {
                        ApplySolidRedaction(output, blur.Bounds);
                    }
                    else
                    {
                        ApplyMosaicBlur(output, blur.Bounds, blur.Strength);
                    }
                }
            }
        }

        // 2. Render vector annotations on top of blurred background
        using (var g = Graphics.FromImage(output))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingMode = CompositingMode.SourceOver;

            foreach (var item in document.Items)
            {
                if (item is HighlightAnnotation highlight)
                {
                    DrawHighlight(g, highlight);
                }
            }

            foreach (var item in document.Items)
            {
                switch (item)
                {
                    case RectangleAnnotation rect:
                        DrawRectangle(g, rect);
                        break;
                    case EllipseAnnotation ellipse:
                        DrawEllipse(g, ellipse);
                        break;
                    case LineAnnotation line:
                        DrawLine(g, line);
                        break;
                    case ArrowAnnotation arrow:
                        DrawArrow(g, arrow);
                        break;
                    case StepBadgeAnnotation badge:
                        DrawStepBadge(g, badge);
                        break;
                    case TextAnnotation text:
                        DrawText(g, text);
                        break;
                }
            }
        }

        return output;
    }

    private static void ApplySolidRedaction(Bitmap target, Rectangle region)
    {
        var bounds = Rectangle.Intersect(region, new Rectangle(0, 0, target.Width, target.Height));
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        using var g = Graphics.FromImage(target);
        g.CompositingMode = CompositingMode.SourceCopy;
        using var brush = new SolidBrush(Color.FromArgb(255, 15, 23, 42)); // #0F172A irreversible solid block
        g.FillRectangle(brush, bounds);
    }

    private static void ApplyMosaicBlur(Bitmap target, Rectangle region, int blockSize)
    {
        var bounds = Rectangle.Intersect(region, new Rectangle(0, 0, target.Width, target.Height));
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        int effectiveBlock = Math.Max(2, blockSize);
        int smallWidth = Math.Max(1, (int)Math.Ceiling(bounds.Width / (double)effectiveBlock));
        int smallHeight = Math.Max(1, (int)Math.Ceiling(bounds.Height / (double)effectiveBlock));

        using var downscaled = new Bitmap(smallWidth, smallHeight, PixelFormat.Format32bppArgb);
        using (var gSmall = Graphics.FromImage(downscaled))
        {
            gSmall.InterpolationMode = InterpolationMode.HighQualityBilinear;
            gSmall.PixelOffsetMode = PixelOffsetMode.Half;
            gSmall.CompositingMode = CompositingMode.SourceCopy;
            gSmall.DrawImage(
                target,
                new Rectangle(0, 0, smallWidth, smallHeight),
                bounds,
                GraphicsUnit.Pixel);
        }

        using var gTarget = Graphics.FromImage(target);
        gTarget.SetClip(bounds);
        gTarget.InterpolationMode = InterpolationMode.NearestNeighbor;
        gTarget.PixelOffsetMode = PixelOffsetMode.Half;
        gTarget.CompositingMode = CompositingMode.SourceCopy;
        gTarget.DrawImage(
            downscaled,
            bounds,
            new Rectangle(0, 0, smallWidth, smallHeight),
            GraphicsUnit.Pixel);
    }

    private static void DrawRectangle(Graphics g, RectangleAnnotation rect)
    {
        if (rect.Bounds.Width <= 0 || rect.Bounds.Height <= 0)
        {
            return;
        }

        using var pen = new Pen(rect.Color, rect.Thickness)
        {
            LineJoin = LineJoin.Round
        };
        g.DrawRectangle(pen, rect.Bounds);
    }

    private static void DrawArrow(Graphics g, ArrowAnnotation arrow)
    {
        float dx = arrow.End.X - arrow.Start.X;
        float dy = arrow.End.Y - arrow.Start.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 2f)
        {
            return;
        }

        float ux = dx / length;
        float uy = dy / length;

        float headLength = Math.Clamp(arrow.Thickness * 4.5f, 12f, Math.Min(26f, length * 0.6f));
        float headHalfWidth = headLength * 0.45f;

        var shaftEnd = new PointF(
            arrow.End.X - ux * (headLength * 0.72f),
            arrow.End.Y - uy * (headLength * 0.72f));

        using (var pen = new Pen(arrow.Color, arrow.Thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Flat
        })
        {
            g.DrawLine(pen, arrow.Start, shaftEnd);
        }

        var tip = new PointF(arrow.End.X, arrow.End.Y);
        var baseCenter = new PointF(
            arrow.End.X - ux * headLength,
            arrow.End.Y - uy * headLength);

        // Perpendicular vector (-uy, ux)
        var leftWing = new PointF(
            baseCenter.X - uy * headHalfWidth,
            baseCenter.Y + ux * headHalfWidth);
        var rightWing = new PointF(
            baseCenter.X + uy * headHalfWidth,
            baseCenter.Y - ux * headHalfWidth);

        using var brush = new SolidBrush(arrow.Color);
        g.FillPolygon(brush, [tip, leftWing, rightWing]);
    }

    private static void DrawStepBadge(Graphics g, StepBadgeAnnotation badge)
    {
        float r = Math.Max(8f, badge.Radius);
        float d = r * 2f;
        var circleRect = new RectangleF(badge.Center.X - r, badge.Center.Y - r, d, d);

        // Subtle shadow
        var shadowRect = new RectangleF(circleRect.X + 1.5f, circleRect.Y + 2f, d, d);
        using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, shadowRect);
        }

        // Fill + crisp white border
        using (var fillBrush = new SolidBrush(badge.Color))
        {
            g.FillEllipse(fillBrush, circleRect);
        }

        using (var borderPen = new Pen(Color.White, 2f))
        {
            g.DrawEllipse(borderPen, circleRect);
        }

        string text = badge.Number.ToString();
        float fontSize = text.Length >= 2 ? r * 0.85f : r * 1.05f;
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        g.DrawString(text, font, textBrush, circleRect, format);
    }

    private static void DrawHighlight(Graphics g, HighlightAnnotation highlight)
    {
        if (highlight.Bounds.Width <= 0 || highlight.Bounds.Height <= 0)
        {
            return;
        }

        using var brush = new SolidBrush(Color.FromArgb(highlight.Alpha, highlight.Color.R, highlight.Color.G, highlight.Color.B));
        g.FillRectangle(brush, highlight.Bounds);
    }

    private static void DrawEllipse(Graphics g, EllipseAnnotation ellipse)
    {
        if (ellipse.Bounds.Width <= 0 || ellipse.Bounds.Height <= 0)
        {
            return;
        }

        using var pen = new Pen(ellipse.Color, ellipse.Thickness)
        {
            LineJoin = LineJoin.Round
        };
        g.DrawEllipse(pen, ellipse.Bounds);
    }

    private static void DrawLine(Graphics g, LineAnnotation line)
    {
        float dx = line.End.X - line.Start.X;
        float dy = line.End.Y - line.Start.Y;
        if (MathF.Sqrt(dx * dx + dy * dy) < 2f)
        {
            return;
        }

        using var pen = new Pen(line.Color, line.Thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(pen, line.Start, line.End);
    }

    private static void DrawText(Graphics g, TextAnnotation annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation.Text))
        {
            return;
        }

        float fontSize = Math.Max(10f, annotation.FontSize);
        float lineHeight = fontSize * 1.28f;
        string[] lines = annotation.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        using var family = new FontFamily("Segoe UI");
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

        using var path = new GraphicsPath();
        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrEmpty(lines[i]))
            {
                continue;
            }

            path.AddString(
                lines[i],
                family,
                (int)FontStyle.Bold,
                fontSize,
                new PointF(annotation.Position.X, annotation.Position.Y + i * lineHeight),
                format);
        }

        if (path.PointCount == 0)
        {
            return;
        }

        // Subtle soft shadow for depth without obscuring background content
        using (var shadowPath = (GraphicsPath)path.Clone())
        using (var offsetMatrix = new Matrix())
        using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            offsetMatrix.Translate(1.5f, 2.0f);
            shadowPath.Transform(offsetMatrix);
            g.FillPath(shadowBrush, shadowPath);
        }

        // Crisp white halo outline keeps colored text readable on both light and dark surfaces
        float haloWidth = Math.Max(3.2f, fontSize * 0.22f);
        using (var haloPen = new Pen(Color.FromArgb(240, 255, 255, 255), haloWidth)
        {
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(haloPen, path);
        }

        using var textBrush = new SolidBrush(annotation.Color);
        g.FillPath(textBrush, path);
    }
}
