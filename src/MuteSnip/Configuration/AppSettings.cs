using System.IO;
using System.Text.Json;
using MuteSnip.Export;

namespace MuteSnip.Configuration;

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string OutputDirectory { get; set; } = GetDefaultOutputDirectory();
    public string FileNameMask { get; set; } = ScreenshotExporter.DefaultMask;
    public bool IncludeContextFooter { get; set; } = false;
    public bool SanitizeContextUrl { get; set; } = true;
    public bool UseSolidRedaction { get; set; } = false;
    public string AnnotationSize { get; set; } = "M";
    public bool EnablePrintScreen { get; set; } = true;
    public string CaptureHotkey { get; set; } = "Ctrl+Shift+S";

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

        if (loaded.AnnotationSize is not ("S" or "M" or "L"))
        {
            loaded.AnnotationSize = "M";
        }

        return loaded;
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
