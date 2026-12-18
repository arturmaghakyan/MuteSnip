using System.Drawing;
using MuteSnip.Configuration;
using MuteSnip.Privacy;
using Xunit;

namespace MuteSnip.Tests;

public class CustomPiiRulesTests
{
    private static OcrLineBox Line(string text, int x = 0, int y = 0)
    {
        int cursor = x;
        var words = new List<OcrWordBox>();
        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int width = Math.Max(1, token.Length * 10);
            words.Add(new OcrWordBox(token, new Rectangle(cursor, y, width, 20)));
            cursor += width + 10;
        }

        return new OcrLineBox(text, words);
    }

    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---------------------------------------------------------------------
    // 1. Custom regex: default case-insensitive and explicit case-sensitive.
    // ---------------------------------------------------------------------

    [Fact]
    public void CustomRegex_CaseInsensitiveByDefault_MatchesDifferingCase()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule { Name = "Emp", Pattern = "EMP-\\d{5}", Category = "EmployeeId" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var matches = PiiDetector.Detect(new[] { Line("emp-12345") }, customRules: rules);

        Assert.Contains(matches, m => m.Category == "EmployeeId" && m.Sample == "emp-12345");
    }

    [Fact]
    public void CustomRegex_CaseSensitiveWhenIgnoreCaseFalse_RespectsCasing()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule { Name = "Emp", Pattern = "EMP-\\d{5}", Category = "EmployeeId", IgnoreCase = false }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);

        var lower = PiiDetector.Detect(new[] { Line("emp-12345") }, customRules: rules);
        Assert.DoesNotContain(lower, m => m.Category == "EmployeeId");

        var exact = PiiDetector.Detect(new[] { Line("EMP-12345") }, customRules: rules);
        Assert.Contains(exact, m => m.Category == "EmployeeId" && m.Sample == "EMP-12345");
    }

    // ---------------------------------------------------------------------
    // 2. Named capture group: only the group value is reported.
    // ---------------------------------------------------------------------

    [Fact]
    public void CustomRegex_NamedGroup_ReportsOnlyGroupValue()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule
                {
                    Name = "Token",
                    Pattern = "TOKEN:(?<val>\\d{6})",
                    Category = "TokenCat",
                    GroupName = "val"
                }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var matches = PiiDetector.Detect(new[] { Line("TOKEN:123456") }, customRules: rules);

        Assert.Contains(matches, m => m.Category == "TokenCat" && m.Sample == "123456");
        Assert.DoesNotContain(matches, m => m.Sample.Contains("TOKEN"));
    }

    // ---------------------------------------------------------------------
    // 3. Invalid / oversized patterns and missing groups are skipped safely.
    // ---------------------------------------------------------------------

    [Fact]
    public void Compile_InvalidOversizedAndMissingGroup_AreSkippedWithWarnings()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule { Name = "Broken", Pattern = "[unclosed(" },
                new CustomPiiRegexRule { Name = "TooLong", Pattern = new string('a', CompiledCustomPiiRules.MaxPatternLength + 1) },
                new CustomPiiRegexRule { Name = "NoGroup", Pattern = "(?<x>\\d{4})", GroupName = "missing" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);

        Assert.Empty(rules.RegexRules);
        Assert.True(rules.Warnings.Count >= 3, $"Expected at least 3 warnings, got {rules.Warnings.Count}");
    }

    // ---------------------------------------------------------------------
    // 4. Lookaround pattern falls back from NonBacktracking but still works.
    // ---------------------------------------------------------------------

    [Fact]
    public void Compile_LookaroundPattern_FallsBackWithWarningAndStillMatches()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule { Name = "Lookaround", Pattern = "(?<=ID:)\\d{6}", Category = "Id" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);

        Assert.Single(rules.RegexRules);
        Assert.Contains(rules.Warnings, w => w.Contains("NonBacktracking", StringComparison.OrdinalIgnoreCase));
        Assert.Matches(rules.RegexRules[0].Regex, "ID:123456");

        var matches = PiiDetector.Detect(new[] { Line("ID:123456") }, customRules: rules);
        Assert.Contains(matches, m => m.Category == "Id" && m.Sample == "123456");
    }

    // ---------------------------------------------------------------------
    // 5. Custom field labels: inline, 2D (below / right), and table columns.
    // ---------------------------------------------------------------------

    [Fact]
    public void FieldLabel_InlineLabelColonValue_RedactsValue()
    {
        var config = new CustomPiiRulesConfig
        {
            FieldLabels =
            {
                new CustomPiiFieldLabelRule { Label = "Zip", Category = "ZipCode" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var matches = PiiDetector.Detect(new[] { Line("Zip: Qwerty42") }, customRules: rules);

        Assert.Contains(matches, m => m.Category == "ZipCode" && m.Sample.Contains("Qwerty42"));
    }

    [Fact]
    public void FieldLabel_ValueBelowLabel_RedactsValue()
    {
        var config = new CustomPiiRulesConfig
        {
            FieldLabels =
            {
                new CustomPiiFieldLabelRule { Label = "Passport", Category = "Passport" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var lines = new[]
        {
            new OcrLineBox("Passport", new[] { new OcrWordBox("Passport", new Rectangle(0, 0, 80, 20)) }),
            new OcrLineBox("Qwerty42", new[] { new OcrWordBox("Qwerty42", new Rectangle(0, 40, 80, 20)) })
        };

        var matches = PiiDetector.Detect(lines, customRules: rules);

        Assert.Contains(matches, m => m.Category == "Passport" && m.Sample.Contains("Qwerty42"));
    }

    [Fact]
    public void FieldLabel_ValueToRightOfLabel_RedactsValue()
    {
        var config = new CustomPiiRulesConfig
        {
            FieldLabels =
            {
                new CustomPiiFieldLabelRule { Label = "Passport", Category = "Passport" }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var lines = new[]
        {
            new OcrLineBox(
                "Passport Qwerty42",
                new[]
                {
                    new OcrWordBox("Passport", new Rectangle(0, 0, 80, 20)),
                    new OcrWordBox("Qwerty42", new Rectangle(120, 0, 80, 20))
                })
        };

        var matches = PiiDetector.Detect(lines, customRules: rules);

        Assert.Contains(matches, m => m.Category == "Passport" && m.Sample.Contains("Qwerty42"));
    }

    [Fact]
    public void FieldLabel_TableColumn_RedactsColumnCellsButNotSiblingColumn()
    {
        var config = new CustomPiiRulesConfig
        {
            FieldLabels =
            {
                new CustomPiiFieldLabelRule { Label = "Secret", Category = "SecretCol", IsTableColumn = true }
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);
        var lines = new[]
        {
            new OcrLineBox(
                "Secret Other Status",
                new[]
                {
                    new OcrWordBox("Secret", new Rectangle(0, 0, 60, 20)),
                    new OcrWordBox("Other", new Rectangle(180, 0, 50, 20)),
                    new OcrWordBox("Status", new Rectangle(320, 0, 50, 20))
                }),
            new OcrLineBox(
                "alpha beta active",
                new[]
                {
                    new OcrWordBox("alpha", new Rectangle(0, 40, 50, 20)),
                    new OcrWordBox("beta", new Rectangle(180, 40, 40, 20)),
                    new OcrWordBox("active", new Rectangle(320, 40, 50, 20))
                }),
            new OcrLineBox(
                "gamma delta active",
                new[]
                {
                    new OcrWordBox("gamma", new Rectangle(0, 80, 50, 20)),
                    new OcrWordBox("delta", new Rectangle(180, 80, 50, 20)),
                    new OcrWordBox("active", new Rectangle(320, 80, 50, 20))
                })
        };

        var matches = PiiDetector.Detect(lines, customRules: rules);

        Assert.Contains(matches, m => m.Category == "SecretCol" && m.Sample.Contains("alpha"));
        Assert.Contains(matches, m => m.Category == "SecretCol" && m.Sample.Contains("gamma"));
        Assert.DoesNotContain(matches, m => m.Sample.Contains("beta"));
        Assert.DoesNotContain(matches, m => m.Sample.Contains("delta"));
    }

    // ---------------------------------------------------------------------
    // 6. Allowlist patterns suppress built-in and custom matches.
    // ---------------------------------------------------------------------

    [Fact]
    public void AllowlistPatterns_SuppressBuiltInAndCustomMatches_KeepOtherPii()
    {
        var config = new CustomPiiRulesConfig
        {
            RegexPatterns =
            {
                new CustomPiiRegexRule { Name = "ID", Pattern = "ID-\\d{4}", Category = "CustId" }
            },
            AllowlistPatterns =
            {
                "test@example\\.com",
                "ID-9999"
            }
        };

        var rules = CompiledCustomPiiRules.Compile(config);

        var suppressedBuiltIn = PiiDetector.Detect(new[] { Line("test@example.com") }, customRules: rules);
        Assert.DoesNotContain(suppressedBuiltIn, m => m.Sample.Contains("test@example.com"));

        var suppressedCustom = PiiDetector.Detect(new[] { Line("ID-9999") }, customRules: rules);
        Assert.DoesNotContain(suppressedCustom, m => m.Category == "CustId");

        var keptBuiltIn = PiiDetector.Detect(new[] { Line("real-user@example.com") }, customRules: rules);
        Assert.Contains(keptBuiltIn, m => m.Sample.Contains("real-user@example.com"));

        var keptCustom = PiiDetector.Detect(new[] { Line("ID-1234") }, customRules: rules);
        Assert.Contains(keptCustom, m => m.Category == "CustId" && m.Sample == "ID-1234");
    }

    // ---------------------------------------------------------------------
    // 7. Ignore labels suppress a built-in label so its value stays redacted.
    // ---------------------------------------------------------------------

    [Fact]
    public void IgnoreLabels_SuppressesBuiltInPhoneLabelRedaction()
    {
        var lines = new[] { Line("Phone: Alice") };

        var baseline = PiiDetector.Detect(lines);
        Assert.Contains(baseline, m => m.Sample.Contains("Alice"));

        var config = new CustomPiiRulesConfig
        {
            IgnoreLabels = { "Phone" }
        };
        var rules = CompiledCustomPiiRules.Compile(config);

        var ignored = PiiDetector.Detect(lines, customRules: rules);
        Assert.DoesNotContain(ignored, m => m.Sample.Contains("Alice"));
    }

    // ---------------------------------------------------------------------
    // 8. AppSettings Save/Load and normalization behavior.
    // ---------------------------------------------------------------------

    [Fact]
    public void AppSettings_RoundTripsCustomPiiRulesAndMcp()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "settings.json");
            var settings = new AppSettings
            {
                CustomPiiRules = new CustomPiiRulesConfig
                {
                    RegexPatterns =
                    {
                        new CustomPiiRegexRule
                        {
                            Name = "Emp",
                            Pattern = "EMP-\\d{5}",
                            Category = "EmployeeId",
                            IgnoreCase = false,
                            GroupName = "g"
                        }
                    },
                    FieldLabels =
                    {
                        new CustomPiiFieldLabelRule { Label = "Zip", Category = "ZipCode", IsTableColumn = true }
                    },
                    AllowlistPatterns = { "allowed@example\\.com" },
                    IgnoreLabels = { "Phone" }
                },
                Mcp = new McpSettings
                {
                    DefaultAutoBlur = false,
                    AllowUnredacted = true,
                    DefaultRedactionStyle = "mosaic"
                }
            };

            settings.Save(path);
            var loaded = AppSettings.Load(path);

            Assert.Single(loaded.CustomPiiRules.RegexPatterns);
            Assert.Equal("EMP-\\d{5}", loaded.CustomPiiRules.RegexPatterns[0].Pattern);
            Assert.Equal("EmployeeId", loaded.CustomPiiRules.RegexPatterns[0].Category);
            Assert.False(loaded.CustomPiiRules.RegexPatterns[0].IgnoreCase);
            Assert.Equal("g", loaded.CustomPiiRules.RegexPatterns[0].GroupName);

            Assert.Single(loaded.CustomPiiRules.FieldLabels);
            Assert.Equal("Zip", loaded.CustomPiiRules.FieldLabels[0].Label);
            Assert.True(loaded.CustomPiiRules.FieldLabels[0].IsTableColumn);
            Assert.Contains("allowed@example\\.com", loaded.CustomPiiRules.AllowlistPatterns);
            Assert.Contains("Phone", loaded.CustomPiiRules.IgnoreLabels);

            Assert.False(loaded.Mcp.DefaultAutoBlur);
            Assert.True(loaded.Mcp.AllowUnredacted);
            Assert.Equal("mosaic", loaded.Mcp.DefaultRedactionStyle);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_LoadOldJsonWithoutCustomRulesOrMcp_UsesDefaults()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\n  \"FileNameMask\": \"MuteSnip_{0}\"\n}");

            var loaded = AppSettings.Load(path);

            Assert.NotNull(loaded.CustomPiiRules);
            Assert.NotNull(loaded.CustomPiiRules.RegexPatterns);
            Assert.NotNull(loaded.CustomPiiRules.FieldLabels);
            Assert.NotNull(loaded.CustomPiiRules.AllowlistPatterns);
            Assert.NotNull(loaded.CustomPiiRules.IgnoreLabels);
            Assert.NotNull(loaded.Mcp);
            Assert.True(loaded.Mcp.DefaultAutoBlur);
            Assert.False(loaded.Mcp.AllowUnredacted);
            Assert.Equal("solid", loaded.Mcp.DefaultRedactionStyle);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_InvalidDefaultRedactionStyle_NormalizesToSolid()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\n  \"Mcp\": { \"DefaultRedactionStyle\": \"rainbow\" }\n}");

            var loaded = AppSettings.Load(path);

            Assert.Equal("solid", loaded.Mcp.DefaultRedactionStyle);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_DefaultRedactionStyle_CaseIsNormalizedToLowerInvariant()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\n  \"Mcp\": { \"DefaultRedactionStyle\": \"MOSAIC\" }\n}");

            var loaded = AppSettings.Load(path);

            Assert.Equal("mosaic", loaded.Mcp.DefaultRedactionStyle);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
