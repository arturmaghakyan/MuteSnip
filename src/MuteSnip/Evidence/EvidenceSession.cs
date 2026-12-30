using System.Drawing;
using System.IO;
using System.Text;
using MuteSnip.Context;
using MuteSnip.Export;

namespace MuteSnip.Evidence;

public sealed record EvidenceStep(
    int StepNumber,
    string FileName,
    byte[] ImageBytes,
    int Width,
    int Height,
    QaContext Context,
    string? Caption);

public sealed record EvidenceExportResult(
    string DirectoryPath,
    string ReportFilePath,
    string Markdown,
    IReadOnlyList<string> StepFilePaths,
    int StepCount);

public sealed class EvidenceSession
{
    public const int MaxSteps = 20;
    public const int MaxCaptionLength = 160;
    public const string ReportFileName = "EVIDENCE.md";

    private readonly List<EvidenceStep> _steps = [];

    public DateTime? StartedAt { get; private set; }
    public int StepCount => _steps.Count;
    public bool HasSteps => _steps.Count > 0;
    public bool CanAddStep => _steps.Count < MaxSteps;
    public int NextStepNumber => _steps.Count + 1;
    public IReadOnlyList<EvidenceStep> Steps => _steps;

    public EvidenceStep AddStep(
        Bitmap croppedBitmap,
        QaContext context,
        ExportImageFormat format = ExportImageFormat.Png,
        int jpegQuality = ScreenshotExporter.DefaultJpegQuality,
        string? caption = null,
        bool upscale2x = false)
    {
        ArgumentNullException.ThrowIfNull(croppedBitmap);
        ArgumentNullException.ThrowIfNull(context);

        if (_steps.Count >= MaxSteps)
        {
            throw new InvalidOperationException($"An Evidence session supports at most {MaxSteps} steps.");
        }

        var exportBitmap = ScreenshotExporter.PrepareForExport(croppedBitmap, upscale2x, out bool ownsExportBitmap);
        byte[] encoded;
        int exportWidth;
        int exportHeight;
        try
        {
            encoded = ScreenshotExporter.EncodeBitmap(exportBitmap, format, jpegQuality);
            exportWidth = exportBitmap.Width;
            exportHeight = exportBitmap.Height;
        }
        finally
        {
            if (ownsExportBitmap)
            {
                exportBitmap.Dispose();
            }
        }

        int stepNumber = _steps.Count + 1;
        string extension = format == ExportImageFormat.Jpeg ? ".jpg" : ".png";
        string fileName = $"step-{stepNumber:D2}{extension}";
        string? normalizedCaption = NormalizeCaption(caption);

        var effectiveContext = context.SelectionWidth > 0 && context.SelectionHeight > 0
            ? context
            : context.WithSelectionSize(croppedBitmap.Width, croppedBitmap.Height);

        StartedAt ??= effectiveContext.Timestamp;

        var step = new EvidenceStep(
            stepNumber,
            fileName,
            encoded,
            exportWidth,
            exportHeight,
            effectiveContext,
            normalizedCaption);

        _steps.Add(step);
        return step;
    }

    public EvidenceExportResult Export(string baseOutputDirectory, DateTime? folderTimestampOverride = null)
    {
        if (!HasSteps)
        {
            throw new InvalidOperationException("Cannot export an empty Evidence session.");
        }

        string rootDir = string.IsNullOrWhiteSpace(baseOutputDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MuteSnip")
            : baseOutputDirectory;

        Directory.CreateDirectory(rootDir);

        DateTime folderTimestamp = folderTimestampOverride ?? StartedAt ?? _steps[0].Context.Timestamp;
        string folderName = $"Evidence_{folderTimestamp:yyyy-MM-dd_HH-mm-ss}";
        string stagingDir = Path.Combine(rootDir, $".evidence_staging_{Guid.NewGuid():N}");
        string? committedDir = null;

        try
        {
            Directory.CreateDirectory(stagingDir);

            foreach (var step in _steps)
            {
                string stagingStepPath = Path.Combine(stagingDir, step.FileName);
                File.WriteAllBytes(stagingStepPath, step.ImageBytes);
            }

            string markdown = ContextFormatter.FormatEvidenceMarkdown(_steps);
            string stagingReportPath = Path.Combine(stagingDir, ReportFileName);
            File.WriteAllText(stagingReportPath, markdown + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string targetDir = EnsureUniqueDirectoryPath(Path.Combine(rootDir, folderName));
            Directory.Move(stagingDir, targetDir);
            committedDir = targetDir;

            var writtenFiles = new List<string>(_steps.Count);
            foreach (var step in _steps)
            {
                writtenFiles.Add(Path.Combine(committedDir, step.FileName));
            }

            string reportPath = Path.Combine(committedDir, ReportFileName);
            int exportedCount = _steps.Count;
            Clear();

            return new EvidenceExportResult(
                committedDir,
                reportPath,
                markdown,
                writtenFiles,
                exportedCount);
        }
        catch
        {
            if (committedDir is null && Directory.Exists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup of temporary staging folder.
                }
            }

            throw;
        }
    }

    public void Clear()
    {
        _steps.Clear();
        StartedAt = null;
    }

    public static string? NormalizeCaption(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var parts = raw.Trim()
            .Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string singleLine = string.Join(' ', parts).Trim();
        if (string.IsNullOrWhiteSpace(singleLine))
        {
            return null;
        }

        if (singleLine.Length <= MaxCaptionLength)
        {
            return singleLine;
        }

        int cutLength = char.IsHighSurrogate(singleLine[MaxCaptionLength - 1])
            ? MaxCaptionLength - 1
            : MaxCaptionLength;
        return singleLine[..cutLength].TrimEnd();
    }

    private static string EnsureUniqueDirectoryPath(string directoryPath)
    {
        if (!Directory.Exists(directoryPath) && !File.Exists(directoryPath))
        {
            return directoryPath;
        }

        int counter = 1;
        string candidate;
        do
        {
            candidate = $"{directoryPath}_{counter}";
            counter++;
        } while (Directory.Exists(candidate) || File.Exists(candidate));

        return candidate;
    }
}
