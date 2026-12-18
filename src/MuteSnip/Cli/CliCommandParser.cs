using System.Drawing;
using System.Globalization;
using MuteSnip.Annotations;
using MuteSnip.Automation;
using MuteSnip.Export;

namespace MuteSnip.Cli;

public enum CliCommandKind
{
    Gui,
    Capture,
    Redact,
    Mcp,
    Help,
    Version,
    Error
}

public sealed record CliParseResult
{
    public CliCommandKind Kind { get; init; }
    public string? ErrorMessage { get; init; }
    public HeadlessCaptureTarget Target { get; init; } = HeadlessCaptureTarget.AllMonitors;
    public int? MonitorIndex { get; init; }
    public string? WindowTitle { get; init; }
    public string? WindowProcessName { get; init; }
    public Rectangle? Region { get; init; }
    public string? InputPath { get; init; }
    public string? OutputPath { get; init; }
    public ExportImageFormat? ExportFormat { get; init; }
    public int? JpegQuality { get; init; }
    public bool AutoBlur { get; init; }
    public RedactionStyle RedactionStyle { get; init; } = RedactionStyle.Mosaic;
    public bool IncludeFooter { get; init; }
    public bool IncludeCursor { get; init; } = true;
    public int DelaySeconds { get; init; }
    public bool JsonOutput { get; init; }

    public static CliParseResult Fail(string message) => new()
    {
        Kind = CliCommandKind.Error,
        ErrorMessage = message
    };
}

public static class CliCommandParser
{
    public static CliParseResult Parse(string[] args)
    {
        if (args is null || args.Length == 0)
        {
            return new CliParseResult { Kind = CliCommandKind.Gui };
        }

        string command = args[0].Trim().ToLowerInvariant();
        return command switch
        {
            "-h" or "--help" or "help" => new CliParseResult { Kind = CliCommandKind.Help },
            "-v" or "--version" or "version" => new CliParseResult { Kind = CliCommandKind.Version },
            "mcp" => ParseMcp(args),
            "capture" => ParseCapture(args),
            "redact" => ParseRedact(args),
            _ => CliParseResult.Fail($"Unknown command '{args[0]}'. Run 'MuteSnip --help' for usage.")
        };
    }

    private static CliParseResult ParseMcp(string[] args)
    {
        if (args.Length > 1)
        {
            if (args[1] is "-h" or "--help")
            {
                return new CliParseResult { Kind = CliCommandKind.Help };
            }

            return CliParseResult.Fail($"Unknown option '{args[1]}' for 'mcp' command.");
        }

        return new CliParseResult { Kind = CliCommandKind.Mcp };
    }

