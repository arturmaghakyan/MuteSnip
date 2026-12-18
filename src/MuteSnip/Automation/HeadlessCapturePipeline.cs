using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using MuteSnip.Annotations;
using MuteSnip.Capture;
using MuteSnip.Configuration;
using MuteSnip.Context;
using MuteSnip.Export;
using MuteSnip.Privacy;

namespace MuteSnip.Automation;

public enum HeadlessCaptureTarget
{
    AllMonitors,
    PrimaryMonitor,
    MonitorIndex,
    ActiveWindow,
    Window,
    InputFile
}

public sealed record HeadlessCaptureRequest
{
    public HeadlessCaptureTarget Target { get; init; } = HeadlessCaptureTarget.AllMonitors;
    public int? MonitorIndex { get; init; }
    public string? WindowTitle { get; init; }
    public string? WindowProcessName { get; init; }
    public long? WindowHandle { get; init; }
    public Rectangle? Region { get; init; }
    public string? InputFilePath { get; init; }
    public string? OutputFilePath { get; init; }
    public ExportImageFormat? ExportFormat { get; init; }
    public int? JpegQuality { get; init; }
    public bool SaveToFile { get; init; } = true;
    public bool ReturnPngBytes { get; init; } = false;
    public int? MaxReturnDimension { get; init; }
    public int DelaySeconds { get; init; } = 0;
    public bool IncludeCursor { get; init; } = true;
    public bool AutoBlur { get; init; } = false;
    public bool FailIfOcrUnavailable { get; init; } = false;
    public RedactionStyle RedactionStyle { get; init; } = RedactionStyle.Mosaic;
    public bool IncludeFooter { get; init; } = false;
    public bool CollectContext { get; init; } = false;
    public AppSettings? Settings { get; init; }
    public CompiledCustomPiiRules? CustomPiiRules { get; init; }
}

public sealed record HeadlessCaptureResult(
    string? SavedPath,
    int Width,
    int Height,
    int ReturnedWidth,
    int ReturnedHeight,
    byte[]? PngBytes,
    int PiiRedactedCount,
    IReadOnlyList<string> PiiCategories,
    bool AutoBlurApplied,
    RedactionStyle RedactionStyle,
    QaContext? Context,
    IReadOnlyList<string> Warnings);

public sealed class HeadlessCapturePipeline
{
    private readonly ScreenCapturer _capturer;
    private readonly QaContextCollector _contextCollector;
    private readonly WindowsOcrService _ocrService;

    public HeadlessCapturePipeline(
        ScreenCapturer? capturer = null,
        QaContextCollector? contextCollector = null,
        WindowsOcrService? ocrService = null)
    {
        _capturer = capturer ?? new ScreenCapturer();
        _contextCollector = contextCollector ?? new QaContextCollector();
        _ocrService = ocrService ?? new WindowsOcrService();
    }

