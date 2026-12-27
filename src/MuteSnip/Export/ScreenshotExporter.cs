using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace MuteSnip.Export;

public enum ExportImageFormat
{
    Png,
    Jpeg
}

public sealed record ExportResult(string FilePath, int Width, int Height);

public sealed class ScreenshotExporter
{
    public const string DefaultMask = "MuteSnip_{yyyy-MM-dd_HH-mm-ss}";
    public const int DefaultJpegQuality = 90;

    public string OutputDirectory { get; private set; }
    public string FileNameMask { get; private set; }
    public ExportImageFormat Format { get; private set; }
    public int JpegQuality { get; private set; }

    public ScreenshotExporter(
        string? outputDirectory = null,
        string? fileNameMask = null,
        ExportImageFormat format = ExportImageFormat.Png,
        int jpegQuality = DefaultJpegQuality)
    {
        OutputDirectory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MuteSnip")
            : outputDirectory;

        FileNameMask = string.IsNullOrWhiteSpace(fileNameMask) ? DefaultMask : fileNameMask;
        Format = format;
        JpegQuality = Math.Clamp(jpegQuality, 50, 100);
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

    public void SetExportFormat(ExportImageFormat format, int jpegQuality = DefaultJpegQuality)
    {
        Format = format;
        JpegQuality = Math.Clamp(jpegQuality, 50, 100);
    }

    public static ExportImageFormat ParseFormat(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => ExportImageFormat.Jpeg,
            _ => ExportImageFormat.Png
        };

    public static ExportImageFormat InferFormatFromPath(string? filePath, ExportImageFormat fallback = ExportImageFormat.Png)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return fallback;
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" => ExportImageFormat.Jpeg,
            ".png" => ExportImageFormat.Png,
            _ => fallback
        };
    }

    public static string FormatFileName(DateTime timestamp, string mask = DefaultMask, ExportImageFormat format = ExportImageFormat.Png)
    {
        string name = mask.Replace("{yyyy-MM-dd_HH-mm-ss}", timestamp.ToString("yyyy-MM-dd_HH-mm-ss"));
        name = name.Replace("{yyyy-MM-dd}", timestamp.ToString("yyyy-MM-dd"));
        name = name.Replace("{HH-mm-ss}", timestamp.ToString("HH-mm-ss"));

        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        // Strip known image extension so the configured export format determines the final extension cleanly
        if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }
        else if (name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^5];
        }
        else if (name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        string targetExt = format == ExportImageFormat.Jpeg ? ".jpg" : ".png";
        return name + targetExt;
    }

    public static byte[] EncodeBitmap(Bitmap bitmap, ExportImageFormat format, int jpegQuality = DefaultJpegQuality)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        using var ms = new MemoryStream();
        if (format == ExportImageFormat.Jpeg)
        {
            int clampedQuality = Math.Clamp(jpegQuality, 50, 100);
            var jpegCodec = ImageCodecInfo.GetImageEncoders()
                .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

            // Flatten alpha onto opaque white before encoding JPEG
            using var flattened = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(flattened))
            {
                g.Clear(Color.White);
                g.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
            }

            if (jpegCodec is not null)
            {
                using var encoderParams = new EncoderParameters(1);
                encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)clampedQuality);
                flattened.Save(ms, jpegCodec, encoderParams);
            }
            else
            {
                flattened.Save(ms, ImageFormat.Jpeg);
            }

            return ms.ToArray();
        }

        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    public static void SaveBitmap(Bitmap bitmap, string fullPath, ExportImageFormat format, int jpegQuality = DefaultJpegQuality)
    {
        byte[] encoded = EncodeBitmap(bitmap, format, jpegQuality);
        File.WriteAllBytes(fullPath, encoded);
    }

    public ExportResult Save(Bitmap croppedBitmap, DateTime? timestamp = null)
    {
        Directory.CreateDirectory(OutputDirectory);

        string baseName = FormatFileName(timestamp ?? DateTime.Now, FileNameMask, Format);
        string fullPath = EnsureUniquePath(Path.Combine(OutputDirectory, baseName));

        SaveBitmap(croppedBitmap, fullPath, Format, JpegQuality);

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
