using System.Text.RegularExpressions;
using MuteSnip.Configuration;

namespace MuteSnip.Privacy;

public sealed record CompiledCustomRegexRule(
    string Name,
    string Category,
    Regex Regex,
    string? GroupName);

public sealed class CompiledCustomPiiRules
{
    public const int MaxPatternLength = 512;
    public const int MaxInputLength = 4096;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(150);

    public static CompiledCustomPiiRules Empty { get; } = new(
        [],
        [],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        []);

    public IReadOnlyList<CompiledCustomRegexRule> RegexRules { get; }
    public IReadOnlyList<Regex> AllowlistRegexes { get; }
    public IReadOnlyDictionary<string, string> FieldLabels { get; }
    public IReadOnlySet<string> TableColumnLabels { get; }
    public IReadOnlySet<string> IgnoredLabels { get; }
    public IReadOnlyList<string> Warnings { get; }

    public bool IsEmpty =>
        RegexRules.Count == 0
        && AllowlistRegexes.Count == 0
        && FieldLabels.Count == 0
        && IgnoredLabels.Count == 0;

    private CompiledCustomPiiRules(
        IReadOnlyList<CompiledCustomRegexRule> regexRules,
        IReadOnlyList<Regex> allowlistRegexes,
        IReadOnlyDictionary<string, string> fieldLabels,
        IReadOnlySet<string> tableColumnLabels,
        IReadOnlySet<string> ignoredLabels,
        IReadOnlyList<string> warnings)
    {
        RegexRules = regexRules;
        AllowlistRegexes = allowlistRegexes;
        FieldLabels = fieldLabels;
        TableColumnLabels = tableColumnLabels;
        IgnoredLabels = ignoredLabels;
        Warnings = warnings;
    }

    public static CompiledCustomPiiRules Compile(CustomPiiRulesConfig? config)
    {
        if (config is null)
        {
            return Empty;
        }

        var regexRules = new List<CompiledCustomRegexRule>();
        var allowlistRegexes = new List<Regex>();
        var fieldLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tableColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ignoredLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();

        if (config.RegexPatterns is not null)
        {
            for (int i = 0; i < config.RegexPatterns.Count; i++)
            {
                var rule = config.RegexPatterns[i];
                if (rule is null || string.IsNullOrWhiteSpace(rule.Pattern))
                {
                    continue;
                }

                string ruleName = string.IsNullOrWhiteSpace(rule.Name) ? $"CustomRule#{i + 1}" : rule.Name.Trim();
                string category = string.IsNullOrWhiteSpace(rule.Category) ? "Custom PII" : rule.Category.Trim();

                if (rule.Pattern.Length > MaxPatternLength)
                {
                    warnings.Add($"Skipped regex rule '{ruleName}': pattern exceeds {MaxPatternLength} characters.");
                    continue;
                }

                var compiled = TryCompileSafeRegex(rule.Pattern, rule.IgnoreCase, ruleName, warnings);
                if (compiled is null)
                {
                    continue;
                }

                string? groupName = string.IsNullOrWhiteSpace(rule.GroupName) ? null : rule.GroupName.Trim();
                if (groupName is not null && compiled.GroupNumberFromName(groupName) < 0)
                {
                    warnings.Add($"Skipped regex rule '{ruleName}': capture group '{groupName}' does not exist in pattern.");
                    continue;
                }

                regexRules.Add(new CompiledCustomRegexRule(ruleName, category, compiled, groupName));
            }
        }

        if (config.AllowlistPatterns is not null)
        {
            for (int i = 0; i < config.AllowlistPatterns.Count; i++)
            {
                string? pattern = config.AllowlistPatterns[i];
                if (string.IsNullOrWhiteSpace(pattern))
                {
                    continue;
                }

                string label = $"Allowlist#{i + 1}";
                if (pattern.Length > MaxPatternLength)
                {
                    warnings.Add($"Skipped allowlist pattern '{label}': exceeds {MaxPatternLength} characters.");
                    continue;
                }

                var compiled = TryCompileSafeRegex(pattern, ignoreCase: true, label, warnings);
                if (compiled is not null)
                {
                    allowlistRegexes.Add(compiled);
                }
            }
        }

        if (config.FieldLabels is not null)
        {
            foreach (var entry in config.FieldLabels)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Label))
                {
                    continue;
                }

