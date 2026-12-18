using System.IO;
using MuteSnip.Configuration;
using MuteSnip.Export;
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

}
