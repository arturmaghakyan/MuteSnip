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

    [Fact]
    public void ExtractReadableText_SeparateDisjointBoxesOnSameRow_EmitsOnePlaceholderPerBox()
    {
        // Three adjacent table cells (last name, first name, email) blurred by three separate
        // 4px-padded boxes whose padding edges touch in the gaps between the words.
        var lines = new[]
        {
            new OcrLineBox("Smith Alice qa.user@example.org", [
                new OcrWordBox("Smith", new Rectangle(10, 20, 50, 18)),                  // 10..60
                new OcrWordBox("Alice", new Rectangle(68, 20, 46, 18)),                   // 68..114
                new OcrWordBox("qa.user@example.org", new Rectangle(122, 20, 160, 18))    // 122..282
            ])
        };

        var blurredRegions = new[]
        {
            new Rectangle(6, 16, 58, 26),    // 6..64   -> "Smith" padded
            new Rectangle(64, 16, 54, 26),   // 64..118 -> "Alice" padded (touches previous box)
            new Rectangle(118, 16, 168, 26)  // 118..286 -> email padded (touches previous box)
        };

        string result = OcrTextExtractor.ExtractReadableText(lines, blurredRegions);

        Assert.Equal("[REDACTED] [REDACTED] [REDACTED]", result);
    }

    [Fact]
    public void ExtractReadableText_DisjointMultiWordCellAndSingleWordCell_EmitOnePlaceholderPerCell()
    {
        var lines = new[]
        {
            new OcrLineBox("Alice Smith qa.user@example.org", [
                new OcrWordBox("Alice", new Rectangle(10, 20, 46, 18)),                   // 10..56
                new OcrWordBox("Smith", new Rectangle(64, 20, 50, 18)),                   // 64..114
                new OcrWordBox("qa.user@example.org", new Rectangle(122, 20, 160, 18))    // 122..282
            ])
        };

        var blurredRegions = new[]
        {
            new Rectangle(6, 16, 112, 26),   // 6..118  -> covers the two-word cell "Alice Smith"
            new Rectangle(118, 16, 168, 26)  // 118..286 -> covers the single-word cell (touches previous box)
        };

        string result = OcrTextExtractor.ExtractReadableText(lines, blurredRegions);

        Assert.Equal("[REDACTED] [REDACTED]", result);
    }

    [Fact]
    public void ExtractReadableText_OverlappingBoxesSharingBridgeWord_CollapseIntoOnePlaceholderAndIgnoreInvalidRegions()
    {
        var lines = new[]
        {
            new OcrLineBox("Client John Doe", [
                new OcrWordBox("Client", new Rectangle(10, 20, 50, 18)),  // 10..60
                new OcrWordBox("John", new Rectangle(68, 20, 42, 18)),    // 68..110
                new OcrWordBox("Doe", new Rectangle(118, 20, 36, 18))     // 118..154
            ])
        };

        var blurredRegions = new[]
        {
            new Rectangle(66, 16, 30, 26),    // 66..96   -> overlaps "John" only
            new Rectangle(80, 16, 78, 26),    // 80..158  -> overlaps "John" (bridge word) and "Doe"
            new Rectangle(0, 0, 0, 20),       // zero width -> ignored
            new Rectangle(40, 20, -10, 18)    // negative width -> ignored
        };

        string result = OcrTextExtractor.ExtractReadableText(lines, blurredRegions);

        Assert.Equal("Client [REDACTED]", result);

        // Full 3-word chain word1(A-only) -> word2(A+B bridge) -> word3(B-only) where boxes A and B
        // are geometrically disjoint and connected solely through the wide middle word.
        var threeWordBridgeLine = new[]
        {
            new OcrLineBox("Alpha BridgeWord Omega", [
                new OcrWordBox("Alpha", new Rectangle(10, 20, 40, 18)),       // 10..50  (A only)
                new OcrWordBox("BridgeWord", new Rectangle(56, 20, 90, 18)),  // 56..146 (A and B)
                new OcrWordBox("Omega", new Rectangle(152, 20, 48, 18))       // 152..200 (B only)
            ])
        };
        var disjointBoxesLinkedByBridgeWord = new[]
        {
            new Rectangle(8, 16, 60, 26),     // 8..68   -> covers "Alpha" and left part of "BridgeWord"
            new Rectangle(130, 16, 74, 26)    // 130..204 -> disjoint from box A; covers right part of "BridgeWord" and "Omega"
        };

        Assert.Equal("[REDACTED]", OcrTextExtractor.ExtractReadableText(threeWordBridgeLine, disjointBoxesLinkedByBridgeWord));

        // Unredacted middle word resets activeSpanRegions even if both outer words share the same wide region
        // (e.g., middle word shifted vertically outside the region) or separate regions.
        var splitSpanLine = new[]
        {
            new OcrLineBox("LeftToken VisibleMiddle RightToken", [
                new OcrWordBox("LeftToken", new Rectangle(10, 20, 60, 18)),
                new OcrWordBox("VisibleMiddle", new Rectangle(80, 20, 80, 18)),
                new OcrWordBox("RightToken", new Rectangle(170, 20, 64, 18))
            ])
        };
        var outerBoxes = new[]
        {
            new Rectangle(8, 16, 64, 26),
            new Rectangle(168, 16, 68, 26)
        };

        Assert.Equal("[REDACTED] VisibleMiddle [REDACTED]", OcrTextExtractor.ExtractReadableText(splitSpanLine, outerBoxes));

        // When every supplied region is degenerate, the plain text must survive untouched.
        string resultWithOnlyInvalidRegions = OcrTextExtractor.ExtractReadableText(
            lines,
            [new Rectangle(10, 10, 0, 0), new Rectangle(10, 10, -5, 20)]);

        Assert.Equal("Client John Doe", resultWithOnlyInvalidRegions);
    }

    [Fact]
    public void ExtractReadableText_NarrowOnePixelGlyphInsideBlurBox_IsRedacted()
    {
        var lines = new[]
        {
            new OcrLineBox("ID | 42", [
                new OcrWordBox("ID", new Rectangle(10, 20, 20, 18)),
                new OcrWordBox("|", new Rectangle(40, 20, 1, 18)),
                new OcrWordBox("42", new Rectangle(48, 20, 24, 18))
            ])
        };

        var blurredRegions = new[] { new Rectangle(36, 16, 40, 26) };
        string result = OcrTextExtractor.ExtractReadableText(lines, blurredRegions);

        Assert.Equal("ID [REDACTED]", result);
    }
}
