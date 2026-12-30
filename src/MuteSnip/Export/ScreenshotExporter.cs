using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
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
    public const int MaxUpscaleSourceWidth = 2560;
    public const int MaxUpscaleSourceHeight = 1440;

    public string OutputDirectory { get; private set; }
    public string FileNameMask { get; private set; }
    public ExportImageFormat Format { get; private set; }
    public int JpegQuality { get; private set; }
    public bool Upscale2x { get; private set; }

    public ScreenshotExporter(
        string? outputDirectory = null,
        string? fileNameMask = null,
        ExportImageFormat format = ExportImageFormat.Png,
        int jpegQuality = DefaultJpegQuality,
        bool upscale2x = false)
    {
        OutputDirectory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MuteSnip")
            : outputDirectory;

        FileNameMask = string.IsNullOrWhiteSpace(fileNameMask) ? DefaultMask : fileNameMask;
        Format = format;
        JpegQuality = Math.Clamp(jpegQuality, 50, 100);
        Upscale2x = upscale2x;
    }

    public void SetUpscale2x(bool enabled)
    {
        Upscale2x = enabled;
    }

    public static bool CanUpscale2x(int width, int height) =>
        width > 0 && height > 0 && width <= MaxUpscaleSourceWidth && height <= MaxUpscaleSourceHeight;

    public static Bitmap PrepareForExport(Bitmap source, bool upscale2x, out bool ownsBitmap)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!upscale2x || !CanUpscale2x(source.Width, source.Height))
        {
            ownsBitmap = false;
            return source;
        }

        ownsBitmap = true;
        return Upscale2xSharpen(source);
    }

    public static Bitmap Upscale2xSharpen(Bitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        int targetW = checked(source.Width * 2);
        int targetH = checked(source.Height * 2);

        var upscaled = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(upscaled))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;

                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(
                    source,
                    new Rectangle(0, 0, targetW, targetH),
                    0,
                    0,
                    source.Width,
                    source.Height,
                    GraphicsUnit.Pixel,
                    attrs);
            }

            if (targetW >= 3 && targetH >= 3)
            {
                ApplyMildSharpenInPlace(upscaled);
            }

            return upscaled;
        }
        catch
        {
            upscaled.Dispose();
            throw;
        }
    }

    private static void ApplyMildSharpenInPlace(Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        var rect = new Rectangle(0, 0, width, height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int rowBytes = width * 4;
            int totalBytes = rowBytes * height;
            byte[] src = new byte[totalBytes];
            byte[] dst = new byte[totalBytes];

            // Copy row-by-row using signed stride so both top-down and bottom-up buffers are handled safely.
            for (int y = 0; y < height; y++)
            {
                IntPtr rowPtr = IntPtr.Add(data.Scan0, y * stride);
                Marshal.Copy(rowPtr, src, y * rowBytes, rowBytes);
            }

            Buffer.BlockCopy(src, 0, dst, 0, totalBytes);

            for (int y = 1; y < height - 1; y++)
            {
                int rowOffset = y * rowBytes;
                int upOffset = (y - 1) * rowBytes;
                int downOffset = (y + 1) * rowBytes;

                for (int x = 1; x < width - 1; x++)
                {
                    int idx = rowOffset + (x << 2);
                    int leftIdx = idx - 4;
                    int rightIdx = idx + 4;
                    int upIdx = upOffset + (x << 2);
                    int downIdx = downOffset + (x << 2);

                    for (int c = 0; c < 3; c++)
                    {
                        int center = src[idx + c];
                        int neighbors = src[leftIdx + c] + src[rightIdx + c] + src[upIdx + c] + src[downIdx + c];
                        // Subtle unsharp mask (amount = 0.5): orig + 0.5 * (orig - avg4)
                        int sharpened = center + (((center << 2) - neighbors) / 8);
                        dst[idx + c] = (byte)Math.Clamp(sharpened, 0, 255);
                    }

                    dst[idx + 3] = src[idx + 3];
                }
            }

            for (int y = 0; y < height; y++)
            {
                IntPtr rowPtr = IntPtr.Add(data.Scan0, y * stride);
                Marshal.Copy(dst, y * rowBytes, rowPtr, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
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
        var exportBitmap = PrepareForExport(croppedBitmap, Upscale2x, out bool ownsExportBitmap);
        try
        {
            Directory.CreateDirectory(OutputDirectory);

            string baseName = FormatFileName(timestamp ?? DateTime.Now, FileNameMask, Format);
            string fullPath = EnsureUniquePath(Path.Combine(OutputDirectory, baseName));

            SaveBitmap(exportBitmap, fullPath, Format, JpegQuality);

            return new ExportResult(fullPath, exportBitmap.Width, exportBitmap.Height);
        }
        finally
        {
            if (ownsExportBitmap)
            {
                exportBitmap.Dispose();
            }
        }
    }

    public ExportResult SaveAndCopy(Bitmap croppedBitmap, DateTime? timestamp = null)
    {
        var exportBitmap = PrepareForExport(croppedBitmap, Upscale2x, out bool ownsExportBitmap);
        try
        {
            Directory.CreateDirectory(OutputDirectory);

            string baseName = FormatFileName(timestamp ?? DateTime.Now, FileNameMask, Format);
            string fullPath = EnsureUniquePath(Path.Combine(OutputDirectory, baseName));

            SaveBitmap(exportBitmap, fullPath, Format, JpegQuality);
            CopyToClipboard(exportBitmap);

            return new ExportResult(fullPath, exportBitmap.Width, exportBitmap.Height);
        }
        finally
        {
            if (ownsExportBitmap)
            {
                exportBitmap.Dispose();
            }
        }
    }

    public void Copy(Bitmap croppedBitmap)
    {
        var exportBitmap = PrepareForExport(croppedBitmap, Upscale2x, out bool ownsExportBitmap);
        try
        {
            CopyToClipboard(exportBitmap);
        }
        finally
        {
            if (ownsExportBitmap)
            {
                exportBitmap.Dispose();
            }
        }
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
