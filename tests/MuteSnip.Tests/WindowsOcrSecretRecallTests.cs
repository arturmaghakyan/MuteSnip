using System.Drawing;
using MuteSnip.Privacy;
using Windows.Media.Ocr;

namespace MuteSnip.Tests;

public class WindowsOcrSecretRecallTests
{
    [Fact]
    public async Task RecognizeAndDetect_SparsePngWithGenericApiKeyAssignment_RedactsKey()
    {
        bool hasEnglishOcr = OcrEngine.AvailableRecognizerLanguages.Any(l =>
            l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (!hasEnglishOcr)
        {
            return;
        }

        string fixture = Path.Combine(AppContext.BaseDirectory, "TestData", "bug001-api-key.png");
        using var bitmap = new Bitmap(fixture);
        var lines = await new WindowsOcrService().RecognizeAsync(bitmap);
        var matches = PiiDetector.Detect(lines, bitmap.Size);

        string ocrDump = string.Join(" | ", lines.Select(l => l.Text));
        string matchDump = string.Join(" | ", matches.Select(m => $"{m.Category}:{m.Sample}"));

        var keyMatch = Assert.Single(matches, m => m.Category == "API Key");
        Assert.Contains("sk-test-MuteSnip", keyMatch.Sample);
        Assert.True(
            keyMatch.Bounds.Width >= 300,
            $"Expected the API-key redaction to span the value, got {keyMatch.Bounds}. OCR: [{ocrDump}] Matches: [{matchDump}]");
        Assert.Contains(matches, m => m.Category == "Email");
    }
}
