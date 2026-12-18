using System.Text;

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
}
