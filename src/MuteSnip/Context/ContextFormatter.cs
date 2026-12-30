using System.Text;
using MuteSnip.Evidence;

namespace MuteSnip.Context;

public static class ContextFormatter
{
    public static (string PrimaryLine, string? SecondaryLine) FormatFooterLines(QaContext context)
    {
        var primaryParts = new List<string>
        {
            context.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")
        };

        if (!string.IsNullOrWhiteSpace(context.SelectionLabel))
        {
            primaryParts.Add(context.SelectionLabel);
        }

        if (!string.IsNullOrWhiteSpace(context.OsVersion))
        {
            primaryParts.Add(context.OsVersion);
        }

        primaryParts.Add(context.ScreenLabel);

        var secondaryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(context.AppLabel))
        {
            secondaryParts.Add(context.AppLabel);
        }

        if (!string.IsNullOrWhiteSpace(context.BrowserUrl))
        {
            secondaryParts.Add(context.BrowserUrl);
        }
        else if (!string.IsNullOrWhiteSpace(context.WindowTitle))
        {
            secondaryParts.Add(context.WindowTitle);
        }

        string primaryLine = string.Join("  |  ", primaryParts);
        string? secondaryLine = secondaryParts.Count > 0
            ? string.Join("  |  ", secondaryParts)
            : null;

