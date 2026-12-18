using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using MuteSnip.Privacy;
using Windows.Media.Ocr;

namespace MuteSnip.Tests;

public class WindowsOcrLightFormTests
{
    [Fact]
    public void CreateLightContrastBitmap_DarkensMutedGreyWhileSofteningRedAsterisk()
    {
        using var src = new Bitmap(60, 20, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.White);
            using var greyBrush = new SolidBrush(Color.FromArgb(100, 116, 139)); // #64748b
            using var redBrush = new SolidBrush(Color.FromArgb(239, 68, 68));   // #ef4444
            g.FillRectangle(greyBrush, 5, 5, 20, 10);
            g.FillRectangle(redBrush, 35, 5, 20, 10);
        }

        using var contrasted = WindowsOcrService.CreateLightContrastBitmap(src);

        var bg = contrasted.GetPixel(1, 1);
        var grey = contrasted.GetPixel(10, 10);
        var red = contrasted.GetPixel(40, 10);

        Assert.True(bg.R >= 245 && bg.G >= 245 && bg.B >= 245);
        Assert.True(grey.R < 50 && grey.G < 50 && grey.B < 50, $"Expected darkened label grey < 50, got {grey.R}");
        Assert.True(red.R > grey.R + 40, $"Expected red asterisk ({red.R}) to remain lighter than label ({grey.R})");
    }

    [Fact]
    public async Task RecognizeAndDetect_LightRussianFormWithoutDarkRegions_BlursAllSensitiveFieldsAndSkipsCheckbox()
    {
        bool hasRussianOcr = OcrEngine.AvailableRecognizerLanguages.Any(l =>
            l.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase));
        if (!hasRussianOcr)
        {
            return;
        }

        using var bmp = RenderLightRussianFormCard(out var valueRects, out var nonSensitiveRects);

        var ocr = new WindowsOcrService();
        var lines = await ocr.RecognizeAsync(bmp);
        var matches = PiiDetector.Detect(lines, bmp.Size);

        string ocrDump = string.Join(" | ", lines.Select(l => l.Text));
        string matchDump = string.Join(" | ", matches.Select(m => $"{m.Category}:{m.Sample}"));

        foreach (var (fieldName, expectedRect) in valueRects)
        {
            bool covered = matches.Any(m =>
            {
                var inter = Rectangle.Intersect(m.Bounds, expectedRect);
                return inter.Width >= 10 && inter.Height >= 8;
            });

            Assert.True(covered, $"Missed PII field '{fieldName}' ({expectedRect}). OCR: [{ocrDump}] Matches: [{matchDump}]");
        }

        foreach (var (safeName, safeRect) in nonSensitiveRects)
        {
            bool wronglyCovered = matches.Any(m =>
            {
                var inter = Rectangle.Intersect(m.Bounds, safeRect);
                return inter.Width >= 10 && inter.Height >= 8;
            });

            Assert.False(wronglyCovered, $"False-positive blur on '{safeName}' ({safeRect}). Matches: [{matchDump}]");
        }
    }

    private static Bitmap RenderLightRussianFormCard(
        out List<(string Name, Rectangle ValueRect)> sensitiveFields,
        out List<(string Name, Rectangle SafeRect)> nonSensitiveFields)
    {
        var bmp = new Bitmap(620, 420, PixelFormat.Format32bppArgb);
        sensitiveFields = [];
        nonSensitiveFields = [];

        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(241, 245, 249)); // #f1f5f9

        var cardRect = new Rectangle(12, 12, 596, 396);
        using (var cardBg = new SolidBrush(Color.White))
        using (var cardBorder = new Pen(Color.FromArgb(203, 213, 225), 1f))
        {
            g.FillRectangle(cardBg, cardRect);
            g.DrawRectangle(cardBorder, cardRect);
        }

        using var headerFont = new Font("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var labelFont = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var valueFont = new Font("Segoe UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var headerBrush = new SolidBrush(Color.FromArgb(15, 23, 42));
        using var labelBrush = new SolidBrush(Color.FromArgb(100, 116, 139)); // #64748b
        using var asteriskBrush = new SolidBrush(Color.FromArgb(239, 68, 68)); // #ef4444
        using var borderPen = new Pen(Color.FromArgb(203, 213, 225), 1f);
        using var whiteBrush = new SolidBrush(Color.White);

        g.DrawString("Карточка клиента", headerFont, headerBrush, 28, 28);

        var fields = new (string Label, bool Required, string Value, bool IsSensitive)[]
        {
            ("Тип профиля", true, "Базовый тариф", false),
            ("Фамилия", true, "Иванов", true),
            ("Имя", true, "Алексей", true),
            ("Отчество", false, "Петрович", true),
            ("Дата рождения", false, "01.02.1990", true),
            ("ИНН", false, "000000000184", true),
            ("СНИЛС", false, "001001001 12", true),
            ("Серия документа", true, "4512", true),
            ("Номер документа", true, "654321", true),
            ("Мобильный телефон", false, "+79990001122", true),
            ("Электронный адрес", false, "qa.user@example.org", true),
            ("Клиент", false, "Волкова А.В.", true)
        };

        const int startX = 28;
        const int startY = 64;
        const int colWidth = 180;
        const int colGap = 12;
        const int rowHeight = 72;

        for (int i = 0; i < fields.Length; i++)
        {
            int col = i % 3;
            int row = i / 3;
            int x = startX + col * (colWidth + colGap);
            int y = startY + row * rowHeight;

            var f = fields[i];
            g.DrawString(f.Label, labelFont, labelBrush, x, y);
            if (f.Required)
            {
                var labelSize = g.MeasureString(f.Label, labelFont, 500, StringFormat.GenericTypographic);
                g.DrawString("*", labelFont, asteriskBrush, x + labelSize.Width + 1f, y);
            }

            var inputRect = new Rectangle(x, y + 18, colWidth, 33);
            g.FillRectangle(whiteBrush, inputRect);
            g.DrawRectangle(borderPen, inputRect);
            g.DrawString(f.Value, valueFont, headerBrush, x + 10, y + 25);

            var valueHitRect = new Rectangle(x + 8, y + 23, Math.Min(colWidth - 16, 95), 22);
            if (f.IsSensitive)
            {
                sensitiveFields.Add((f.Label + (f.Required ? "*" : ""), valueHitRect));
            }
            else
            {
                nonSensitiveFields.Add((f.Label, valueHitRect));
            }
        }

        // Consent checkbox row at bottom
        int cbY = startY + 4 * rowHeight + 8;
        var cbBox = new Rectangle(startX, cbY + 2, 13, 13);
        using (var cbFill = new SolidBrush(Color.FromArgb(2, 132, 199)))
        using (var checkPen = new Pen(Color.White, 1.8f))
        {
            g.FillRectangle(cbFill, cbBox);
            g.DrawLines(checkPen, [new Point(cbBox.Left + 2, cbBox.Top + 7), new Point(cbBox.Left + 5, cbBox.Top + 10), new Point(cbBox.Right - 2, cbBox.Top + 3)]);
        }

        const string consentText = "Согласие на рассылку (не должно блюриться)";
        g.DrawString(consentText, valueFont, headerBrush, startX + 20, cbY);
        nonSensitiveFields.Add(("Согласие", new Rectangle(startX + 20, cbY, 260, 20)));

        return bmp;
    }
}
