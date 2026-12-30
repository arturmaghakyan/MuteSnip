using System.IO;
using System.Threading;
using System.Windows;
using MuteSnip.Capture;
using MuteSnip.Configuration;
using MuteSnip.Context;
using MuteSnip.Evidence;
using MuteSnip.Export;
using MuteSnip.Overlay;
using MuteSnip.Privacy;
using MuteSnip.Settings;
using MuteSnip.SystemIntegration;

namespace MuteSnip;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private GlobalHotkeyManager? _hotkeyManager;
    private TrayService? _trayService;
    private SettingsWindow? _settingsWindow;
    private ScreenCapturer? _capturer;
    private QaContextCollector? _contextCollector;
    private ScreenshotExporter? _exporter;
    private AppSettings? _settings;
    private DateTime _settingsLastWriteUtc;
    private CompiledCustomPiiRules _customPiiRules = CompiledCustomPiiRules.Empty;
    private readonly EvidenceSession _evidenceSession = new();
    private bool _evidenceModeArmed;
    private bool _isCapturing;
    private bool _isDelayPending;
    private bool _isOpenImageQueueRunning;
    private bool IsSessionBusy => _isCapturing || _isOpenImageQueueRunning || _isDelayPending;
    private QaContext? _lastContext;
    private string? _lastScreenshotFileName;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "MuteSnip_SingleInstance_Mutex", out bool isNewInstance);
        _ownsSingleInstanceMutex = isNewInstance;
        if (!isNewInstance)
        {
            System.Windows.MessageBox.Show(
                "MuteSnip is already running in the system tray.",
                "MuteSnip",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();
        _customPiiRules = CompiledCustomPiiRules.Compile(_settings.CustomPiiRules);
        if (!File.Exists(AppSettings.DefaultSettingsPath))
        {
            _settings.Save();
        }
        _settingsLastWriteUtc = GetSettingsLastWriteUtc();

        _capturer = new ScreenCapturer();
        _contextCollector = new QaContextCollector();
        _exporter = new ScreenshotExporter(
            _settings.OutputDirectory,
            _settings.FileNameMask,
            ScreenshotExporter.ParseFormat(_settings.ExportFormat),
            _settings.JpegQuality,
            _settings.ExportUpscale2x);

        _hotkeyManager = new GlobalHotkeyManager();
        _hotkeyManager.RegisterConfiguredHotkeys(_settings.EnablePrintScreen, _settings.CaptureHotkey);
        _hotkeyManager.CaptureRequested += TriggerCapture;

        string activeKeys = _hotkeyManager.GetActiveHotkeysLabel();
        _trayService = new TrayService(_exporter.OutputDirectory, activeKeys, StartupManager.IsEnabled());
        _trayService.CaptureRequested += TriggerCapture;
        _trayService.DelayedCaptureRequested += OnDelayedCaptureRequested;
        _trayService.CaptureEvidenceStepRequested += OnCaptureEvidenceStepRequested;
        _trayService.FinishEvidenceRequested += OnFinishEvidenceFromTrayRequested;
        _trayService.DiscardEvidenceRequested += OnDiscardEvidenceFromTrayRequested;
        _trayService.OpenImageRequested += OnOpenImageRequested;
        _trayService.PasteImageRequested += OnPasteImageRequested;
        _trayService.CopyLastMarkdownRequested += OnCopyLastMarkdownRequested;
        _trayService.OpenSettingsRequested += OnOpenSettingsRequested;
        _trayService.StartWithWindowsToggled += OnStartWithWindowsToggled;
        _trayService.ExitRequested += Shutdown;

        _trayService.ShowNotification(
            "MuteSnip is running",
            $"Press {activeKeys} or click the tray icon to capture a screenshot.");
    }

    private void OnOpenSettingsRequested()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        var current = AppSettings.Load();
        bool currentStartup = StartupManager.IsEnabled();
        var window = new SettingsWindow(current, currentStartup);
        _settingsWindow = window;

        void PersistAndApply(AppSettings updatedSettings, bool newStartup)
        {
            updatedSettings.Save();
            _settingsLastWriteUtc = GetSettingsLastWriteUtc();

            if (newStartup != currentStartup)
            {
                bool ok = StartupManager.SetEnabled(newStartup);
                currentStartup = StartupManager.IsEnabled();
                _trayService?.SetStartWithWindowsChecked(currentStartup);
                if (!ok)
                {
                    _trayService?.ShowNotification(
                        "Startup setting failed",
                        "Could not update Windows startup entry.");
                }
            }

            ApplyReloadedSettings(showNotification: false);
        }

        window.SettingsApplied += PersistAndApply;

        try
        {
            bool? saved = window.ShowDialog();
            if (saved == true && window.ResultSettings is not null)
            {
                PersistAndApply(window.ResultSettings, window.ResultStartWithWindows);
            }
        }
        finally
        {
            window.SettingsApplied -= PersistAndApply;
            _settingsWindow = null;
        }
    }

    private void RefreshSettingsIfChanged()
    {
        var currentWriteUtc = GetSettingsLastWriteUtc();
        if (currentWriteUtc != DateTime.MinValue && currentWriteUtc != _settingsLastWriteUtc)
        {
            ApplyReloadedSettings(showNotification: false);
        }
    }

    private void ApplyReloadedSettings(bool showNotification)
    {
        if (_hotkeyManager is null || _exporter is null)
        {
            return;
        }

        _settings = AppSettings.Load();
        _settingsLastWriteUtc = GetSettingsLastWriteUtc();
        _customPiiRules = CompiledCustomPiiRules.Compile(_settings.CustomPiiRules);
        _exporter.SetOutputDirectory(_settings.OutputDirectory);
        _exporter.SetFileNameMask(_settings.FileNameMask);
        _exporter.SetExportFormat(ScreenshotExporter.ParseFormat(_settings.ExportFormat), _settings.JpegQuality);
        _exporter.SetUpscale2x(_settings.ExportUpscale2x);
        _hotkeyManager.RegisterConfiguredHotkeys(_settings.EnablePrintScreen, _settings.CaptureHotkey);

        string activeKeys = _hotkeyManager.GetActiveHotkeysLabel();
        _trayService?.UpdateConfiguration(_exporter.OutputDirectory, activeKeys);
        if (showNotification)
        {
            string formatLabel = _exporter.Format == ExportImageFormat.Jpeg ? $"JPEG ({_exporter.JpegQuality}%)" : "PNG";
            _trayService?.ShowNotification("Settings reloaded", $"Format: {formatLabel} • Hotkeys: {activeKeys}");
        }
    }

    private static DateTime GetSettingsLastWriteUtc()
    {
        try
        {
            return File.Exists(AppSettings.DefaultSettingsPath)
                ? File.GetLastWriteTimeUtc(AppSettings.DefaultSettingsPath)
                : DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private async void OnDelayedCaptureRequested(int delaySeconds)
    {
        if (IsSessionBusy || _isDelayPending)
        {
            return;
        }

        _isDelayPending = true;
        try
        {
            _trayService?.ShowNotification(
                "Delayed capture",
                $"Capturing in {delaySeconds} seconds...");

            await Task.Delay(Math.Max(1, delaySeconds) * 1000);
            _isDelayPending = false;
            Dispatcher.Invoke(TriggerCapture);
        }
        finally
        {
            _isDelayPending = false;
        }
    }

    private void OnCopyLastMarkdownRequested()
    {
        if (_lastContext is null)
        {
            _trayService?.ShowNotification("Nothing to copy", "Take a screenshot first (Copy or Save).");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(ContextFormatter.FormatMarkdown(_lastContext, _lastScreenshotFileName));
            _trayService?.ShowNotification("Environment copied", "Markdown for the last screenshot is in the clipboard.");
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("Clipboard busy", ex.Message);
        }
    }

    private void OnStartWithWindowsToggled(bool enabled)
    {
        bool ok = StartupManager.SetEnabled(enabled);
        if (!ok)
        {
            _trayService?.SetStartWithWindowsChecked(StartupManager.IsEnabled());
            _trayService?.ShowNotification("Startup setting failed", "Could not update Windows startup entry.");
            return;
        }

        _trayService?.ShowNotification(
            "Start with Windows",
            enabled ? "Enabled — MuteSnip will launch automatically on sign-in." : "Disabled.");
    }

    private void OnOpenImageRequested()
    {
        if (IsSessionBusy)
        {
            return;
        }

        _isOpenImageQueueRunning = true;
        try
        {
            using var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = "Open image(s) in MuteSnip",
                Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = true
            };

            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            {
                return;
            }

            var selectedPaths = NormalizeOpenImagePaths(dialog.FileNames);
            if (selectedPaths.Count == 0)
            {
                return;
            }

            int totalCount = selectedPaths.Count;
            for (int i = 0; i < totalCount; i++)
            {
                string filePath = selectedPaths[i];
                string fileName = Path.GetFileName(filePath);
                System.Drawing.Bitmap copy;
                try
                {
                    copy = LoadImageAsArgb32(filePath);
                }
                catch (Exception ex)
                {
                    _trayService?.ShowNotification(
                        "Cannot open image",
                        totalCount > 1 ? $"{fileName}: {ex.Message}" : ex.Message);
                    continue;
                }

                var action = OpenBitmapInOverlay(copy, fileName, out bool failed, queueIndex: i + 1, queueTotal: totalCount);
                if (failed)
                {
                    break;
                }

                if (!ShouldContinueImageQueue(action, i, totalCount))
                {
                    if (action == OverlayAction.Cancel && i + 1 < totalCount)
                    {
                        int remaining = totalCount - (i + 1);
                        _trayService?.ShowNotification(
                            "Image queue cancelled",
                            $"Skipped {remaining} remaining {(remaining == 1 ? "image" : "images")}.");
                    }
                    break;
                }
            }
        }
        finally
        {
            _isOpenImageQueueRunning = false;
        }
    }

    private static System.Drawing.Bitmap LoadImageAsArgb32(string filePath)
    {
        using var loaded = new System.Drawing.Bitmap(filePath);
        var copy = new System.Drawing.Bitmap(loaded.Width, loaded.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var g = System.Drawing.Graphics.FromImage(copy);
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    internal static IReadOnlyList<string> NormalizeOpenImagePaths(IEnumerable<string>? rawPaths)
    {
        if (rawPaths is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (string? raw in rawPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string trimmed = raw.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    internal static bool ShouldContinueImageQueue(OverlayAction action, int currentIndex, int totalCount)
    {
        if (totalCount <= 1 || currentIndex < 0 || currentIndex + 1 >= totalCount)
        {
            return false;
        }

        return action is OverlayAction.Copy or OverlayAction.Save or OverlayAction.AddEvidenceStep;
    }

    private void OnPasteImageRequested()
    {
        if (IsSessionBusy)
        {
            return;
        }

        try
        {
            if (!System.Windows.Clipboard.ContainsImage())
            {
                _trayService?.ShowNotification("Clipboard has no image", "Copy an image first, then click Paste image from clipboard.");
                return;
            }

            var source = System.Windows.Clipboard.GetImage();
            if (source is null)
            {
                _trayService?.ShowNotification("Clipboard image unreadable", "Could not read bitmap from the clipboard.");
                return;
            }

            var bitmap = BitmapFromBitmapSource(source);
            OpenBitmapInOverlay(bitmap, "Clipboard", out _);
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("Paste failed", ex.Message);
        }
    }

    private OverlayAction OpenBitmapInOverlay(
        System.Drawing.Bitmap bitmap,
        string sourceLabel,
        out bool failed,
        int queueIndex = 0,
        int queueTotal = 0)
    {
        failed = false;
        if (_isCapturing || _capturer is null || _contextCollector is null || _exporter is null)
        {
            bitmap.Dispose();
            failed = true;
            return OverlayAction.Cancel;
        }

        _isCapturing = true;
        bool ownershipTransferred = false;
        try
        {
            RefreshSettingsIfChanged();
            var monitors = _capturer.ListMonitors();
            var primary = monitors.FirstOrDefault(m => m.IsPrimary);
            var workArea = primary?.PhysicalBounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            double primaryDpiScale = (primary is { DpiX: > 0 } ? primary.DpiX : 96u) / 96.0;
            int minStageW = (int)Math.Ceiling(960 * primaryDpiScale);
            int minStageH = (int)Math.Ceiling(640 * primaryDpiScale);
            var stagedBitmap = PrepareOpenedBitmapStage(
                bitmap,
                workArea,
                out var initialSelectionPhysicalRect,
                minStageWidth: minStageW,
                minStageHeight: minStageH);
            if (!ReferenceEquals(stagedBitmap, bitmap))
            {
                bitmap.Dispose();
                bitmap = stagedBitmap;
            }

            var displayBounds = ComputeFitToMonitorBounds(new System.Drawing.Size(bitmap.Width, bitmap.Height), workArea);

            using var captured = new CapturedScreen(bitmap, displayBounds);
            ownershipTransferred = true;
            var context = _contextCollector.CaptureForegroundContext(urlTimeout: TimeSpan.Zero) with
            {
                ProcessName = null,
                AppDisplayName = sourceLabel,
                AppVersion = null,
                WindowTitle = sourceLabel,
                BrowserUrl = null
            };

            return RunOverlaySession(
                captured,
                context,
                startPreSelected: true,
                queueIndex,
                queueTotal,
                initialSelectionPhysicalRect);
        }
        catch (Exception ex)
        {
            failed = true;
            _trayService?.ShowNotification("MuteSnip error", ex.Message);
            return OverlayAction.Cancel;
        }
        finally
        {
            if (!ownershipTransferred)
            {
                bitmap.Dispose();
            }

            _isCapturing = false;
        }
    }

    internal static System.Drawing.Bitmap PrepareOpenedBitmapStage(
        System.Drawing.Bitmap bitmap,
        System.Drawing.Rectangle monitorBounds,
        out System.Drawing.Rectangle? initialSelectionPhysicalRect,
        int minStageWidth = 960,
        int minStageHeight = 640,
        double maxFraction = 0.88)
    {
        int maxW = Math.Max(200, (int)Math.Floor(monitorBounds.Width * maxFraction));
        int maxH = Math.Max(150, (int)Math.Floor(monitorBounds.Height * maxFraction));
        int targetMinW = Math.Min(minStageWidth, maxW);
        int targetMinH = Math.Min(minStageHeight, maxH);

        if (bitmap.Width >= targetMinW && bitmap.Height >= targetMinH)
        {
            initialSelectionPhysicalRect = null;
            return bitmap;
        }

        int stageW = Math.Max(bitmap.Width, targetMinW);
        int stageH = Math.Max(bitmap.Height, targetMinH);
        int padX = (stageW - bitmap.Width) / 2;
        int padY = (stageH - bitmap.Height) / 2;

        var stage = new System.Drawing.Bitmap(stageW, stageH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var g = System.Drawing.Graphics.FromImage(stage);
            g.Clear(System.Drawing.Color.FromArgb(255, 24, 24, 24));
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImage(bitmap, padX, padY, bitmap.Width, bitmap.Height);
            initialSelectionPhysicalRect = new System.Drawing.Rectangle(padX, padY, bitmap.Width, bitmap.Height);
            return stage;
        }
        catch
        {
            stage.Dispose();
            throw;
        }
    }

    internal static System.Drawing.Rectangle ComputeFitToMonitorBounds(
        System.Drawing.Size imageSize,
        System.Drawing.Rectangle monitorBounds,
        double maxFraction = 0.88)
    {
        int imgW = Math.Max(1, imageSize.Width);
        int imgH = Math.Max(1, imageSize.Height);
        int maxW = Math.Max(200, (int)Math.Floor(monitorBounds.Width * maxFraction));
        int maxH = Math.Max(150, (int)Math.Floor(monitorBounds.Height * maxFraction));

        double scale = Math.Min(1.0, Math.Min((double)maxW / imgW, (double)maxH / imgH));
        int drawW = Math.Max(1, (int)Math.Round(imgW * scale));
        int drawH = Math.Max(1, (int)Math.Round(imgH * scale));

        int left = monitorBounds.Left + (monitorBounds.Width - drawW) / 2;
        int top = monitorBounds.Top + (monitorBounds.Height - drawH) / 2;
        return new System.Drawing.Rectangle(left, top, drawW, drawH);
    }

    private static System.Drawing.Bitmap BitmapFromBitmapSource(System.Windows.Media.Imaging.BitmapSource source)
    {
        using var ms = new MemoryStream();
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
        encoder.Save(ms);
        ms.Position = 0;

        using var loaded = new System.Drawing.Bitmap(ms);
        var copy = new System.Drawing.Bitmap(loaded.Width, loaded.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var g = System.Drawing.Graphics.FromImage(copy);
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    private void TriggerCapture()
    {
        if (IsSessionBusy || _capturer is null || _contextCollector is null || _exporter is null)
        {
            return;
        }

        _isCapturing = true;
        try
        {
            RefreshSettingsIfChanged();
            using var captured = _capturer.CaptureVirtualScreen(includeCursor: _settings?.IncludeCursor ?? true);
            var context = _contextCollector.CaptureForegroundContext();
            if ((_settings?.SanitizeContextUrl ?? true) && !string.IsNullOrWhiteSpace(context.BrowserUrl))
            {
                context = context with { BrowserUrl = UrlSanitizer.Sanitize(context.BrowserUrl) };
            }

            RunOverlaySession(captured, context, startPreSelected: false);
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("MuteSnip error", ex.Message);
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private OverlayAction RunOverlaySession(
        CapturedScreen captured,
        QaContext context,
        bool startPreSelected,
        int queueIndex = 0,
        int queueTotal = 0,
        System.Drawing.Rectangle? initialSelectionPhysicalRect = null)
    {
        if (_exporter is null)
        {
            return OverlayAction.Cancel;
        }

        bool includeFooter = _settings?.IncludeContextFooter ?? false;
        bool useSolidRedaction = _settings?.UseSolidRedaction ?? false;
        string annotationSize = _settings?.AnnotationSize ?? "M";
        bool autoBlurOnSelect = _settings?.AutoBlurOnSelect ?? false;
        string exportFormatLabel = _exporter.Format == ExportImageFormat.Jpeg ? "JPEG" : "PNG";

        var overlay = new OverlayWindow(
            captured,
            context,
            includeFooter,
            useSolidRedaction,
            annotationSize,
            _customPiiRules,
            autoBlurOnSelect,
            startPreSelected,
            exportFormatLabel,
            _evidenceSession.StepCount,
            _evidenceSession.HasSteps || _evidenceModeArmed,
            queueIndex,
            queueTotal,
            initialSelectionPhysicalRect);

        bool? dialogResult = overlay.ShowDialog();
        _evidenceModeArmed = false;

        if (_settings is not null &&
            (overlay.IncludeContextFooter != _settings.IncludeContextFooter
             || overlay.UseSolidRedaction != _settings.UseSolidRedaction
             || overlay.AnnotationSizeCode != _settings.AnnotationSize))
        {
            _settings.IncludeContextFooter = overlay.IncludeContextFooter;
            _settings.UseSolidRedaction = overlay.UseSolidRedaction;
            _settings.AnnotationSize = overlay.AnnotationSizeCode;
            _settings.Save();
            _settingsLastWriteUtc = GetSettingsLastWriteUtc();
        }

        if (dialogResult == true && overlay.CroppedResult is not null)
        {
            using var cropped = overlay.CroppedResult;
            _lastContext = overlay.CapturedContext;
            _lastScreenshotFileName = null;

            switch (overlay.Action)
            {
                case OverlayAction.Copy:
                    _exporter.Copy(cropped);
                    bool copyUpscaled = _exporter.Upscale2x && ScreenshotExporter.CanUpscale2x(cropped.Width, cropped.Height);
                    int copiedW = copyUpscaled ? cropped.Width * 2 : cropped.Width;
                    int copiedH = copyUpscaled ? cropped.Height * 2 : cropped.Height;
                    string copyScaleTag = copyUpscaled ? " · 2×" : string.Empty;
                    _trayService?.ShowNotification(
                        "Screenshot copied",
                        $"{copiedW}x{copiedH} px{copyScaleTag}. Tray: \"Copy last environment (MD)\" for the text block.");
                    break;

                case OverlayAction.Save:
                    var result = _exporter.Save(cropped);
                    _lastScreenshotFileName = Path.GetFileName(result.FilePath);
                    _trayService?.ShowNotification(
                        "Screenshot saved",
                        $"{Path.GetFileName(result.FilePath)} ({result.Width}x{result.Height} px)");
                    break;

                case OverlayAction.AddEvidenceStep:
                    AddStepToEvidenceSession(cropped, overlay.CapturedContext, overlay.EvidenceStepCaption, finishAfterAdd: false);
                    break;

                case OverlayAction.FinishEvidence:
                    AddStepToEvidenceSession(cropped, overlay.CapturedContext, overlay.EvidenceStepCaption, finishAfterAdd: true);
                    break;
            }

            return overlay.Action;
        }

        return OverlayAction.Cancel;
    }

    private void OnCaptureEvidenceStepRequested()
    {
        if (IsSessionBusy || _isDelayPending)
        {
            return;
        }

        if (!_evidenceSession.CanAddStep)
        {
            _trayService?.ShowNotification(
                "Evidence limit reached",
                $"Maximum {EvidenceSession.MaxSteps} steps collected. Finish or discard the current session first.");
            return;
        }

        _evidenceModeArmed = true;
        try
        {
            TriggerCapture();
        }
        finally
        {
            _evidenceModeArmed = false;
        }
    }

    private void OnFinishEvidenceFromTrayRequested()
    {
        if (IsSessionBusy)
        {
            return;
        }

        ExportActiveEvidenceSession();
    }

    private void OnDiscardEvidenceFromTrayRequested()
    {
        if (IsSessionBusy)
        {
            return;
        }

        DiscardActiveEvidenceSession();
    }

    private void AddStepToEvidenceSession(
        System.Drawing.Bitmap cropped,
        QaContext context,
        string? caption,
        bool finishAfterAdd)
    {
        if (_exporter is null)
        {
            return;
        }

        try
        {
            if (!_evidenceSession.CanAddStep)
            {
                _trayService?.ShowNotification(
                    "Evidence limit reached",
                    $"Maximum {EvidenceSession.MaxSteps} steps already collected. Exporting current session.");
                ExportActiveEvidenceSession();
                return;
            }

            var step = _evidenceSession.AddStep(
                cropped,
                context,
                _exporter.Format,
                _exporter.JpegQuality,
                caption,
                _exporter.Upscale2x);
            _evidenceModeArmed = false;
            _trayService?.UpdateEvidenceState(_evidenceSession.StepCount);

            if (finishAfterAdd || !_evidenceSession.CanAddStep)
            {
                ExportActiveEvidenceSession();
                return;
            }

            string keys = _hotkeyManager?.GetActiveHotkeysLabel() ?? "capture hotkey";
            _trayService?.ShowNotification(
                $"Evidence step {step.StepNumber} recorded",
                $"Press {keys} for step {_evidenceSession.NextStepNumber}, or finish from the tray menu.");
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("Evidence step failed", ex.Message);
        }
    }

    private void ExportActiveEvidenceSession()
    {
        if (_exporter is null || !_evidenceSession.HasSteps)
        {
            _trayService?.ShowNotification("No Evidence steps", "Record at least one step first (Ctrl+Enter in editor).");
            return;
        }

        try
        {
            var exported = _evidenceSession.Export(_exporter.OutputDirectory);
            _evidenceModeArmed = false;
            _trayService?.UpdateEvidenceState(0);

            bool copiedToClipboard = false;
            try
            {
                System.Windows.Clipboard.SetText(exported.Markdown);
                copiedToClipboard = true;
            }
            catch
            {
                // Clipboard may be temporarily locked by another process; files on disk remain intact.
            }

            string folderName = Path.GetFileName(exported.DirectoryPath);
            string stepWord = exported.StepCount == 1 ? "step" : "steps";
            string clipboardNote = copiedToClipboard ? "Markdown copied to clipboard." : "Saved EVIDENCE.md to folder.";
            _trayService?.ShowNotification(
                $"Evidence exported ({exported.StepCount} {stepWord})",
                $"{folderName}\\EVIDENCE.md • {clipboardNote}");
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("Evidence export failed", ex.Message);
        }
    }

    private void DiscardActiveEvidenceSession()
    {
        int count = _evidenceSession.StepCount;
        _evidenceSession.Clear();
        _evidenceModeArmed = false;
        _trayService?.UpdateEvidenceState(0);

        if (count > 0)
        {
            _trayService?.ShowNotification(
                "Evidence session discarded",
                $"Cleared {count} {(count == 1 ? "step" : "steps")} without writing files.");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeyManager?.Dispose();
        _trayService?.Dispose();
        if (_ownsSingleInstanceMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
            _ownsSingleInstanceMutex = false;
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
