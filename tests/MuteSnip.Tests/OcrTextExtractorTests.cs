using System.Drawing;
using MuteSnip.Privacy;

namespace MuteSnip.Tests;

public class OcrTextExtractorTests
{
    [Fact]
    public void ExtractReadableText_EmptyInput_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, OcrTextExtractor.ExtractReadableText([]));
        Assert.Equal(string.Empty, OcrTextExtractor.ExtractReadableText(null));
    }

    [Fact]
    public void ExtractReadableText_UnorderedWords_ReconstructsReadingOrder()
    {
        var lines = new[]
        {
            new OcrLineBox("World", [new OcrWordBox("World", new Rectangle(82, 20, 52, 18))]),
            new OcrLineBox("line", [new OcrWordBox("line", new Rectangle(64, 52, 34, 18))]),
            new OcrLineBox("Hello", [new OcrWordBox("Hello", new Rectangle(20, 20, 52, 18))]),
            new OcrLineBox("Second", [new OcrWordBox("Second", new Rectangle(20, 51, 38, 18))])
        };

        string result = OcrTextExtractor.ExtractReadableText(lines);

        Assert.Equal($"Hello World{Environment.NewLine}Second line", result);
    }

    [Fact]
    public void ExtractReadableText_DuplicateMultiPassWithJitter_DeduplicatesCleanly()
    {
        var pass1 = new OcrLineBox("HTTP 502 Bad Gateway",
        [
            new OcrWordBox("HTTP", new Rectangle(20, 30, 42, 18)),
            new OcrWordBox("502", new Rectangle(68, 30, 30, 18)),
            new OcrWordBox("Bad", new Rectangle(104, 30, 32, 18)),
            new OcrWordBox("Gateway", new Rectangle(142, 30, 68, 18))
        ]);
        var pass2Jitter = new OcrLineBox("HTTP 502 Bad Gateway",
        [
            new OcrWordBox("HTTP", new Rectangle(22, 31, 42, 18)),
            new OcrWordBox("502", new Rectangle(69, 29, 31, 18)),
            new OcrWordBox("Bad", new Rectangle(105, 32, 32, 18)),
            new OcrWordBox("Gateway", new Rectangle(143, 30, 67, 18))
        ]);

        string result = OcrTextExtractor.ExtractReadableText([pass1, pass2Jitter]);

        Assert.Equal("HTTP 502 Bad Gateway", result);
    }

    [Fact]
    public void ExtractReadableText_MultiLanguageOverlap_PrefersCleanCyrillicOverGarbledEnglish()
    {
        var ruLine = new OcrLineBox("Финансовый отдел",
        [
            new OcrWordBox("Финансовый", new Rectangle(24, 48, 108, 18)),
            new OcrWordBox("отдел", new Rectangle(138, 48, 48, 18))
        ]);
        var enGarbled = new OcrLineBox("@HHaHCOBblM oTAen",
        [
            new OcrWordBox("@HHaHCOBblM", new Rectangle(24, 48, 108, 18)),
            new OcrWordBox("oTAen", new Rectangle(138, 48, 48, 18))
        ]);

        string result = OcrTextExtractor.ExtractReadableText([enGarbled, ruLine]);

        Assert.Equal("Финансовый отдел", result);
    }

    [Fact]
    public void ExtractReadableText_MixedCyrillicAndEnglishErrorLine_PreservesFullLine()
    {
        var line = new OcrLineBox("Ошибка HTTP 502 Bad Gateway",
        [
            new OcrWordBox("Ошибка", new Rectangle(16, 40, 62, 18)),
            new OcrWordBox("HTTP", new Rectangle(86, 40, 44, 18)),
            new OcrWordBox("502", new Rectangle(138, 40, 32, 18)),
            new OcrWordBox("Bad", new Rectangle(178, 40, 32, 18)),
            new OcrWordBox("Gateway", new Rectangle(218, 40, 72, 18))
        ]);

        string result = OcrTextExtractor.ExtractReadableText([line]);

        Assert.Equal("Ошибка HTTP 502 Bad Gateway", result);
    }

    [Fact]
    public void ExtractReadableText_AccentedLatinAndCamelCase_NotPenalizedAsGarble()
    {
        var clean = new OcrLineBox("GitHub OpenAI café",
        [
            new OcrWordBox("GitHub", new Rectangle(20, 20, 56, 18)),
            new OcrWordBox("OpenAI", new Rectangle(84, 20, 62, 18)),
            new OcrWordBox("café", new Rectangle(154, 20, 40, 18))
        ]);
        var noisy = new OcrLineBox("G1t#ub 0p3nA! c@f?",
        [
            new OcrWordBox("G1t#ub", new Rectangle(20, 20, 56, 18)),
            new OcrWordBox("0p3nA!", new Rectangle(84, 20, 62, 18)),
            new OcrWordBox("c@f?", new Rectangle(154, 20, 40, 18))
        ]);

        string result = OcrTextExtractor.ExtractReadableText([noisy, clean]);

        Assert.Equal("GitHub OpenAI café", result);
    }

    [Fact]
    public void ExtractReadableText_WithRedactedRegions_MasksBlurredWordsAndCollapsesAdjacentSpan()
    {
        var lines = new[]
        {
            new OcrLineBox("Client John Doe", [
                new OcrWordBox("Client", new Rectangle(10, 20, 50, 18)),
                new OcrWordBox("John", new Rectangle(68, 20, 42, 18)),
                new OcrWordBox("Doe", new Rectangle(116, 20, 36, 18))
            ]),
            new OcrLineBox("Email qa.demo@example.com", [
                new OcrWordBox("Email", new Rectangle(10, 50, 44, 18)),
                new OcrWordBox("qa.demo@example.com", new Rectangle(62, 50, 180, 18))
            ]),
            new OcrLineBox("Status Active", [
                new OcrWordBox("Status", new Rectangle(10, 80, 50, 18)),
                new OcrWordBox("Active", new Rectangle(68, 80, 50, 18))
            ])
        };

        var blurredRegions = new[]
        {
            new Rectangle(64, 16, 94, 26),   // covers "John" and "Doe"
            new Rectangle(60, 46, 186, 26)   // covers "qa.demo@example.com"
        };

        string result = OcrTextExtractor.ExtractReadableText(lines, blurredRegions);

        Assert.Equal(
            $"Client [REDACTED]{Environment.NewLine}Email [REDACTED]{Environment.NewLine}Status Active",
            result);
    }
}
