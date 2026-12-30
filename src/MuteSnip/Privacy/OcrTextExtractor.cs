using System.Drawing;

namespace MuteSnip.Privacy;

public static class OcrTextExtractor
{
    public static string ExtractReadableText(
        IReadOnlyList<OcrLineBox>? lines,
        IReadOnlyList<Rectangle>? redactedRegions = null,
        string redactionPlaceholder = "[REDACTED]")
    {
        var deduplicatedLines = ExtractDeduplicatedLines(lines);
        if (deduplicatedLines.Count == 0)
        {
            return string.Empty;
        }

        if (redactedRegions is null || redactedRegions.Count == 0)
        {
            return string.Join(Environment.NewLine, deduplicatedLines.Select(static line => line.Text));
        }

        var validRegions = new List<Rectangle>(redactedRegions.Count);
        foreach (var region in redactedRegions)
        {
            if (region.Width > 0 && region.Height > 0)
            {
                validRegions.Add(region);
            }
        }

        if (validRegions.Count == 0)
        {
            return string.Join(Environment.NewLine, deduplicatedLines.Select(static line => line.Text));
        }

        var outputLines = new List<string>(deduplicatedLines.Count);
        var wordRegionIndices = new List<int>(4);
        var activeSpanRegions = new HashSet<int>();

        foreach (var line in deduplicatedLines)
        {
            var rowTokens = new List<string>(line.Words.Count);
            activeSpanRegions.Clear();

            foreach (var word in line.Words)
            {
                CollectOverlappingRedactedRegions(word.Bounds, validRegions, wordRegionIndices);
                if (wordRegionIndices.Count > 0)
                {
                    bool sharesActiveBox = false;
                    foreach (int regionIndex in wordRegionIndices)
                    {
                        if (activeSpanRegions.Contains(regionIndex))
                        {
                            sharesActiveBox = true;
                            break;
                        }
                    }

                    if (!sharesActiveBox)
                    {
                        rowTokens.Add(redactionPlaceholder);
                        activeSpanRegions.Clear();
                    }

                    foreach (int regionIndex in wordRegionIndices)
                    {
                        activeSpanRegions.Add(regionIndex);
                    }
                }
                else
                {
                    rowTokens.Add(word.Text);
                    activeSpanRegions.Clear();
                }
            }

            if (rowTokens.Count > 0)
            {
                outputLines.Add(string.Join(" ", rowTokens));
            }
        }

        return string.Join(Environment.NewLine, outputLines);
    }

    private static void CollectOverlappingRedactedRegions(
        Rectangle wordBounds,
        IReadOnlyList<Rectangle> validRegions,
        List<int> matchingIndices)
    {
        matchingIndices.Clear();
        if (wordBounds.Width <= 0 || wordBounds.Height <= 0)
        {
            return;
        }

        int minW = Math.Min(2, wordBounds.Width);
        int minH = Math.Min(2, wordBounds.Height);
        for (int i = 0; i < validRegions.Count; i++)
        {
            var inter = Rectangle.Intersect(wordBounds, validRegions[i]);
            if (inter.Width >= minW && inter.Height >= minH)
            {
                matchingIndices.Add(i);
            }
        }
    }

    public static IReadOnlyList<OcrLineBox> ExtractDeduplicatedLines(IReadOnlyList<OcrLineBox>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return Array.Empty<OcrLineBox>();
        }

        var candidates = new List<WordCandidate>();
        foreach (var line in lines)
        {
            if (line?.Words is null)
            {
                continue;
            }

            foreach (var word in line.Words)
            {
                if (word is null || string.IsNullOrWhiteSpace(word.Text))
                {
                    continue;
                }

                if (word.Bounds.Width <= 0 || word.Bounds.Height <= 0)
                {
                    continue;
                }

                string text = word.Text.Trim();
                int score = ComputeWordQualityScore(text, word.Bounds);
                candidates.Add(new WordCandidate(text, word.Bounds, score));
            }
        }