        return (primaryLine, secondaryLine);
    }

    public static string FormatTooltipSummary(QaContext context)
    {
        var (primary, secondary) = FormatFooterLines(context);
        return string.IsNullOrWhiteSpace(secondary)
            ? primary
            : $"{primary}\n{secondary}";
    }

    public static string FormatMarkdown(QaContext context, string? screenshotFileName = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("### Environment");
        sb.AppendLine($"- **Timestamp:** {context.Timestamp:yyyy-MM-dd HH:mm:ss}");

        if (!string.IsNullOrWhiteSpace(context.OsVersion))
        {
            sb.AppendLine($"- **OS:** {context.OsVersion}");
        }

        if (!string.IsNullOrWhiteSpace(context.AppLabel))
        {
            sb.AppendLine($"- **App:** {context.AppLabel}");
        }

        if (!string.IsNullOrWhiteSpace(context.WindowTitle))
        {
            sb.AppendLine($"- **Window:** {context.WindowTitle}");
        }

        if (!string.IsNullOrWhiteSpace(context.BrowserUrl))
        {
            sb.AppendLine($"- **URL:** {context.BrowserUrl}");
        }

        sb.AppendLine($"- **Screen:** {context.ScreenLabel}");

        if (!string.IsNullOrWhiteSpace(context.SelectionLabel))
        {
            sb.AppendLine($"- **Capture:** {context.SelectionLabel}");
        }

        if (!string.IsNullOrWhiteSpace(screenshotFileName))
        {
            sb.AppendLine($"- **Screenshot:** `{screenshotFileName}`");
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatEvidenceMarkdown(IReadOnlyList<EvidenceStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0)
        {
            return string.Empty;
        }

        var first = steps[0].Context;
        var sb = new StringBuilder();
        sb.AppendLine("## QA Evidence Report");
        sb.AppendLine();
        sb.AppendLine("### Environment");
        sb.AppendLine($"- **Started:** {first.Timestamp:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **Steps:** {steps.Count}");

        if (!string.IsNullOrWhiteSpace(first.OsVersion))
        {
            sb.AppendLine($"- **OS:** {EscapeMarkdownInlineText(first.OsVersion)}");
        }

        if (!string.IsNullOrWhiteSpace(first.AppLabel))
        {
            sb.AppendLine($"- **App:** {EscapeMarkdownInlineText(first.AppLabel)}");
        }

        if (!string.IsNullOrWhiteSpace(first.WindowTitle))
        {
            sb.AppendLine($"- **Window:** {EscapeMarkdownInlineText(first.WindowTitle)}");
        }

        if (!string.IsNullOrWhiteSpace(first.BrowserUrl))
        {
            sb.AppendLine($"- **URL:** {SanitizeMarkdownUrlDisplay(first.BrowserUrl)}");
        }

        sb.AppendLine($"- **Screen:** {first.ScreenLabel}");
        sb.AppendLine();
        sb.AppendLine("### Steps");

        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var ctx = step.Context;
            sb.AppendLine();

            string rawHeading = string.IsNullOrWhiteSpace(step.Caption)
                ? $"Step {step.StepNumber}"
                : $"Step {step.StepNumber} — {step.Caption}";
            string safeHeading = string.IsNullOrWhiteSpace(step.Caption)
                ? $"Step {step.StepNumber}"
                : $"Step {step.StepNumber} — {EscapeMarkdownInlineText(step.Caption)}";
            sb.AppendLine($"#### {safeHeading}");

            string timePart = ctx.Timestamp.ToString("HH:mm:ss");
            if (i > 0)
            {
                var elapsed = ctx.Timestamp - first.Timestamp;
                if (elapsed >= TimeSpan.FromSeconds(1))
                {
                    int totalSeconds = (int)Math.Round(elapsed.TotalSeconds);
                    string deltaLabel = totalSeconds >= 60
                        ? $"+{totalSeconds / 60}m {totalSeconds % 60}s"
                        : $"+{totalSeconds}s";
                    timePart = $"{timePart} ({deltaLabel})";
                }
            }

            string captureSize = step.Width > 0 && step.Height > 0
                ? (ctx.SelectionWidth > 0 && step.Width > ctx.SelectionWidth
                    ? $"{step.Width}x{step.Height} px (2×)"
                    : $"{step.Width}x{step.Height} px")
                : (!string.IsNullOrWhiteSpace(ctx.SelectionLabel)
                    ? ctx.SelectionLabel
                    : $"{step.Width}x{step.Height} px");
            sb.AppendLine($"- **Time:** {timePart}  |  **Capture:** {captureSize}");

            if (i > 0)
            {
                var prev = steps[i - 1].Context;
                if (!string.Equals(ctx.AppLabel, prev.AppLabel, StringComparison.Ordinal))
                {
                    string appDisplay = string.IsNullOrWhiteSpace(ctx.AppLabel)
                        ? "*(none)*"
                        : EscapeMarkdownInlineText(ctx.AppLabel);
                    sb.AppendLine($"- **App:** {appDisplay}");
                }

                if (!string.Equals(ctx.WindowTitle, prev.WindowTitle, StringComparison.Ordinal))
                {
                    string windowDisplay = string.IsNullOrWhiteSpace(ctx.WindowTitle)
                        ? "*(none)*"
                        : EscapeMarkdownInlineText(ctx.WindowTitle);
                    sb.AppendLine($"- **Window:** {windowDisplay}");
                }

                if (!string.Equals(ctx.BrowserUrl, prev.BrowserUrl, StringComparison.Ordinal))
                {
                    string urlDisplay = string.IsNullOrWhiteSpace(ctx.BrowserUrl)
                        ? "*(none)*"
                        : SanitizeMarkdownUrlDisplay(ctx.BrowserUrl);
                    sb.AppendLine($"- **URL:** {urlDisplay}");
                }

                if (!string.Equals(ctx.ScreenLabel, prev.ScreenLabel, StringComparison.Ordinal))
                {
                    sb.AppendLine($"- **Screen:** {EscapeMarkdownInlineText(ctx.ScreenLabel)}");
                }
            }

            string altText = SanitizeMarkdownAltText(rawHeading);
            sb.AppendLine($"- ![{altText}]({step.FileName})");
        }

        return sb.ToString().TrimEnd();
    }

    private static string EscapeMarkdownInlineText(string raw)
    {
        var sb = new StringBuilder(raw.Length + 8);
        foreach (char ch in raw)
        {
            switch (ch)
            {
                case '\\':
                case '<':
                case '>':
                case '[':
                case ']':
                case '*':
                case '_':
                case '`':
                    sb.Append('\\').Append(ch);
                    break;
                case '\r':
                case '\n':
                case '\t':
                    sb.Append(' ');
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }

    private static string SanitizeMarkdownUrlDisplay(string url)
    {
        return url.Trim()
            .Replace("<", "%3C", StringComparison.Ordinal)
            .Replace(">", "%3E", StringComparison.Ordinal)
            .Replace("[", "%5B", StringComparison.Ordinal)
            .Replace("]", "%5D", StringComparison.Ordinal);
    }

    private static string SanitizeMarkdownAltText(string raw)
    {
        return raw.Replace("\r", " ", StringComparison.Ordinal)
                  .Replace("\n", " ", StringComparison.Ordinal)
                  .Replace("\t", " ", StringComparison.Ordinal)
                  .Replace("\\", "\\\\", StringComparison.Ordinal)
                  .Replace("[", "(", StringComparison.Ordinal)
                  .Replace("]", ")", StringComparison.Ordinal)
                  .Replace("<", "(", StringComparison.Ordinal)
                  .Replace(">", ")", StringComparison.Ordinal);
    }
}
