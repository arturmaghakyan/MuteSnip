using System.Globalization;
using System.IO;
using System.Text.Json;
using MuteSnip.Export;

namespace MuteSnip.Configuration;

public sealed class CustomPiiRegexRule
{
    public string Name { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public string Category { get; set; } = "Custom PII";
    public bool IgnoreCase { get; set; } = true;
    public string? GroupName { get; set; }
}

public sealed class CustomPiiFieldLabelRule
{
    public string Label { get; set; } = string.Empty;
    public string Category { get; set; } = "Custom PII";
    public bool IsTableColumn { get; set; } = false;
}

public sealed class CustomPiiRulesConfig
{
    public List<CustomPiiRegexRule> RegexPatterns { get; set; } = [];
    public List<CustomPiiFieldLabelRule> FieldLabels { get; set; } = [];
    public List<string> AllowlistPatterns { get; set; } = [];
    public List<string> IgnoreLabels { get; set; } = [];
}

public sealed class McpSettings
{
    public bool DefaultAutoBlur { get; set; } = true;
    public bool AllowUnredacted { get; set; } = false;
    public string DefaultRedactionStyle { get; set; } = "solid";
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string OutputDirectory { get; set; } = GetDefaultOutputDirectory();
    public string FileNameMask { get; set; } = ScreenshotExporter.DefaultMask;
    public string ExportFormat { get; set; } = "png";
    public int JpegQuality { get; set; } = ScreenshotExporter.DefaultJpegQuality;
    public bool ExportUpscale2x { get; set; } = false;
    public bool AutoBlurOnSelect { get; set; } = false;
    public bool IncludeContextFooter { get; set; } = false;
    public bool SanitizeContextUrl { get; set; } = true;
    public bool UseSolidRedaction { get; set; } = false;
    public string AnnotationSize { get; set; } = "M";
    public bool EnablePrintScreen { get; set; } = true;
    public bool IncludeCursor { get; set; } = true;
    public string CaptureHotkey { get; set; } = "Ctrl+Shift+S";
    public CustomPiiRulesConfig CustomPiiRules { get; set; } = new();
    public McpSettings Mcp { get; set; } = new();

    public static string DefaultSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MuteSnip", "settings.json");


    public static string GetDefaultOutputDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MuteSnip");

    public static AppSettings Load(string? settingsPath = null)
    {
        string path = settingsPath ?? DefaultSettingsPath;
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            return LoadFromFile(path);
        }
        catch
        {
            return new AppSettings();
        }
    }

    private static AppSettings LoadFromFile(string filePath)
    {
        string json = File.ReadAllText(filePath);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        if (loaded is null)
        {
            return new AppSettings();
        }


        if (string.IsNullOrWhiteSpace(loaded.OutputDirectory))
        {
            loaded.OutputDirectory = GetDefaultOutputDirectory();
        }

        if (string.IsNullOrWhiteSpace(loaded.FileNameMask))
        {
            loaded.FileNameMask = ScreenshotExporter.DefaultMask;
        }

        if (string.IsNullOrWhiteSpace(loaded.CaptureHotkey))
        {
            loaded.CaptureHotkey = "Ctrl+Shift+S";
        }

        if (!IsValidAnnotationSize(loaded.AnnotationSize))
        {
            loaded.AnnotationSize = "M";
        }

        loaded.ExportFormat = string.Equals(loaded.ExportFormat, "jpeg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(loaded.ExportFormat, "jpg", StringComparison.OrdinalIgnoreCase)
            ? "jpeg"
            : "png";
        loaded.JpegQuality = Math.Clamp(loaded.JpegQuality, 50, 100);

        loaded.CustomPiiRules ??= new CustomPiiRulesConfig();
        loaded.CustomPiiRules.RegexPatterns ??= [];
        loaded.CustomPiiRules.FieldLabels ??= [];
        loaded.CustomPiiRules.AllowlistPatterns ??= [];
        loaded.CustomPiiRules.IgnoreLabels ??= [];

        loaded.Mcp ??= new McpSettings();
        if (!string.Equals(loaded.Mcp.DefaultRedactionStyle, "solid", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(loaded.Mcp.DefaultRedactionStyle, "mosaic", StringComparison.OrdinalIgnoreCase))
        {
            loaded.Mcp.DefaultRedactionStyle = "solid";
        }
        else
        {
            loaded.Mcp.DefaultRedactionStyle = loaded.Mcp.DefaultRedactionStyle.ToLowerInvariant();
        }

        return loaded;
    }

    internal static bool IsValidAnnotationSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (trimmed is "S" or "M" or "L")
        {
            return true;
        }

        string numeric = trimmed.EndsWith('%') ? trimmed[..^1].Trim() : trimmed;
        return int.TryParse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent)
            && percent is >= 50 and <= 200;
    }

    public void Save(string? settingsPath = null)
    {
        string path = settingsPath ?? DefaultSettingsPath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(path, json);
    }
}