        if (candidates.Count == 0)
        {
            return Array.Empty<OcrLineBox>();
        }

        // Highest-quality word wins when multiple OCR passes / languages overlap at the same box.
        candidates.Sort(static (a, b) =>
        {
            int byScore = b.Score.CompareTo(a.Score);
            if (byScore != 0)
            {
                return byScore;
            }

            int byTop = a.Bounds.Top.CompareTo(b.Bounds.Top);
            if (byTop != 0)
            {
                return byTop;
            }

            int byLeft = a.Bounds.Left.CompareTo(b.Bounds.Left);
            if (byLeft != 0)
            {
                return byLeft;
            }

            return StringComparer.Ordinal.Compare(a.Text, b.Text);
        });

        var accepted = new List<WordCandidate>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (OverlapsAcceptedWord(accepted, candidate.Bounds))
            {
                continue;
            }

            accepted.Add(candidate);
        }

        // Reconstruct visual rows from surviving words in reading order.
        accepted.Sort(static (a, b) =>
        {
            int byTop = a.Bounds.Top.CompareTo(b.Bounds.Top);
            if (byTop != 0)
            {
                return byTop;
            }

            return a.Bounds.Left.CompareTo(b.Bounds.Left);
        });

        var rows = new List<VisualRow>();
        foreach (var word in accepted)
        {
            double wordCenterY = word.Bounds.Top + word.Bounds.Height * 0.5;
            VisualRow? bestRow = null;
            double bestDistance = double.MaxValue;

            foreach (var row in rows)
            {
                double tolerance = Math.Max(8.0, Math.Min(word.Bounds.Height, row.AverageHeight) * 0.65);
                double distance = Math.Abs(wordCenterY - row.AverageCenterY);
                if (distance <= tolerance && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestRow = row;
                }
            }

            if (bestRow is null)
            {
                bestRow = new VisualRow();
                rows.Add(bestRow);
            }

            bestRow.Add(word);
        }

        rows.Sort(static (a, b) => a.AverageTop.CompareTo(b.AverageTop));

        var outputLines = new List<OcrLineBox>(rows.Count);
        foreach (var row in rows)
        {
            row.Words.Sort(static (a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            var words = row.Words.Select(static w => new OcrWordBox(w.Text, w.Bounds)).ToList();
            string rowText = string.Join(" ", words.Select(static w => w.Text));
            outputLines.Add(new OcrLineBox(rowText, words));
        }

        return outputLines;
    }

    private static int ComputeWordQualityScore(string text, Rectangle bounds)
    {
        int cyrillic = 0;
        int latin = 0;
        int otherLetters = 0;
        int digits = 0;

        foreach (char c in text)
        {
            if (c is >= '\u0400' and <= '\u04FF')
            {
                cyrillic++;
            }
            else if (char.IsAsciiLetter(c))
            {
                latin++;
            }
            else if (char.IsLetter(c))
            {
                otherLetters++;
            }
            else if (char.IsAsciiDigit(c))
            {
                digits++;
            }
        }

        int alnum = cyrillic + latin + otherLetters + digits;
        int score = 0;

        // Script consistency: strongly prefer clean Cyrillic or clean single-script letters over mixed-script OCR garble.
        if (cyrillic > 0 && latin == 0 && otherLetters == 0)
        {
            score += 40;
            if (digits == 0)
            {
                score += 10;
            }
        }
        else if (latin > 0 && cyrillic == 0 && otherLetters == 0)
        {
            score += 30;
            if (HasGarbledMixedCasePattern(text))
            {
                // Patterns like "oTAen" / "@HHaHCOBblM" strongly indicate misread Cyrillic from an EN pass.
                score -= 22;
            }
        }
        else if (otherLetters > 0 && cyrillic == 0)
        {
            score += 30;
        }
        else if (cyrillic > 0 && latin > 0)
        {
            score -= 25;
        }
        else if (digits > 0)
        {
            score += 20;
        }

        // High alphanumeric ratio beats noisy symbol-heavy artifacts.
        if (text.Length > 0)
        {
            score += (int)Math.Round(30.0 * alnum / text.Length);
        }

        // English OCR often misreads Cyrillic 'Ф' as '@' (e.g. "Финансовый" -> "@HHaHCOBblM").
        if (text.StartsWith('@') && HasInternalUpperAfterLower(text))
        {
            score -= 30;
        }
        else if (text.StartsWith('@') && text.Length >= 4 && cyrillic == 0)
        {
            score -= 10;
        }

        // Mild deterministic tie-breakers: longer alphanumeric content, then slightly larger box.
        score += Math.Min(20, alnum * 2);
        long area = Math.Max(1L, (long)bounds.Width * bounds.Height);
        score += (int)Math.Min(10L, area / 400L);

        return score;
    }

    private static bool HasGarbledMixedCasePattern(string text)
    {
        if (text.StartsWith('@') && HasInternalUpperAfterLower(text))
        {
            return true;
        }

        // Flag uppercase runs sandwiched between lowercase letters (e.g. "oTAen"),
        // without penalizing normal camelCase/product names like "iPhone", "GitHub", or "OpenAI".
        for (int i = 1; i + 2 < text.Length; i++)
        {
            if (char.IsAsciiLetterLower(text[i - 1])
                && char.IsAsciiLetterUpper(text[i])
                && char.IsAsciiLetterUpper(text[i + 1])
                && text.AsSpan(i + 2).IndexOfAnyInRange('a', 'z') >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasInternalUpperAfterLower(string text)
    {
        bool seenLower = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsAsciiLetterLower(c))
            {
                seenLower = true;
            }
            else if (seenLower && char.IsAsciiLetterUpper(c))
            {
                return true;
            }
        }

        return false;
    }

    private static bool OverlapsAcceptedWord(List<WordCandidate> accepted, Rectangle candidate)
    {
        long candidateArea = Math.Max(1L, (long)candidate.Width * candidate.Height);

        foreach (var existing in accepted)
        {
            var rect = existing.Bounds;
            int interLeft = Math.Max(candidate.Left, rect.Left);
            int interTop = Math.Max(candidate.Top, rect.Top);
            int interRight = Math.Min(candidate.Right, rect.Right);
            int interBottom = Math.Min(candidate.Bottom, rect.Bottom);

            int interWidth = interRight - interLeft;
            int interHeight = interBottom - interTop;
            if (interWidth <= 0 || interHeight <= 0)
            {
                continue;
            }

            long interArea = (long)interWidth * interHeight;
            long existingArea = Math.Max(1L, (long)rect.Width * rect.Height);
            long minArea = Math.Min(candidateArea, existingArea);
            if (interArea * 100 >= minArea * 45)
            {
                return true;
            }

            int minWidth = Math.Min(candidate.Width, rect.Width);
            int minHeight = Math.Min(candidate.Height, rect.Height);
            if (interWidth * 100 >= minWidth * 50 && interHeight * 100 >= minHeight * 50)
            {
                return true;
            }
        }

        return false;
    }

    private readonly record struct WordCandidate(string Text, Rectangle Bounds, int Score);

    private sealed class VisualRow
    {
        public List<WordCandidate> Words { get; } = [];
        private double _sumTop;
        private double _sumCenterY;
        private double _sumHeight;

        public double AverageTop => _sumTop / Words.Count;
        public double AverageCenterY => _sumCenterY / Words.Count;
        public double AverageHeight => _sumHeight / Words.Count;

        public void Add(WordCandidate word)
        {
            Words.Add(word);
            _sumTop += word.Bounds.Top;
            _sumCenterY += word.Bounds.Top + word.Bounds.Height * 0.5;
            _sumHeight += word.Bounds.Height;
        }
    }
}