    public async Task<HeadlessCaptureResult> ExecuteAsync(
        HeadlessCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = request.Settings ?? AppSettings.Load();
        var customRules = request.CustomPiiRules ?? CompiledCustomPiiRules.Compile(settings.CustomPiiRules);
        var warnings = new List<string>(customRules.Warnings);

        if (request.AutoBlur && request.FailIfOcrUnavailable && !WindowsOcrService.HasAvailableLanguages())
        {
            throw new InvalidOperationException(
                "Windows OCR has no available language packs installed. Refusing to return an unredacted capture (fail-closed). Install a Windows language pack with OCR support.");
        }

        if (request.DelaySeconds > 0)
        {
            int clampedDelay = Math.Clamp(request.DelaySeconds, 0, 60);
            await Task.Delay(TimeSpan.FromSeconds(clampedDelay), cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        QaContext? qaContext = null;
        if (request.Target != HeadlessCaptureTarget.InputFile && (request.IncludeFooter || request.CollectContext))
        {
            qaContext = _contextCollector.CaptureForegroundContext();
            if (settings.SanitizeContextUrl && !string.IsNullOrWhiteSpace(qaContext.BrowserUrl))
            {
                qaContext = qaContext with { BrowserUrl = UrlSanitizer.Sanitize(qaContext.BrowserUrl) };
            }
        }

        using Bitmap sourceBitmap = AcquireSourceBitmap(request);
        Bitmap workingBitmap = sourceBitmap;
        bool ownsWorkingBitmap = false;

        try
        {
            int piiCount = 0;
            var piiCategories = new List<string>();

            if (request.AutoBlur)
            {
                using var scanClone = (Bitmap)workingBitmap.Clone();
                var ocrLines = await Task.Run(() => _ocrService.RecognizeAsync(scanClone), cancellationToken).ConfigureAwait(false);
                var matches = PiiDetector.Detect(
                    ocrLines,
                    new Size(workingBitmap.Width, workingBitmap.Height),
                    customRules: customRules);

                piiCount = matches.Count;
                if (matches.Count > 0)
                {
                    var distinctCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var doc = new AnnotationDocument
                    {
                        IsBlurEnabled = true,
                        RedactionStyle = request.RedactionStyle
                    };

                    foreach (var match in matches)
                    {
                        distinctCategories.Add(match.Category);
                        doc.AddBlurRegion(match.Bounds, strength: 14, label: match.Category);
                    }

                    piiCategories.AddRange(distinctCategories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

                    var rendered = AnnotationRenderer.Render(workingBitmap, doc);
                    if (ownsWorkingBitmap)
                    {
                        workingBitmap.Dispose();
                    }

                    workingBitmap = rendered;
                    ownsWorkingBitmap = true;
                }
            }

            if (request.IncludeFooter && qaContext is not null)
            {
                var updatedContext = qaContext.WithSelectionSize(workingBitmap.Width, workingBitmap.Height);
                qaContext = updatedContext;
                var withFooter = ContextFooterRenderer.AppendFooter(workingBitmap, updatedContext);
                if (ownsWorkingBitmap)
                {
                    workingBitmap.Dispose();
                }

                workingBitmap = withFooter;
                ownsWorkingBitmap = true;
            }

            string? savedPath = null;
            if (request.SaveToFile)
            {
                var configuredFormat = ScreenshotExporter.ParseFormat(settings.ExportFormat);
                int effectiveQuality = Math.Clamp(request.JpegQuality ?? settings.JpegQuality, 50, 100);
                if (!string.IsNullOrWhiteSpace(request.OutputFilePath))
                {
                    var effectiveFormat = request.ExportFormat
                        ?? ScreenshotExporter.InferFormatFromPath(request.OutputFilePath, configuredFormat);
                    savedPath = SaveAtomically(workingBitmap, request.OutputFilePath, effectiveFormat, effectiveQuality);
                }
                else
                {
                    var effectiveFormat = request.ExportFormat ?? configuredFormat;
                    var exporter = new ScreenshotExporter(settings.OutputDirectory, settings.FileNameMask, effectiveFormat, effectiveQuality);
                    var exportResult = exporter.Save(workingBitmap);
                    savedPath = exportResult.FilePath;
                }
            }

            byte[]? pngBytes = null;
            int returnedWidth = workingBitmap.Width;
            int returnedHeight = workingBitmap.Height;

            if (request.ReturnPngBytes)
            {
                (pngBytes, returnedWidth, returnedHeight) = EncodePngBytes(workingBitmap, request.MaxReturnDimension);
            }

            return new HeadlessCaptureResult(
                SavedPath: savedPath,
                Width: workingBitmap.Width,
                Height: workingBitmap.Height,
                ReturnedWidth: returnedWidth,
                ReturnedHeight: returnedHeight,
                PngBytes: pngBytes,
                PiiRedactedCount: piiCount,
                PiiCategories: piiCategories,
                AutoBlurApplied: request.AutoBlur,
                RedactionStyle: request.RedactionStyle,
                Context: qaContext,
                Warnings: warnings);
        }
        finally
        {
            if (ownsWorkingBitmap)
            {
                workingBitmap.Dispose();
            }
        }
    }

    private Bitmap AcquireSourceBitmap(HeadlessCaptureRequest request)
    {
        if (request.Target == HeadlessCaptureTarget.InputFile)
        {
            if (string.IsNullOrWhiteSpace(request.InputFilePath) || !File.Exists(request.InputFilePath))
            {
                throw new FileNotFoundException("Input image file was not found.", request.InputFilePath);
            }

            using var loaded = new Bitmap(request.InputFilePath);
            var copy = new Bitmap(loaded.Width, loaded.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(copy))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
            }

            if (request.Region is { } cropRect)
            {
                try
                {
                    return CropBitmap(copy, cropRect);
                }
                finally
                {
                    copy.Dispose();
                }
            }

            return copy;
        }

        if (request.Region is { } directRegion && request.Target == HeadlessCaptureTarget.AllMonitors)
        {
            using var regionScreen = _capturer.CaptureRegion(directRegion, request.IncludeCursor);
            return (Bitmap)regionScreen.Image.Clone();
        }

        CapturedScreen captured = request.Target switch
        {
            HeadlessCaptureTarget.ActiveWindow => _capturer.CaptureActiveWindow(request.IncludeCursor),
            HeadlessCaptureTarget.Window => CaptureBackgroundWindow(request),
            HeadlessCaptureTarget.PrimaryMonitor => CaptureMonitorByPredicate(m => m.IsPrimary, request.IncludeCursor),
            HeadlessCaptureTarget.MonitorIndex => CaptureMonitorByIndex(request.MonitorIndex ?? 0, request.IncludeCursor),
            _ => _capturer.CaptureVirtualScreen(request.IncludeCursor)
        };

        using (captured)
        {
            if (request.Region is { } cropRect)
            {
                return CropBitmap(captured.Image, cropRect);
            }

            return (Bitmap)captured.Image.Clone();
        }
    }

    private CapturedScreen CaptureBackgroundWindow(HeadlessCaptureRequest request)
    {
        var window = _capturer.FindWindow(request.WindowTitle, request.WindowProcessName, request.WindowHandle);
        return _capturer.CaptureWindow(new IntPtr(window.Handle));
    }

    private CapturedScreen CaptureMonitorByPredicate(Func<MonitorInfo, bool> predicate, bool includeCursor)
    {
        var monitors = _capturer.ListMonitors();
        var match = monitors.FirstOrDefault(predicate)
            ?? throw new InvalidOperationException("Could not locate the requested monitor.");
        return _capturer.CaptureRegion(match.PhysicalBounds, includeCursor);
    }

    private CapturedScreen CaptureMonitorByIndex(int index, bool includeCursor)
    {
        var monitors = _capturer.ListMonitors();
        if (index < 0 || index >= monitors.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                $"Monitor index {index} is out of range. Available monitors: 0..{Math.Max(0, monitors.Count - 1)}.");
        }

        return _capturer.CaptureRegion(monitors[index].PhysicalBounds, includeCursor);
    }

    internal static Bitmap CropBitmap(Bitmap source, Rectangle region)
    {
        var bounds = Rectangle.Intersect(region, new Rectangle(0, 0, source.Width, source.Height));
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(region),
                $"Crop region ({region.X},{region.Y},{region.Width},{region.Height}) is outside the image bounds ({source.Width}x{source.Height}).");
        }

