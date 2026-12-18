using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using MuteSnip.Context;

namespace MuteSnip.Export;

public static class ContextFooterRenderer
{
    private static readonly Color BackgroundColor = Color.FromArgb(15, 23, 42);
    private static readonly Color DividerColor = Color.FromArgb(51, 65, 85);
    private static readonly Color PrimaryTextColor = Color.FromArgb(226, 232, 240);
    private static readonly Color SecondaryTextColor = Color.FromArgb(148, 163, 184);

    public static Bitmap AppendFooter(Bitmap source, QaContext context)
    {
        var (primaryLine, secondaryLine) = ContextFormatter.FormatFooterLines(context);
        bool hasSecondary = !string.IsNullOrWhiteSpace(secondaryLine);

        float scale = Math.Clamp(context.DpiPercent / 100f, 1f, 2f);
        float primaryFontSize = 11f * scale;
        float secondaryFontSize = 10f * scale;
        int paddingX = (int)Math.Round(10 * scale);
        int paddingY = (int)Math.Round(6 * scale);
        int lineGap = (int)Math.Round(3 * scale);

        int primaryLineHeight = (int)Math.Ceiling(primaryFontSize * 1.45f);
        int secondaryLineHeight = hasSecondary ? (int)Math.Ceiling(secondaryFontSize * 1.45f) : 0;

        int footerHeight = paddingY * 2 + primaryLineHeight + (hasSecondary ? lineGap + secondaryLineHeight : 0);
        int outputWidth = source.Width;
        int outputHeight = source.Height + footerHeight;

        var result = new Bitmap(outputWidth, outputHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        g.DrawImage(
            source,
            new Rectangle(0, 0, source.Width, source.Height),
            new Rectangle(0, 0, source.Width, source.Height),
            GraphicsUnit.Pixel);

        var footerRect = new Rectangle(0, source.Height, outputWidth, footerHeight);
        using (var bgBrush = new SolidBrush(BackgroundColor))
        {
            g.FillRectangle(bgBrush, footerRect);
        }

        using (var dividerPen = new Pen(DividerColor, 1f))
        {
            g.DrawLine(dividerPen, 0, source.Height, outputWidth, source.Height);
        }

        float textWidth = Math.Max(1f, outputWidth - paddingX * 2f);
        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center
        };

        using var primaryFont = new Font("Segoe UI", primaryFontSize, FontStyle.Regular, GraphicsUnit.Pixel);
        using var primaryBrush = new SolidBrush(PrimaryTextColor);
        var primaryRect = new RectangleF(paddingX, source.Height + paddingY, textWidth, primaryLineHeight);
        g.DrawString(primaryLine, primaryFont, primaryBrush, primaryRect, format);

        if (hasSecondary && secondaryLine is not null)
        {
            using var secondaryFont = new Font("Segoe UI", secondaryFontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            using var secondaryBrush = new SolidBrush(SecondaryTextColor);
            var secondaryRect = new RectangleF(
                paddingX,
                source.Height + paddingY + primaryLineHeight + lineGap,
                textWidth,
                secondaryLineHeight);
            g.DrawString(secondaryLine, secondaryFont, secondaryBrush, secondaryRect, format);
        }

        return result;
    }
}
