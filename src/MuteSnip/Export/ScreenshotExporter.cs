using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace MuteSnip.Export;

public sealed record ExportResult(string FilePath, int Width, int Height);

public sealed class ScreenshotExporter
{
    public const string DefaultMask = "MuteSnip_{yyyy-MM-dd_HH-mm-ss}";

    public string OutputDirectory { get; private set; }
    public string FileNameMask { get; private set; }

    public ScreenshotExporter(string? outputDirectory = null, string? fileNameMask = null)
    {
        OutputDirectory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MuteSnip")
            : outputDirectory;

        FileNameMask = string.IsNullOrWhiteSpace(fileNameMask) ? DefaultMask : fileNameMask;
    }

    public void SetOutputDirectory(string outputDirectory)
    {
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            OutputDirectory = outputDirectory;
        }
    }

    public void SetFileNameMask(string fileNameMask)
    {
        FileNameMask = string.IsNullOrWhiteSpace(fileNameMask) ? DefaultMask : fileNameMask;
    }

    public static string FormatFileName(DateTime timestamp, string mask = DefaultMask)
    {
        string name = mask.Replace("{yyyy-MM-dd_HH-mm-ss}", timestamp.ToString("yyyy-MM-dd_HH-mm-ss"));
        name = name.Replace("{yyyy-MM-dd}", timestamp.ToString("yyyy-MM-dd"));
        name = name.Replace("{HH-mm-ss}", timestamp.ToString("HH-mm-ss"));

        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            name += ".png";
        }

        return name;
    }

    public ExportResult Save(Bitmap croppedBitmap, DateTime? timestamp = null)
    {
        Directory.CreateDirectory(OutputDirectory);

        string baseName = FormatFileName(timestamp ?? DateTime.Now, FileNameMask);
        string fullPath = EnsureUniquePath(Path.Combine(OutputDirectory, baseName));

        croppedBitmap.Save(fullPath, ImageFormat.Png);

        return new ExportResult(fullPath, croppedBitmap.Width, croppedBitmap.Height);
    }

    public ExportResult SaveAndCopy(Bitmap croppedBitmap, DateTime? timestamp = null)
    {
        var result = Save(croppedBitmap, timestamp);
        CopyToClipboard(croppedBitmap);
        return result;
    }

    public void Copy(Bitmap croppedBitmap)
    {
        CopyToClipboard(croppedBitmap);
    }

    public static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        IntPtr hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    private static void CopyToClipboard(Bitmap bitmap)
    {
        var source = ToBitmapSource(bitmap);
        System.Windows.Clipboard.SetImage(source);
    }

    private static string EnsureUniquePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);

        int counter = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name}_{counter}{ext}");
            counter++;
        } while (File.Exists(candidate));

        return candidate;
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