        var cropped = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(cropped);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(source, new Rectangle(0, 0, bounds.Width, bounds.Height), bounds, GraphicsUnit.Pixel);
        return cropped;
    }

    internal static string SaveAtomically(
        Bitmap bitmap,
        string outputPath,
        ExportImageFormat format = ExportImageFormat.Png,
        int jpegQuality = ScreenshotExporter.DefaultJpegQuality)
    {
        string fullPath = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = Path.Combine(
            dir ?? Directory.GetCurrentDirectory(),
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            ScreenshotExporter.SaveBitmap(bitmap, tempPath, format, jpegQuality);
            File.Move(tempPath, fullPath, overwrite: true);
            return fullPath;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup of temp file
            }

            throw;
        }
    }

    internal static (byte[] Bytes, int Width, int Height) EncodePngBytes(Bitmap bitmap, int? maxDimension)
    {
        Bitmap target = bitmap;
        Bitmap? resized = null;

        try
        {
            if (maxDimension is > 0)
            {
                int longest = Math.Max(bitmap.Width, bitmap.Height);
                if (longest > maxDimension.Value)
                {
                    double scale = (double)maxDimension.Value / longest;
                    int newWidth = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
                    int newHeight = Math.Max(1, (int)Math.Round(bitmap.Height * scale));

                    resized = new Bitmap(newWidth, newHeight, PixelFormat.Format32bppArgb);
                    using var g = Graphics.FromImage(resized);
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(bitmap, 0, 0, newWidth, newHeight);
                    target = resized;
                }
            }

            using var ms = new MemoryStream();
            target.Save(ms, ImageFormat.Png);
            return (ms.ToArray(), target.Width, target.Height);
        }
        finally
        {
            resized?.Dispose();
        }
    }
}