    private static CliParseResult ParseCapture(string[] args)
    {
        var target = HeadlessCaptureTarget.AllMonitors;
        int? monitorIndex = null;
        string? windowTitle = null;
        string? windowProcessName = null;
        Rectangle? region = null;
        string? outputPath = null;
        ExportImageFormat? exportFormat = null;
        int? jpegQuality = null;
        bool autoBlur = false;
        var redactionStyle = RedactionStyle.Mosaic;
        bool includeFooter = false;
        bool includeCursor = true;
        int delaySeconds = 0;
        bool jsonOutput = false;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "-h":
                case "--help":
                    return new CliParseResult { Kind = CliCommandKind.Help };

                case "-o":
                case "--out":
                    if (!TryConsumeValue(args, ref i, arg, out string? outVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    outputPath = outVal;
                    break;

                case "--auto-blur":
                    autoBlur = true;
                    break;

                case "--solid":
                    redactionStyle = RedactionStyle.Solid;
                    break;

                case "--mosaic":
                    redactionStyle = RedactionStyle.Mosaic;
                    break;

                case "--footer":
                    includeFooter = true;
                    break;

                case "--no-cursor":
                    includeCursor = false;
                    break;

                case "--json":
                    jsonOutput = true;
                    break;

                case "--format":
                    if (!TryConsumeValue(args, ref i, arg, out string? fmtVal)
                        || !TryParseExportFormat(fmtVal!, out var parsedFmt))
                    {
                        return CliParseResult.Fail("Invalid --format value. Expected 'png' or 'jpeg'.");
                    }

                    exportFormat = parsedFmt;
                    break;

                case "--quality":
                    if (!TryConsumeValue(args, ref i, arg, out string? qualVal)
                        || !int.TryParse(qualVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQual)
                        || parsedQual < 50 || parsedQual > 100)
                    {
                        return CliParseResult.Fail("Invalid --quality value. Expected an integer between 50 and 100.");
                    }

                    jpegQuality = parsedQual;
                    break;

                case "--monitor":
                    if (!TryConsumeValue(args, ref i, arg, out string? monitorVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    if (string.Equals(monitorVal, "all", StringComparison.OrdinalIgnoreCase))
                    {
                        target = HeadlessCaptureTarget.AllMonitors;
                        monitorIndex = null;
                    }
                    else if (string.Equals(monitorVal, "primary", StringComparison.OrdinalIgnoreCase))
                    {
                        target = HeadlessCaptureTarget.PrimaryMonitor;
                        monitorIndex = null;
                    }
                    else if (int.TryParse(monitorVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0)
                    {
                        target = HeadlessCaptureTarget.MonitorIndex;
                        monitorIndex = idx;
                    }
                    else
                    {
                        return CliParseResult.Fail($"Invalid --monitor value '{monitorVal}'. Expected 'all', 'primary', or a non-negative integer index.");
                    }

                    break;

                case "--window":
                    if (!TryConsumeValue(args, ref i, arg, out string? winVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    if (!string.Equals(winVal, "active", StringComparison.OrdinalIgnoreCase))
                    {
                        return CliParseResult.Fail($"Invalid --window value '{winVal}'. Currently only 'active' is supported.");
                    }

                    target = HeadlessCaptureTarget.ActiveWindow;
                    monitorIndex = null;
                    break;

                case "--window-title":
                    if (!TryConsumeValue(args, ref i, arg, out string? winTitleVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    target = HeadlessCaptureTarget.Window;
                    monitorIndex = null;
                    windowTitle = winTitleVal;
                    break;

                case "--window-process":
                    if (!TryConsumeValue(args, ref i, arg, out string? winProcVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    target = HeadlessCaptureTarget.Window;
                    monitorIndex = null;
                    windowProcessName = winProcVal;
                    break;

                case "--region":
                    if (!TryConsumeValue(args, ref i, arg, out string? regVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    if (!TryParseRegion(regVal!, out var parsedRegion))
                    {
                        return CliParseResult.Fail($"Invalid --region value '{regVal}'. Expected 'x,y,width,height' with positive width and height.");
                    }

                    region = parsedRegion;
                    break;

                case "--delay":
                    if (!TryConsumeValue(args, ref i, arg, out string? delayVal)
                        || !int.TryParse(delayVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDelay)
                        || parsedDelay < 0 || parsedDelay > 60)
                    {
                        return CliParseResult.Fail("Invalid --delay value. Expected an integer between 0 and 60 seconds.");
                    }

                    delaySeconds = parsedDelay;
                    break;

                default:
                    return CliParseResult.Fail($"Unknown option '{arg}' for 'capture' command.");
            }
        }

        return new CliParseResult
        {
            Kind = CliCommandKind.Capture,
            Target = target,
            MonitorIndex = monitorIndex,
            WindowTitle = windowTitle,
            WindowProcessName = windowProcessName,
            Region = region,
            OutputPath = outputPath,
            ExportFormat = exportFormat,
            JpegQuality = jpegQuality,
            AutoBlur = autoBlur,
            RedactionStyle = redactionStyle,
            IncludeFooter = includeFooter,
            IncludeCursor = includeCursor,
            DelaySeconds = delaySeconds,
            JsonOutput = jsonOutput
        };
    }

    private static CliParseResult ParseRedact(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        ExportImageFormat? exportFormat = null;
        int? jpegQuality = null;
        var redactionStyle = RedactionStyle.Mosaic;
        bool jsonOutput = false;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "-h":
                case "--help":
                    return new CliParseResult { Kind = CliCommandKind.Help };

                case "-i":
                case "--in":
                    if (!TryConsumeValue(args, ref i, arg, out string? inVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    inputPath = inVal;
                    break;

                case "-o":
                case "--out":
                    if (!TryConsumeValue(args, ref i, arg, out string? outVal))
                    {
                        return CliParseResult.Fail($"Missing value for '{arg}'.");
                    }

                    outputPath = outVal;
                    break;

                case "--solid":
                    redactionStyle = RedactionStyle.Solid;
                    break;

                case "--mosaic":
                    redactionStyle = RedactionStyle.Mosaic;
                    break;

                case "--json":
                    jsonOutput = true;
                    break;

                case "--format":
                    if (!TryConsumeValue(args, ref i, arg, out string? fmtVal)
                        || !TryParseExportFormat(fmtVal!, out var parsedFmt))
                    {
                        return CliParseResult.Fail("Invalid --format value. Expected 'png' or 'jpeg'.");
                    }

                    exportFormat = parsedFmt;
                    break;

                case "--quality":
                    if (!TryConsumeValue(args, ref i, arg, out string? qualVal)
                        || !int.TryParse(qualVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQual)
                        || parsedQual < 50 || parsedQual > 100)
                    {
                        return CliParseResult.Fail("Invalid --quality value. Expected an integer between 50 and 100.");
                    }

                    jpegQuality = parsedQual;
                    break;

                default:
                    return CliParseResult.Fail($"Unknown option '{arg}' for 'redact' command.");
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return CliParseResult.Fail("Missing required '--in <path>' option for 'redact' command.");
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return CliParseResult.Fail("Missing required '--out <path>' option for 'redact' command.");
        }

        return new CliParseResult
        {
            Kind = CliCommandKind.Redact,
            Target = HeadlessCaptureTarget.InputFile,
            InputPath = inputPath,
            OutputPath = outputPath,
            ExportFormat = exportFormat,
            JpegQuality = jpegQuality,
            AutoBlur = true,
            RedactionStyle = redactionStyle,
            JsonOutput = jsonOutput
        };
    }

    private static bool TryConsumeValue(string[] args, ref int index, string flag, out string? value)
    {
        if (index + 1 >= args.Length)
        {
            value = null;
            return false;
        }

        string next = args[index + 1];
        if (next.StartsWith("--", StringComparison.Ordinal))
        {
            value = null;
            return false;
        }

        index++;
        value = next;
        return true;
    }

    internal static bool TryParseExportFormat(string raw, out ExportImageFormat format)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "png":
                format = ExportImageFormat.Png;
                return true;
            case "jpg":
            case "jpeg":
                format = ExportImageFormat.Jpeg;
                return true;
            default:
                format = ExportImageFormat.Png;
                return false;
        }
    }

    internal static bool TryParseRegion(string raw, out Rectangle region)
    {
        region = Rectangle.Empty;
        string[] parts = raw.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
        {
            return false;
        }

        if (width <= 0 || height <= 0)
        {
            return false;
        }

        region = new Rectangle(x, y, width, height);
        return true;
    }
}
