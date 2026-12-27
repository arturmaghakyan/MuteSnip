using System.IO;
using MuteSnip.Cli;
using MuteSnip.Configuration;
using MuteSnip.Export;
using MuteSnip.Privacy;
using MuteSnip.Settings;
using MuteSnip.SystemIntegration;

namespace MuteSnip.Tests;

public class AppSettingsTests
{
    [Fact]
    public void Load_ReturnsDefaultsWhenFileMissing()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"mutesnip_missing_{Guid.NewGuid():N}.json");

        var settings = AppSettings.Load(missingPath);

        Assert.Equal(AppSettings.GetDefaultOutputDirectory(), settings.OutputDirectory);
        Assert.Equal(ScreenshotExporter.DefaultMask, settings.FileNameMask);
    }

    [Fact]
    public void SaveAndLoad_PersistsCustomOutputDirectory()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_settings_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings
            {
                OutputDirectory = @"D:\MyScreenshots",
                FileNameMask = "Custom_{yyyy-MM-dd}",
                UseSolidRedaction = true,
                AnnotationSize = "L",
                EnablePrintScreen = false,
                CaptureHotkey = "Alt+Shift+4"
            };

            settings.Save(tempFile);
            var loaded = AppSettings.Load(tempFile);

            Assert.Equal(@"D:\MyScreenshots", loaded.OutputDirectory);
            Assert.Equal("Custom_{yyyy-MM-dd}", loaded.FileNameMask);
            Assert.True(loaded.UseSolidRedaction);
            Assert.Equal("L", loaded.AnnotationSize);
            Assert.False(loaded.EnablePrintScreen);
            Assert.Equal("Alt+Shift+4", loaded.CaptureHotkey);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Theory]
    [InlineData("Ctrl+Shift+S", GlobalHotkeyManager.MOD_CONTROL | GlobalHotkeyManager.MOD_SHIFT, (uint)'S', "Ctrl+Shift+S")]
    [InlineData("alt+shift+4", GlobalHotkeyManager.MOD_ALT | GlobalHotkeyManager.MOD_SHIFT, (uint)'4', "Alt+Shift+4")]
    [InlineData("F9", 0u, 0x78u, "F9")]
    [InlineData("PrintScreen", 0u, GlobalHotkeyManager.VK_SNAPSHOT, "PrintScreen")]
    [InlineData("Control+Alt+S", GlobalHotkeyManager.MOD_CONTROL | GlobalHotkeyManager.MOD_ALT, (uint)'S', "Ctrl+Alt+S")]
    [InlineData("Win+Shift+F12", GlobalHotkeyManager.MOD_WIN | GlobalHotkeyManager.MOD_SHIFT, 0x7Bu, "Shift+Win+F12")]
    [InlineData(" ctrl + alt + s ", GlobalHotkeyManager.MOD_CONTROL | GlobalHotkeyManager.MOD_ALT, (uint)'S', "Ctrl+Alt+S")]
    [InlineData("PrtSc", 0u, GlobalHotkeyManager.VK_SNAPSHOT, "PrintScreen")]
    [InlineData("Snapshot", 0u, GlobalHotkeyManager.VK_SNAPSHOT, "PrintScreen")]
    [InlineData("Ins", 0u, 0x2Du, "Insert")]
    [InlineData("Insert", 0u, 0x2Du, "Insert")]
    [InlineData("Del", 0u, 0x2Eu, "Delete")]
    [InlineData("Delete", 0u, 0x2Eu, "Delete")]
    [InlineData("Home", 0u, 0x24u, "Home")]
    [InlineData("End", 0u, 0x23u, "End")]
    [InlineData("Space", 0u, 0x20u, "Space")]
    [InlineData("F1", 0u, 0x70u, "F1")]
    [InlineData("F12", 0u, 0x7Bu, "F12")]
    public void TryParseHotkey_ParsesValidSpecs(string spec, uint expectedMods, uint expectedVk, string expectedLabel)
    {
        bool ok = GlobalHotkeyManager.TryParseHotkey(spec, out uint mods, out uint vk, out string label);

        Assert.True(ok);
        Assert.Equal(expectedMods, mods);
        Assert.Equal(expectedVk, vk);
        Assert.Equal(expectedLabel, label);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+A+B")]
    [InlineData("UnknownKey")]
    [InlineData("F0")]
    [InlineData("F13")]
    [InlineData("Ctrl")]
    [InlineData("Alt+Shift")]
    [InlineData("Ctrl+Alt+A+B")]
    [InlineData("Ctrl+Invalid")]
    public void TryParseHotkey_RejectsInvalidSpecs(string spec)
    {
        Assert.False(GlobalHotkeyManager.TryParseHotkey(spec, out _, out _, out _));
    }

    [Fact]
    public void Load_ReloadsModifiedSettingsFileFromDisk()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_reload_{Guid.NewGuid():N}.json");
        try
        {
            var initial = new AppSettings
            {
                CaptureHotkey = "Ctrl+Shift+S",
                EnablePrintScreen = true
            };
            initial.Save(tempFile);

            const string updatedJson = """
                {
                  "OutputDirectory": "D:\\MuteSnipReloaded",
                  "FileNameMask": "Reload_{yyyyMMdd_HHmmss}",
                  "IncludeContextFooter": false,
                  "SanitizeContextUrl": true,
                  "UseSolidRedaction": false,
                  "AnnotationSize": "S",
                  "EnablePrintScreen": false,
                  "CaptureHotkey": "Ctrl+Alt+S"
                }
                """;
            File.WriteAllText(tempFile, updatedJson);

            var loaded = AppSettings.Load(tempFile);

            Assert.Equal("Ctrl+Alt+S", loaded.CaptureHotkey);
            Assert.False(loaded.EnablePrintScreen);
            Assert.Equal("S", loaded.AnnotationSize);
            Assert.Equal(@"D:\MuteSnipReloaded", loaded.OutputDirectory);
            Assert.Equal("Reload_{yyyyMMdd_HHmmss}", loaded.FileNameMask);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void Load_InvalidJsonOrInvalidFields_FallsBackToSafeDefaults()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_invalid_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{ this is not valid json");

            var fromMalformed = AppSettings.Load(tempFile);

            Assert.Equal(AppSettings.GetDefaultOutputDirectory(), fromMalformed.OutputDirectory);
            Assert.Equal(ScreenshotExporter.DefaultMask, fromMalformed.FileNameMask);
            Assert.Equal("Ctrl+Shift+S", fromMalformed.CaptureHotkey);
            Assert.Equal("M", fromMalformed.AnnotationSize);
            Assert.True(fromMalformed.EnablePrintScreen);

            const string invalidFieldsJson = """
                {
                  "OutputDirectory": "   ",
                  "FileNameMask": "",
                  "IncludeContextFooter": false,
                  "SanitizeContextUrl": true,
                  "UseSolidRedaction": false,
                  "AnnotationSize": "XL",
                  "EnablePrintScreen": true,
                  "CaptureHotkey": "   "
                }
                """;
            File.WriteAllText(tempFile, invalidFieldsJson);

            var sanitized = AppSettings.Load(tempFile);

            Assert.Equal(AppSettings.GetDefaultOutputDirectory(), sanitized.OutputDirectory);
            Assert.Equal(ScreenshotExporter.DefaultMask, sanitized.FileNameMask);
            Assert.Equal("Ctrl+Shift+S", sanitized.CaptureHotkey);
            Assert.Equal("M", sanitized.AnnotationSize);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void SaveAndLoad_PreservesSanitizeContextUrlAndPercentAnnotationSize()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_size_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings
            {
                OutputDirectory = @"D:\MuteSnipShots",
                FileNameMask = "MuteSnip_{yyyy-MM-dd_HH-mm-ss}",
                SanitizeContextUrl = false,
                AnnotationSize = "120%",
                CaptureHotkey = "Ctrl+Shift+S"
            };

            settings.Save(tempFile);
            var loaded = AppSettings.Load(tempFile);

            Assert.False(loaded.SanitizeContextUrl);
            Assert.Equal("120%", loaded.AnnotationSize);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Theory]
    [InlineData("50%", "50%")]
    [InlineData("200%", "200%")]
    [InlineData("S", "S")]
    [InlineData("M", "M")]
    [InlineData("L", "L")]
    [InlineData("40%", "M")]
    [InlineData("250%", "M")]
    [InlineData("not-a-size", "M")]
    public void Load_AnnotationSize_AcceptsLegacyCodesAndPercentages(string stored, string expected)
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_annotationsize_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, $$"""
                {
                  "OutputDirectory": "D:\\MuteSnipShots",
                  "FileNameMask": "MuteSnip_{yyyy-MM-dd_HH-mm-ss}",
                  "CaptureHotkey": "Ctrl+Shift+S",
                  "AnnotationSize": "{{stored}}"
                }
                """);

            var loaded = AppSettings.Load(tempFile);

            Assert.Equal(expected, loaded.AnnotationSize);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }


    private static AppSettings CreateValidDraft() => new()
    {
        OutputDirectory = @"D:\MuteSnipShots",
        FileNameMask = "MuteSnip_{yyyy-MM-dd_HH-mm-ss}",
        CaptureHotkey = "Ctrl+Shift+S"
    };

    [Fact]
    public void ValidateDraft_ReturnsValidForDefaultSettings()
    {
        var result = SettingsWindow.ValidateDraft(CreateValidDraft());

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void ValidateDraft_AcceptsValidCustomRules()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules = new CustomPiiRulesConfig
        {
            RegexPatterns =
            [
                new CustomPiiRegexRule
                {
                    Name = "Order ID",
                    Pattern = @"\bORD-\d{4}\b",
                    IgnoreCase = true
                }
            ],
            FieldLabels =
            [
                new CustomPiiFieldLabelRule
                {
                    Label = "Customer",
                    IsTableColumn = false
                }
            ],
            AllowlistPatterns = [@"example\.com"],
            IgnoreLabels = ["Status"]
        };

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDraft_RejectsEmptyOutputDirectory(string outputDirectory)
    {
        var draft = CreateValidDraft();
        draft.OutputDirectory = outputDirectory;

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDraft_RejectsEmptyFileNameMask(string fileNameMask)
    {
        var draft = CreateValidDraft();
        draft.FileNameMask = fileNameMask;

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+A+B")]
    [InlineData("NotAKey")]
    public void ValidateDraft_RejectsInvalidCaptureHotkey(string hotkey)
    {
        var draft = CreateValidDraft();
        draft.CaptureHotkey = hotkey;

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDraft_RejectsRegexRuleWithEmptyName(string name)
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = name,
            Pattern = @"\d{4}"
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDraft_RejectsRegexRuleWithEmptyPattern(string pattern)
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = "Custom",
            Pattern = pattern
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDraft_RejectsFieldLabelWithEmptyLabel(string label)
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.FieldLabels.Add(new CustomPiiFieldLabelRule
        {
            Label = label
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateDraft_RejectsInvalidRegexPatternFromCompileWarnings()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = "Broken",
            Pattern = "("
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateDraft_RejectsMissingRegexGroupNameFromCompileWarnings()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = "Grouped",
            Pattern = @"(\d{4})",
            GroupName = "MissingGroup"
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateDraft_RejectsInvalidAllowlistPatternFromCompileWarnings()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.AllowlistPatterns.Add("[");

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateDraft_AcceptsLookaroundRegexEvenWhenNonBacktrackingFallbackWarningEmitted()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = "Lookbehind ID",
            Pattern = @"(?<=ID=)\d{4}"
        });

        // Sanity check: the pattern is valid but emits the informational NonBacktracking fallback warning.
        var compiled = CompiledCustomPiiRules.Compile(draft.CustomPiiRules);
        Assert.Contains(compiled.Warnings, w => w.Contains("unsupported by NonBacktracking", StringComparison.OrdinalIgnoreCase));

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void ValidateDraft_StillRejectsBrokenRegexSyntaxWhenNonBacktrackingFallbackWarningsAreIgnored()
    {
        var draft = CreateValidDraft();
        draft.CustomPiiRules.RegexPatterns.Add(new CustomPiiRegexRule
        {
            Name = "UnclosedGroup",
            Pattern = "[unclosed"
        });

        var result = SettingsWindow.ValidateDraft(draft);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void IncludeCursor_DefaultsToTrue_OnFreshInstanceAndLegacySettingsFile()
    {
        Assert.True(new AppSettings().IncludeCursor);

        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_legacy_cursor_{Guid.NewGuid():N}.json");
        try
        {
            // Legacy settings.json written before "IncludeCursor" existed.
            const string legacyJson = """
                {
                  "OutputDirectory": "C:\\Projects\\demo\\shots",
                  "FileNameMask": "MuteSnip_{yyyy-MM-dd_HH-mm-ss}",
                  "CaptureHotkey": "Ctrl+Shift+S"
                }
                """;
            File.WriteAllText(tempFile, legacyJson);

            var loaded = AppSettings.Load(tempFile);

            Assert.Equal("Ctrl+Shift+S", loaded.CaptureHotkey);
            Assert.True(loaded.IncludeCursor);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsIncludeCursorFalse()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"mutesnip_cursor_{Guid.NewGuid():N}.json");
        try
        {
            var settings = CreateValidDraft();
            settings.IncludeCursor = false;

            settings.Save(tempFile);
            var loaded = AppSettings.Load(tempFile);
            var cloned = SettingsWindow.CloneSettings(loaded);

            Assert.False(loaded.IncludeCursor);
            Assert.False(cloned.IncludeCursor);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void CliVersion_ReportsCurrentAssemblyVersion()
    {
        var assemblyVersion = typeof(CliRunner).Assembly.GetName().Version;
        Assert.NotNull(assemblyVersion);

        string expected = $"{assemblyVersion!.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";
        string version = CliRunner.GetVersionString();

        Assert.Equal(expected, version);
        Assert.NotEqual("1.1.1", version);
    }
}