                string normalized = PiiDetector.NormalizeLabel(entry.Label);
                if (string.IsNullOrWhiteSpace(normalized))
                {
                    continue;
                }

                string category = string.IsNullOrWhiteSpace(entry.Category) ? "Custom PII" : entry.Category.Trim();
                fieldLabels[normalized] = category;
                if (entry.IsTableColumn)
                {
                    tableColumns.Add(normalized);
                }
            }
        }

        if (config.IgnoreLabels is not null)
        {
            foreach (string? rawLabel in config.IgnoreLabels)
            {
                if (string.IsNullOrWhiteSpace(rawLabel))
                {
                    continue;
                }

                string normalized = PiiDetector.NormalizeLabel(rawLabel);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    ignoredLabels.Add(normalized);
                }
            }
        }

        if (regexRules.Count == 0
            && allowlistRegexes.Count == 0
            && fieldLabels.Count == 0
            && ignoredLabels.Count == 0
            && warnings.Count == 0)
        {
            return Empty;
        }

        return new CompiledCustomPiiRules(
            regexRules,
            allowlistRegexes,
            fieldLabels,
            tableColumns,
            ignoredLabels,
            warnings);
    }

    public bool IsAllowlisted(string sample)
    {
        if (AllowlistRegexes.Count == 0 || string.IsNullOrWhiteSpace(sample))
        {
            return false;
        }

        string input = sample.Length > MaxInputLength ? sample[..MaxInputLength] : sample;
        foreach (var regex in AllowlistRegexes)
        {
            try
            {
                if (regex.IsMatch(input))
                {
                    return true;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // Fail-closed: if allowlist regex times out, do NOT suppress redaction.
            }
        }

        return false;
    }

    public bool IsIgnoredLabel(string normalizedLabel) =>
        IgnoredLabels.Count > 0 && IgnoredLabels.Contains(normalizedLabel);

    public bool TryGetFieldLabelCategory(string normalizedLabel, out string category)
    {
        if (FieldLabels.Count > 0 && FieldLabels.TryGetValue(normalizedLabel, out string? found))
        {
            category = found;
            return true;
        }

        category = string.Empty;
        return false;
    }

    public bool ContainsFieldLabel(string normalizedLabel) =>
        FieldLabels.Count > 0 && FieldLabels.ContainsKey(normalizedLabel);

    public bool IsTableColumnLabel(string normalizedLabel) =>
        TableColumnLabels.Count > 0 && TableColumnLabels.Contains(normalizedLabel);

    private static Regex? TryCompileSafeRegex(
        string pattern,
        bool ignoreCase,
        string ruleLabel,
        List<string> warnings)
    {
        var baseOptions = RegexOptions.CultureInvariant;
        if (ignoreCase)
        {
            baseOptions |= RegexOptions.IgnoreCase;
        }

        try
        {
            // Prefer NonBacktracking to eliminate catastrophic backtracking (ReDoS).
            return new Regex(pattern, baseOptions | RegexOptions.NonBacktracking, RegexTimeout);
        }
        catch (NotSupportedException)
        {
            // Pattern uses lookarounds or backreferences unsupported by NonBacktracking;
            // fall back to standard engine with strict matchTimeout.
            try
            {
                warnings.Add($"Regex rule '{ruleLabel}' uses features unsupported by NonBacktracking; running with {RegexTimeout.TotalMilliseconds:0}ms timeout fallback.");
                return new Regex(pattern, baseOptions, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                warnings.Add($"Skipped invalid regex rule '{ruleLabel}': {ex.Message}");
                return null;
            }
        }
        catch (ArgumentException ex)
        {
            warnings.Add($"Skipped invalid regex rule '{ruleLabel}': {ex.Message}");
            return null;
        }
    }
}
