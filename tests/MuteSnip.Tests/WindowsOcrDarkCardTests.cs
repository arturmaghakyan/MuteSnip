using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using MuteSnip.Privacy;
using Windows.Media.Ocr;

namespace MuteSnip.Tests;

public class WindowsOcrDarkCardTests
{
    [Fact]
    public async Task RecognizeAndDetect_DarkApiCard_BlursMaskedSecretsAndSkipsSafeFields()
    {
        bool hasRussianOcr = OcrEngine.AvailableRecognizerLanguages.Any(l =>
            l.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase));
        bool hasEnglishOcr = OcrEngine.AvailableRecognizerLanguages.Any(l =>
            l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (!hasRussianOcr || !hasEnglishOcr)
        {
            return;
        }

        using var bmp = RenderDarkApiCard(out var sensitiveFields, out var safeFields);

        var ocr = new WindowsOcrService();
        var lines = await ocr.RecognizeAsync(bmp);
        var matches = PiiDetector.Detect(lines, bmp.Size);

        string ocrDump = string.Join(" | ", lines.Select(l => l.Text));
        string matchDump = string.Join(" | ", matches.Select(m => $"{m.Category}:{m.Sample}"));

        foreach (var (fieldName, expectedRect) in sensitiveFields)
        {
            bool covered = matches.Any(m =>
            {
                var inter = Rectangle.Intersect(m.Bounds, expectedRect);
                return inter.Width >= 10 && inter.Height >= 8;
            });

            Assert.True(covered, $"Missed PII field '{fieldName}' ({expectedRect}). OCR: [{ocrDump}] Matches: [{matchDump}]");
        }

        foreach (var (fieldName, safeRect) in safeFields)
        {
            bool wronglyCovered = matches.Any(m =>
            {
                var inter = Rectangle.Intersect(m.Bounds, safeRect);
                return inter.Width >= 10 && inter.Height >= 8;
            });

            Assert.False(wronglyCovered, $"False-positive blur on '{fieldName}' ({safeRect}). OCR: [{ocrDump}] Matches: [{matchDump}]");
        }
    }

    private static Bitmap RenderDarkApiCard(
        out List<(string Name, Rectangle ValueRect)> sensitiveFields,
        out List<(string Name, Rectangle ValueRect)> safeFields)
    {
        var bmp = new Bitmap(640, 320, PixelFormat.Format32bppArgb);
        sensitiveFields = [];
        safeFields = [];

        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(15, 23, 42)); // #0f172a

        var cardRect = new Rectangle(12, 12, 616, 296);
        using (var cardBg = new SolidBrush(Color.FromArgb(30, 41, 59)))       // #1e293b
        using (var cardBorder = new Pen(Color.FromArgb(51, 65, 85), 1f))      // #334155
        {
            g.FillRectangle(cardBg, cardRect);
            g.DrawRectangle(cardBorder, cardRect);
        }

        using var titleFont = new Font("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var labelFont = new Font("Segoe UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var valueFont = new Font("Segoe UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleBrush = new SolidBrush(Color.FromArgb(248, 250, 252)); // #f8fafc
        using var labelBrush = new SolidBrush(Color.FromArgb(148, 163, 184)); // #94a3b8
        using var inputBg = new SolidBrush(Color.FromArgb(15, 23, 42));       // #0f172a
        using var inputBorder = new Pen(Color.FromArgb(51, 65, 85), 1f);      // #334155

        g.DrawString("Настройки API", titleFont, titleBrush, 28, 26);

        // Masked tails use digits so OCR does not substitute Cyrillic look-alike letters for
        // the truncated secret suffix (e.g. "9f3c" -> "9Вс").
        var fields = new (string Label, string Value, bool IsSensitive)[]
        {
            ("Ключ API (?)", "sk-ab12......9347", true),
            ("Статус", "Активен", false),
            ("Токен доступа", "ghp_ab12......9018", true),
            ("Окружение", "Production", false)
        };

        const int startX = 28;
        const int startY = 76;
        const int colWidth = 282;
        const int colGap = 24;
        const int rowHeight = 116;

        for (int i = 0; i < fields.Length; i++)
        {
            int col = i % 2;
            int row = i / 2;
            int x = startX + col * (colWidth + colGap);
            int y = startY + row * rowHeight;

            var f = fields[i];
            g.DrawString(f.Label, labelFont, labelBrush, x, y);

            var inputRect = new Rectangle(x, y + 22, colWidth, 38);
            g.FillRectangle(inputBg, inputRect);
            g.DrawRectangle(inputBorder, inputRect);
            g.DrawString(f.Value, valueFont, titleBrush, x + 12, y + 31);

            var valueHitRect = new Rectangle(x + 10, y + 29, Math.Min(colWidth - 20, 175), 24);
            if (f.IsSensitive)
            {
                sensitiveFields.Add((f.Label, valueHitRect));
            }
            else
            {
                safeFields.Add((f.Label, valueHitRect));
            }
        }

        return bmp;
    }
}
