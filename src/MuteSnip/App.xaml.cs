using System.IO;
using System.Threading;
using System.Windows;
using MuteSnip.Capture;
using MuteSnip.Configuration;
using MuteSnip.Context;
using MuteSnip.Export;
using MuteSnip.Overlay;
using MuteSnip.Privacy;
using MuteSnip.SystemIntegration;

namespace MuteSnip;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private GlobalHotkeyManager? _hotkeyManager;
    private TrayService? _trayService;
    private ScreenCapturer? _capturer;
    private QaContextCollector? _contextCollector;
    private ScreenshotExporter? _exporter;
    private AppSettings? _settings;
    private bool _isCapturing;
    private bool _isDelayPending;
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
        if (!File.Exists(AppSettings.DefaultSettingsPath))
        {
            _settings.Save();
        }

        _capturer = new ScreenCapturer();
        _contextCollector = new QaContextCollector();
        _exporter = new ScreenshotExporter(_settings.OutputDirectory, _settings.FileNameMask);

        _hotkeyManager = new GlobalHotkeyManager();
        _hotkeyManager.RegisterConfiguredHotkeys(_settings.EnablePrintScreen, _settings.CaptureHotkey);
        _hotkeyManager.CaptureRequested += TriggerCapture;

        string activeKeys = _hotkeyManager.GetActiveHotkeysLabel();
        _trayService = new TrayService(_exporter.OutputDirectory, activeKeys, StartupManager.IsEnabled());
        _trayService.CaptureRequested += TriggerCapture;
        _trayService.DelayedCaptureRequested += OnDelayedCaptureRequested;
        _trayService.CopyLastMarkdownRequested += OnCopyLastMarkdownRequested;
        _trayService.OutputDirectoryChanged += OnOutputDirectoryChanged;
        _trayService.OpenSettingsRequested += OnOpenSettingsRequested;
        _trayService.ReloadSettingsRequested += OnReloadSettingsRequested;
        _trayService.StartWithWindowsToggled += OnStartWithWindowsToggled;
        _trayService.ExitRequested += Shutdown;

        _trayService.ShowNotification(
            "MuteSnip is running",
            $"Press {activeKeys} or click the tray icon to capture a screenshot.");
    }

    private void OnOutputDirectoryChanged(string newDirectory)
    {
        if (_settings is null || _exporter is null)
        {
            return;
        }

        _settings.OutputDirectory = newDirectory;
        _settings.Save();
        _exporter.SetOutputDirectory(newDirectory);

        _trayService?.ShowNotification("Save folder updated", newDirectory);
    }

    private void OnOpenSettingsRequested()
    {
        if (_settings is null)
        {
            return;
        }

        try
        {
            if (!File.Exists(AppSettings.DefaultSettingsPath))
            {
                _settings.Save();
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppSettings.DefaultSettingsPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _trayService?.ShowNotification("Cannot open settings", ex.Message);
        }
    }

    private void OnReloadSettingsRequested()
    {
        if (_hotkeyManager is null || _exporter is null)
        {
            return;
        }

        _settings = AppSettings.Load();
        _exporter.SetOutputDirectory(_settings.OutputDirectory);
        _exporter.SetFileNameMask(_settings.FileNameMask);
        _hotkeyManager.RegisterConfiguredHotkeys(_settings.EnablePrintScreen, _settings.CaptureHotkey);

        string activeKeys = _hotkeyManager.GetActiveHotkeysLabel();
        _trayService?.UpdateConfiguration(_exporter.OutputDirectory, activeKeys);
        _trayService?.ShowNotification("Settings reloaded", $"Active hotkeys: {activeKeys}");
    }

    private async void OnDelayedCaptureRequested(int delaySeconds)
    {
        if (_isCapturing || _isDelayPending)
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

    private void TriggerCapture()
    {
        if (_isCapturing || _capturer is null || _contextCollector is null || _exporter is null)
        {
            return;
        }

        _isCapturing = true;
        try
        {
            using var captured = _capturer.CaptureVirtualScreen(includeCursor: true);
            var context = _contextCollector.CaptureForegroundContext();
            if ((_settings?.SanitizeContextUrl ?? true) && !string.IsNullOrWhiteSpace(context.BrowserUrl))
            {
                context = context with { BrowserUrl = UrlSanitizer.Sanitize(context.BrowserUrl) };
            }
            bool includeFooter = _settings?.IncludeContextFooter ?? false;
            bool useSolidRedaction = _settings?.UseSolidRedaction ?? false;
            string annotationSize = _settings?.AnnotationSize ?? "M";

            var overlay = new OverlayWindow(captured, context, includeFooter, useSolidRedaction, annotationSize);

            bool? dialogResult = overlay.ShowDialog();
            if (_settings is not null &&
                (overlay.IncludeContextFooter != _settings.IncludeContextFooter
                 || overlay.UseSolidRedaction != _settings.UseSolidRedaction
                 || overlay.AnnotationSizeCode != _settings.AnnotationSize))
            {
                _settings.IncludeContextFooter = overlay.IncludeContextFooter;
                _settings.UseSolidRedaction = overlay.UseSolidRedaction;
                _settings.AnnotationSize = overlay.AnnotationSizeCode;
                _settings.Save();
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
                        _trayService?.ShowNotification(
                            "Screenshot copied",
                            $"{cropped.Width}x{cropped.Height} px. Tray: \"Copy last environment (MD)\" for the text block.");
                        break;

                    case OverlayAction.Save:
                        var result = _exporter.Save(cropped);
                        _lastScreenshotFileName = Path.GetFileName(result.FilePath);
                        _trayService?.ShowNotification(
                            "Screenshot saved",
                            $"{Path.GetFileName(result.FilePath)} ({result.Width}x{result.Height} px)");
                        break;
                }
            }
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
