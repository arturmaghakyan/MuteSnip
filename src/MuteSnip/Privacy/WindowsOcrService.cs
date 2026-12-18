using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MuteSnip.Privacy;

public sealed class WindowsOcrService
{
    public async Task<IReadOnlyList<OcrLineBox>> RecognizeAsync(Bitmap bitmap)
    {
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return [];
        }

        var engines = CreateEngines();
        if (engines.Count == 0)
        {
            return [];
        }

        // Upscale smaller screenshots so small grey form labels, thin digits, and monospace code are read reliably.
        double scale = ChooseUpscaleFactor(bitmap.Width, bitmap.Height);
        Bitmap? upscaled = scale > 1.0 ? UpscaleBitmap(bitmap, scale) : null;

        try
        {
            var target = upscaled ?? bitmap;
            var allLines = new List<OcrLineBox>();

            using (var softwareBitmap = CreateSoftwareBitmap(target))
            {
                await RecognizeWithEnginesAsync(softwareBitmap, engines, scale, 0, 0, bitmap.Width, bitmap.Height, allLines);
            }

            // Windows OCR struggles with light text on dark backgrounds (DevTools, terminals, dark themes)
            // and faint grey form labels. When dark regions exist, run a clean linear-inverted pass on the full
            // target image, plus dedicated 2x cropped passes if the full image could not be upscaled to 2x.
            var darkRegions = FindDarkRegions(bitmap);
            if (darkRegions.Count == 0)
            {
                using var lightContrast = CreateLightContrastBitmap(target);
                using var lightContrastBitmap = CreateSoftwareBitmap(lightContrast);
                await RecognizeWithEnginesAsync(lightContrastBitmap, engines, scale, 0, 0, bitmap.Width, bitmap.Height, allLines);
            }
            else
            {
                var darkEngines = SelectDarkPassEngines(engines);
                using (var fullInverted = CreateInvertedContrastBitmap(target))
                using (var fullInvertedBitmap = CreateSoftwareBitmap(fullInverted))
                {
                    await RecognizeWithEnginesAsync(fullInvertedBitmap, darkEngines, scale, 0, 0, bitmap.Width, bitmap.Height, allLines);
                }

                long darkArea = 0;
                foreach (var region in darkRegions)
                {
                    darkArea += (long)region.Width * region.Height;
                }

                double darkFraction = darkArea / Math.Max(1.0, (double)bitmap.Width * bitmap.Height);
                if (darkFraction < 0.65)
                {
                    using var lightContrast = CreateLightContrastBitmap(target);
                    using var lightContrastBitmap = CreateSoftwareBitmap(lightContrast);
                    await RecognizeWithEnginesAsync(lightContrastBitmap, darkEngines, scale, 0, 0, bitmap.Width, bitmap.Height, allLines);
                }

                if (scale < 2.0)
                {
                    foreach (var cropRect in darkRegions)
                    {
                        using var crop = CropBitmap(bitmap, cropRect);
                        double cropScale = Math.Min(2.0, ChooseUpscaleFactor(crop.Width, crop.Height));
                        if (cropScale <= scale)
                        {
                            continue;
                        }

                        Bitmap? cropUpscaled = cropScale > 1.0 ? UpscaleBitmap(crop, cropScale) : null;
                        try
                        {
                            using var inverted = CreateInvertedContrastBitmap(cropUpscaled ?? crop);
                            using var invertedSoftwareBitmap = CreateSoftwareBitmap(inverted);
                            await RecognizeWithEnginesAsync(
                                invertedSoftwareBitmap,
                                darkEngines,
                                cropScale,
                                cropRect.X,
                                cropRect.Y,
                                bitmap.Width,
                                bitmap.Height,
                                allLines);
                        }
                        finally
                        {
                            cropUpscaled?.Dispose();
                        }
                    }
                }
            }

            return allLines;
        }
        finally
        {
            upscaled?.Dispose();
        }
    }

    private static async Task RecognizeWithEnginesAsync(
        SoftwareBitmap softwareBitmap,
        List<OcrEngine> engines,
        double scale,
        int offsetX,
        int offsetY,
        int originalWidth,
        int originalHeight,
        List<OcrLineBox> output)
    {
        foreach (var engine in engines)
        {
            var result = await engine.RecognizeAsync(softwareBitmap);
            foreach (var line in result.Lines)
            {
                var words = new List<OcrWordBox>(line.Words.Count);
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    int x = Math.Clamp(offsetX + (int)Math.Floor(r.X / scale), 0, originalWidth - 1);
                    int y = Math.Clamp(offsetY + (int)Math.Floor(r.Y / scale), 0, originalHeight - 1);
                    int right = Math.Clamp(offsetX + (int)Math.Ceiling((r.X + r.Width) / scale), x + 1, originalWidth);
                    int bottom = Math.Clamp(offsetY + (int)Math.Ceiling((r.Y + r.Height) / scale), y + 1, originalHeight);
                    words.Add(new OcrWordBox(word.Text, Rectangle.FromLTRB(x, y, right, bottom)));
                }

                if (words.Count > 0)
                {
                    output.Add(new OcrLineBox(line.Text, words));
                }
            }
        }
    }

    private static double ChooseUpscaleFactor(int width, int height)
    {
        uint maxDim = OcrEngine.MaxImageDimension;
        int longest = Math.Max(width, height);
        if (longest <= 0)
        {
            return 1.0;
        }

        if (longest <= 1350 && longest * 3 <= maxDim)
        {
            return 3.0;
        }

        if (longest * 2 <= maxDim)
        {
            return 2.0;
        }

        if (longest < maxDim && (double)maxDim / longest >= 1.25)
        {
            return Math.Min(1.5, (double)maxDim / longest);
        }

        return 1.0;
    }

    private static List<OcrEngine> SelectDarkPassEngines(List<OcrEngine> engines)
    {
        var english = engines.FirstOrDefault(e =>
            e.RecognizerLanguage.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (english is not null && engines.Count > 1)
        {
            // Run English first plus the primary language if different, keeping dark-pass overhead minimal.
            var selected = new List<OcrEngine> { english };
            if (!ReferenceEquals(engines[0], english))
            {
                selected.Add(engines[0]);
            }

            return selected;
        }

        return engines;
    }

    private static List<Rectangle> FindDarkRegions(Bitmap source)
    {
        Bitmap? converted = null;
        Bitmap target = source;
        if (source.PixelFormat != PixelFormat.Format32bppArgb)
        {
            converted = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(converted);
            g.DrawImage(source, 0, 0, source.Width, source.Height);
            target = converted;
        }

        try
        {
            const int cols = 80;
            const int rows = 60;
            int stepX = Math.Max(1, target.Width / cols);
            int stepY = Math.Max(1, target.Height / rows);
            int gridW = (target.Width + stepX - 1) / stepX;
            int gridH = (target.Height + stepY - 1) / stepY;
            var isDark = new bool[gridW, gridH];

            var rect = new Rectangle(0, 0, target.Width, target.Height);
            var data = target.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte[] rowBytes = new byte[target.Width * 4];
                for (int gy = 0; gy < gridH; gy++)
                {
                    int py = Math.Min(target.Height - 1, gy * stepY);
                    Marshal.Copy(IntPtr.Add(data.Scan0, py * data.Stride), rowBytes, 0, rowBytes.Length);
                    for (int gx = 0; gx < gridW; gx++)
                    {
                        int px = Math.Min(target.Width - 1, gx * stepX);
                        int offset = px * 4;
                        int b = rowBytes[offset];
                        int g = rowBytes[offset + 1];
                        int r = rowBytes[offset + 2];
                        int luma = (r * 299 + g * 587 + b * 114) / 1000;
                        if (luma < 65)
                        {
                            isDark[gx, gy] = true;
                        }
                    }
                }
            }
            finally
            {
                target.UnlockBits(data);
            }

            var visited = new bool[gridW, gridH];
            var regions = new List<Rectangle>();
            var queue = new Queue<(int X, int Y)>();

            for (int gy = 0; gy < gridH; gy++)
            {
                for (int gx = 0; gx < gridW; gx++)
                {
                    if (!isDark[gx, gy] || visited[gx, gy])
                    {
                        continue;
                    }

                    visited[gx, gy] = true;
                    queue.Enqueue((gx, gy));
                    int minX = gx, maxX = gx, minY = gy, maxY = gy;

                    while (queue.Count > 0)
                    {
                        var (cx, cy) = queue.Dequeue();
                        minX = Math.Min(minX, cx);
                        maxX = Math.Max(maxX, cx);
                        minY = Math.Min(minY, cy);
                        maxY = Math.Max(maxY, cy);

                        Span<(int dx, int dy)> dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];
                        foreach (var (dx, dy) in dirs)
                        {
                            int nx = cx + dx;
                            int ny = cy + dy;
                            if (nx >= 0 && nx < gridW && ny >= 0 && ny < gridH && isDark[nx, ny] && !visited[nx, ny])
                            {
                                visited[nx, ny] = true;
                                queue.Enqueue((nx, ny));
                            }
                        }
                    }

                    const int pad = 16;
                    int left = Math.Max(0, minX * stepX - pad);
                    int top = Math.Max(0, minY * stepY - pad);
                    int right = Math.Min(target.Width, (maxX + 1) * stepX + pad);
                    int bottom = Math.Min(target.Height, (maxY + 1) * stepY + pad);
                    var region = Rectangle.FromLTRB(left, top, right, bottom);

                    if (region.Width >= 100 && region.Height >= 28)
                    {
                        regions.Add(region);
                    }
                }
            }

            regions.Sort((a, b) => ((long)b.Width * b.Height).CompareTo((long)a.Width * a.Height));
            if (regions.Count > 4)
            {
                regions.RemoveRange(4, regions.Count - 4);
            }

            return regions;
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private static Bitmap CropBitmap(Bitmap source, Rectangle cropRect)
    {
        var cropped = new Bitmap(cropRect.Width, cropRect.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(cropped);
        g.DrawImage(source, new Rectangle(0, 0, cropRect.Width, cropRect.Height), cropRect, GraphicsUnit.Pixel);
        return cropped;
    }

    internal static Bitmap CreateLightContrastBitmap(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        const float c = 1.9f;
        const float rw = 0.55f * c;
        const float gw = 0.35f * c;
        const float bw = 0.10f * c;
        const float t = -0.72f;
        var colorMatrix = new ColorMatrix([
            [rw, rw, rw, 0f, 0f],
            [gw, gw, gw, 0f, 0f],
            [bw, bw, bw, 0f, 0f],
            [0f, 0f, 0f, 1f, 0f],
            [t, t, t, 0f, 1f]
        ]);
        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(colorMatrix);
        g.DrawImage(
            source,
            new Rectangle(0, 0, source.Width, source.Height),
            0,
            0,
            source.Width,
            source.Height,
            GraphicsUnit.Pixel,
            attrs);
        return result;
    }

    private static Bitmap CreateInvertedContrastBitmap(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        var colorMatrix = new ColorMatrix([
            [-1.25f, 0f, 0f, 0f, 0f],
            [0f, -1.25f, 0f, 0f, 0f],
            [0f, 0f, -1.25f, 0f, 0f],
            [0f, 0f, 0f, 1f, 0f],
            [1.12f, 1.12f, 1.12f, 0f, 1f]
        ]);
        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(colorMatrix);
        g.DrawImage(
            source,
            new Rectangle(0, 0, source.Width, source.Height),
            0,
            0,
            source.Width,
            source.Height,
            GraphicsUnit.Pixel,
            attrs);
        return result;
    }

    private static List<OcrEngine> CreateEngines()
    {
        var engines = new List<OcrEngine>();
        var addedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(OcrEngine? engine)
        {
            if (engine is null)
            {
                return;
            }

            string tag = engine.RecognizerLanguage.LanguageTag;
            if (addedTags.Add(tag))
            {
                engines.Add(engine);
            }
        }

        // Always include the user's primary profile language first.
        TryAdd(OcrEngine.TryCreateFromUserProfileLanguages());

        // Also include Russian and English if installed, so mixed RU/EN forms and tables are both recognized.
        foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
        {
            string tag = lang.LanguageTag;
            if (tag.StartsWith("ru", StringComparison.OrdinalIgnoreCase)
                || tag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                TryAdd(OcrEngine.TryCreateFromLanguage(lang));
            }
        }

        if (engines.Count == 0 && OcrEngine.AvailableRecognizerLanguages.Count > 0)
        {
            TryAdd(OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]));
        }

        return engines;
    }

    private static Bitmap UpscaleBitmap(Bitmap source, double factor)
    {
        int newWidth = Math.Max(1, (int)Math.Round(source.Width * factor));
        int newHeight = Math.Max(1, (int)Math.Round(source.Height * factor));
        var scaled = new Bitmap(newWidth, newHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(scaled);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.DrawImage(source, 0, 0, scaled.Width, scaled.Height);
        return scaled;
    }

    private static SoftwareBitmap CreateSoftwareBitmap(Bitmap source)
    {
        Bitmap? converted = null;
        Bitmap target = source;
        if (source.PixelFormat != PixelFormat.Format32bppArgb)
        {
            converted = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(converted);
            g.DrawImage(source, 0, 0, source.Width, source.Height);
            target = converted;
        }

        try
        {
            var rect = new Rectangle(0, 0, target.Width, target.Height);
            var data = target.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = target.Width * target.Height * 4;
                byte[] pixels = new byte[byteCount];
                int rowBytes = target.Width * 4;

                if (data.Stride == rowBytes)
                {
                    Marshal.Copy(data.Scan0, pixels, 0, byteCount);
                }
                else
                {
                    for (int y = 0; y < target.Height; y++)
                    {
                        IntPtr srcRow = IntPtr.Add(data.Scan0, y * data.Stride);
                        Marshal.Copy(srcRow, pixels, y * rowBytes, rowBytes);
                    }
                }

                return SoftwareBitmap.CreateCopyFromBuffer(
                    pixels.AsBuffer(),
                    BitmapPixelFormat.Bgra8,
                    target.Width,
                    target.Height,
                    BitmapAlphaMode.Premultiplied);
            }
            finally
            {
                target.UnlockBits(data);
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }
}
