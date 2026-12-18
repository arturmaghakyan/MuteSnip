using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MuteSnip.Automation;
using MuteSnip.Configuration;

namespace MuteSnip.Cli;

public static class CliRunner
{
    private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static int Run(CliParseResult parsed)
    {
        bool attachedConsole = TryAttachParentConsoleIfInteractive();
        try
        {
            TrySetUtf8ConsoleEncoding();

            using var cts = new CancellationTokenSource();
            ConsoleCancelEventHandler cancelHandler = (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;

            try
            {
                return RunCoreAsync(parsed, Console.Out, Console.Error, cts.Token).GetAwaiter().GetResult();
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }
        finally
        {
            if (attachedConsole)
            {
                FreeConsole();
            }
        }
    }

    internal static async Task<int> RunCoreAsync(
        CliParseResult parsed,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default,
        HeadlessCapturePipeline? pipeline = null,
        AppSettings? settings = null)
    {
        switch (parsed.Kind)
        {
            case CliCommandKind.Help:
                await stdout.WriteLineAsync(GetHelpText()).ConfigureAwait(false);
                return 0;

            case CliCommandKind.Version:
                await stdout.WriteLineAsync($"MuteSnip {GetVersionString()}").ConfigureAwait(false);
                return 0;

            case CliCommandKind.Error:
                await stderr.WriteLineAsync($"Error: {parsed.ErrorMessage}").ConfigureAwait(false);
                return 2;

            case CliCommandKind.Capture:
            case CliCommandKind.Redact:
                break;

            default:
                await stderr.WriteLineAsync($"Error: Unsupported CLI command '{parsed.Kind}'.").ConfigureAwait(false);
                return 2;
        }

        try
        {
            var effectiveSettings = settings ?? AppSettings.Load();
            var effectivePipeline = pipeline ?? new HeadlessCapturePipeline();

            var request = new HeadlessCaptureRequest
            {
                Target = parsed.Target,
                MonitorIndex = parsed.MonitorIndex,
                WindowTitle = parsed.WindowTitle,
                WindowProcessName = parsed.WindowProcessName,
                Region = parsed.Region,
                InputFilePath = parsed.InputPath,
                OutputFilePath = parsed.OutputPath,
                ExportFormat = parsed.ExportFormat,
                JpegQuality = parsed.JpegQuality,
                SaveToFile = true,
                ReturnPngBytes = false,
                DelaySeconds = parsed.DelaySeconds,
                IncludeCursor = parsed.IncludeCursor,
                AutoBlur = parsed.AutoBlur,
                FailIfOcrUnavailable = false,
                RedactionStyle = parsed.RedactionStyle,
                IncludeFooter = parsed.IncludeFooter,
                CollectContext = parsed.IncludeFooter || parsed.JsonOutput,
                Settings = effectiveSettings
            };

            var result = await effectivePipeline.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);

            if (parsed.JsonOutput)
            {
                var payload = new
                {
                    path = result.SavedPath,
                    width = result.Width,
                    height = result.Height,
                    autoBlur = result.AutoBlurApplied,
                    redactionStyle = result.RedactionStyle.ToString().ToLowerInvariant(),
                    piiCount = result.PiiRedactedCount,
                    piiCategories = result.PiiCategories,
                    warnings = result.Warnings,
                    context = result.Context is null
                        ? null
                        : new
                        {
                            timestamp = result.Context.Timestamp,
                            osVersion = result.Context.OsVersion,
                            appName = result.Context.AppDisplayName ?? result.Context.ProcessName,
                            appVersion = result.Context.AppVersion,
                            appLabel = result.Context.AppLabel,
                            windowTitle = result.Context.WindowTitle,
                            browserUrl = result.Context.BrowserUrl,
                            dpiPercent = result.Context.DpiPercent
                        }
                };
                await stdout.WriteLineAsync(JsonSerializer.Serialize(payload, JsonOptions)).ConfigureAwait(false);
            }
            else
            {
                await stdout.WriteLineAsync(result.SavedPath ?? string.Empty).ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            await stderr.WriteLineAsync("Cancelled.").ConfigureAwait(false);
            return 130;
        }
        catch (Exception ex)
        {
            if (parsed.JsonOutput)
            {
                var errPayload = new { error = ex.Message };
                await stderr.WriteLineAsync(JsonSerializer.Serialize(errPayload, JsonOptions)).ConfigureAwait(false);
            }
            else
            {
                await stderr.WriteLineAsync($"Error: {ex.Message}").ConfigureAwait(false);
            }

            return 1;
        }
    }

    public static string GetVersionString()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "1.1.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    public static string GetHelpText() =>
        """
        MuteSnip — Offline Windows screenshot, QA context, and on-device PII redaction utility.

        Usage:
          MuteSnip.exe                           Start tray application (default GUI mode)
          MuteSnip.exe capture [options]         Headless screen capture (bypasses tray singleton)
          MuteSnip.exe redact [options]          Redact PII in an existing PNG/image file offline
          MuteSnip.exe mcp                       Start local Privacy-Safe MCP server over stdio
          MuteSnip.exe --help | --version        Show help or version

        Capture options:
          -o, --out <path>                       Output file path (default: settings.json OutputDirectory)
          --format <png|jpeg>                    Output image format (default: settings.json ExportFormat or --out ext)
          --quality <50..100>                    JPEG quality when saving JPEG (default: 90)
          --auto-blur                            Run on-device Windows OCR + PII redaction
          --solid                                Use irreversible solid fill (#0F172A) instead of mosaic
          --mosaic                               Use mosaic pixelation (default for CLI)
          --footer                               Append QA environment footer (OS, app, DPI, sanitized URL)
          --monitor <all|primary|index>          Capture target monitor (default: all)
          --window active                        Capture the active foreground window
          --window-title <substring>             Capture a specific window in background (PrintWindow)
          --window-process <name>                Match background window by process name (e.g. chrome)
          --region <x,y,width,height>            Crop physical pixel region
          --delay <0..60>                        Delay capture by N seconds
          --no-cursor                            Exclude mouse cursor
          --json                                 Emit machine-readable JSON result to stdout

        Redact options:
          -i, --in <path>                        Input image path (required)
          -o, --out <path>                       Output redacted PNG path (required)
          --solid | --mosaic                     Redaction style (default: mosaic)
          --json                                 Emit machine-readable JSON result to stdout
        """;

    private static bool TryAttachParentConsoleIfInteractive()
    {
        // Never attach to parent console if stdout or stderr is redirected (pipes/CI/scripts).
        if (Console.IsOutputRedirected || Console.IsErrorRedirected)
        {
            return false;
        }

        return AttachConsole(ATTACH_PARENT_PROCESS);
    }

    private static void TrySetUtf8ConsoleEncoding()
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch
        {
            // Ignore when no console handle is attached
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();
}
