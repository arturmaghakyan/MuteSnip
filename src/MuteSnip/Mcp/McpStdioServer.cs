using System.Drawing;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MuteSnip.Annotations;
using MuteSnip.Automation;
using MuteSnip.Capture;
using MuteSnip.Cli;
using MuteSnip.Configuration;
using MuteSnip.Context;
using MuteSnip.Privacy;

namespace MuteSnip.Mcp;

public sealed class McpStdioServer
{
    public const string DefaultProtocolVersion = "2024-11-05";
    public const int DefaultMaxImageDimension = 1920;
    public const int MaxAllowedImageDimension = 4096;
    public const int DefaultMaxOcrBoxes = 200;
    public const int MaxAllowedOcrBoxes = 500;
    public const int MaxRedactionBoxesPerCall = 200;

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HeadlessCapturePipeline _pipeline;
    private readonly ScreenCapturer _capturer;
    private readonly QaContextCollector _contextCollector;
    private readonly Func<AppSettings> _settingsProvider;

    public McpStdioServer(
        HeadlessCapturePipeline? pipeline = null,
        ScreenCapturer? capturer = null,
        QaContextCollector? contextCollector = null,
        Func<AppSettings>? settingsProvider = null)
    {
        _capturer = capturer ?? new ScreenCapturer();
        _contextCollector = contextCollector ?? new QaContextCollector();
        _pipeline = pipeline ?? new HeadlessCapturePipeline(_capturer, _contextCollector);
        _settingsProvider = settingsProvider ?? (() => AppSettings.Load());
    }

    public static int RunStdio()
    {
        // Isolate stdout strictly for JSON-RPC frames: redirect Console.Out so no stray writes corrupt MCP.
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        using var stderrStream = Console.OpenStandardError();
        using var stderr = new StreamWriter(stderrStream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        Console.SetOut(TextWriter.Null);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            var server = new McpStdioServer();
            server.RunAsync(stdin, stdout, stderr, cts.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (IOException)
        {
            // Clean exit on broken pipe / client disconnect
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                stderr.WriteLine($"[MuteSnip MCP] Fatal error: {ex.Message}");
            }
            catch
            {
                // Ignore stderr write failure during shutdown
            }

            return 1;
        }
    }

    public async Task RunAsync(
        Stream input,
        Stream output,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
        using var writer = new StreamWriter(output, new UTF8Encoding(false), bufferSize: 65536, leaveOpen: true)
        {
            NewLine = "\n",
            AutoFlush = true
        };

        while (!cancellationToken.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }

            if (line is null)
            {
                // EOF — client closed stdin
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonNode? response = await HandleMessageAsync(line, stderr, cancellationToken).ConfigureAwait(false);
            if (response is not null)
            {
                string json = response.ToJsonString(CompactJsonOptions);
                await writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal async Task<JsonNode?> HandleMessageAsync(
        string rawJson,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        JsonNode? doc;
        try
        {
            doc = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return BuildJsonRpcError(null, -32700, $"Parse error: {ex.Message}");
        }

        if (doc is not JsonObject request)
        {
            return BuildJsonRpcError(null, -32600, "Invalid Request: expected JSON object.");
        }

        JsonNode? id = request["id"]?.DeepClone();
        bool isNotification = !request.ContainsKey("id");
        string? method = GetString(request, "method");

        if (string.IsNullOrWhiteSpace(method))
        {
            return isNotification ? null : BuildJsonRpcError(id, -32600, "Invalid Request: missing 'method'.");
        }

        JsonObject? @params = request["params"] as JsonObject;

        switch (method)
        {
            case "initialize":
                return BuildJsonRpcResult(id, HandleInitialize(@params));

            case "notifications/initialized":
            case "notifications/cancelled":
            case "exit":
                return null;

            case "shutdown":
                return isNotification ? null : BuildJsonRpcResult(id, new JsonObject());

            case "ping":
                return isNotification ? null : BuildJsonRpcResult(id, new JsonObject());

            case "tools/list":
                return isNotification ? null : BuildJsonRpcResult(id, BuildToolsListResult());

            case "tools/call":
                if (isNotification)
                {
                    return null;
                }

                return await HandleToolsCallAsync(id, @params, stderr, cancellationToken).ConfigureAwait(false);

            default:
                return isNotification ? null : BuildJsonRpcError(id, -32601, $"Method not found: '{method}'.");
        }
    }

    internal static (bool AutoBlur, bool EnforcedByPolicy) ResolveEffectiveAutoBlur(
        McpSettings mcpSettings,
        bool? requestedAutoBlur)
    {
        if (!mcpSettings.AllowUnredacted)
        {
            return (AutoBlur: true, EnforcedByPolicy: requestedAutoBlur == false);
        }

        bool effective = requestedAutoBlur ?? mcpSettings.DefaultAutoBlur;
        return (AutoBlur: effective, EnforcedByPolicy: false);
    }

    private static JsonObject HandleInitialize(JsonObject? @params)
    {
        string clientVersion = (@params is not null ? GetString(@params, "protocolVersion") : null) ?? DefaultProtocolVersion;
        string negotiated = string.IsNullOrWhiteSpace(clientVersion) ? DefaultProtocolVersion : clientVersion;

        return new JsonObject
        {
            ["protocolVersion"] = negotiated,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["listChanged"] = false
                }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "mutesnip",
                ["version"] = CliRunner.GetVersionString()
            }
        };
    }

    private async Task<JsonNode> HandleToolsCallAsync(
        JsonNode? id,
        JsonObject? @params,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        string? toolName = @params is not null ? GetString(@params, "name") : null;
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return BuildJsonRpcError(id, -32602, "Invalid params: missing tool 'name'.");
        }

        JsonObject arguments = @params?["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            JsonObject toolResult = toolName switch
            {
                "capture_screen" => await ExecuteCaptureScreenAsync(arguments, stderr, cancellationToken).ConfigureAwait(false),
                "redact_image" => await ExecuteRedactImageAsync(arguments, stderr, cancellationToken).ConfigureAwait(false),
                "inspect_ocr_boxes" => await ExecuteInspectOcrBoxesAsync(arguments, stderr, cancellationToken).ConfigureAwait(false),
                "get_qa_context" => ExecuteGetQaContext(arguments),
                "list_monitors" => ExecuteListMonitors(),
                "list_windows" => ExecuteListWindows(arguments),
                _ => throw new KeyNotFoundException($"Unknown tool '{toolName}'.")
            };

            return BuildJsonRpcResult(id, toolResult);
        }
        catch (KeyNotFoundException ex)
        {
            return BuildJsonRpcError(id, -32602, ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return BuildJsonRpcResult(id, BuildToolError(ex.Message));
        }
    }

    private async Task<JsonObject> ExecuteCaptureScreenAsync(
        JsonObject args,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var settings = _settingsProvider();
        var mcp = settings.Mcp ?? new McpSettings();

        string targetStr = GetString(args, "target")?.ToLowerInvariant() ?? "primary";
        HeadlessCaptureTarget target;
        int? monitorIndex = null;
        string? windowTitle = GetString(args, "window_title");
        string? windowProcess = GetString(args, "window_process");
        long? windowHandle = GetLong(args, "window_handle");

        switch (targetStr)
        {
            case "all":
                target = HeadlessCaptureTarget.AllMonitors;
                break;
            case "primary":
                target = HeadlessCaptureTarget.PrimaryMonitor;
                break;
            case "active_window":
                target = HeadlessCaptureTarget.ActiveWindow;
                break;
            case "window":
                target = HeadlessCaptureTarget.Window;
                if (string.IsNullOrWhiteSpace(windowTitle) && string.IsNullOrWhiteSpace(windowProcess) && windowHandle is null or <= 0)
                {
                    return BuildToolError("When target is 'window', specify at least one of 'window_title', 'window_process', or 'window_handle'.");
                }
                break;
            case "monitor":
                target = HeadlessCaptureTarget.MonitorIndex;
                monitorIndex = GetInt(args, "monitor_index") ?? 0;
                if (monitorIndex < 0)
                {
                    return BuildToolError("Parameter 'monitor_index' must be a non-negative integer.");
                }
                break;
            default:
                return BuildToolError($"Invalid 'target' value '{targetStr}'. Expected 'primary', 'all', 'monitor', 'active_window', or 'window'.");
        }

        Rectangle? region = null;
        if (args["region"] is JsonObject regObj)
        {
            int? rx = GetInt(regObj, "x");
            int? ry = GetInt(regObj, "y");
            int? rw = GetInt(regObj, "width");
            int? rh = GetInt(regObj, "height");
            if (rx is null || ry is null || rw is null or <= 0 || rh is null or <= 0)
            {
                return BuildToolError("Invalid 'region' object. Expected integer x, y and positive width, height.");
            }

            region = new Rectangle(rx.Value, ry.Value, rw.Value, rh.Value);
        }

        bool? requestedAutoBlur = GetBool(args, "auto_blur");
        var (effectiveAutoBlur, enforcedByPolicy) = ResolveEffectiveAutoBlur(mcp, requestedAutoBlur);

        if (!effectiveAutoBlur)
        {
            await stderr.WriteLineAsync("[MuteSnip MCP] Unredacted capture_screen served (AllowUnredacted=true in settings.json).").ConfigureAwait(false);
        }

        string styleStr = GetString(args, "redaction_style") ?? mcp.DefaultRedactionStyle;
        var redactionStyle = string.Equals(styleStr, "mosaic", StringComparison.OrdinalIgnoreCase)
            ? RedactionStyle.Mosaic
            : RedactionStyle.Solid;

        int delaySeconds = Math.Clamp(GetInt(args, "delay_seconds") ?? 0, 0, 60);
        bool includeCursor = GetBool(args, "include_cursor") ?? true;
        bool includeFooter = GetBool(args, "include_footer") ?? false;
        bool returnImage = GetBool(args, "return_image") ?? true;
        string? savePath = GetString(args, "save_path");
        if (!string.IsNullOrWhiteSpace(savePath) && !TryValidateLocalImagePath(savePath, isOutput: true, out string savePathError))
        {
            return BuildToolError(savePathError);
        }
        int maxDimension = Math.Clamp(GetInt(args, "max_dimension") ?? DefaultMaxImageDimension, 64, MaxAllowedImageDimension);

        var request = new HeadlessCaptureRequest
        {
            Target = target,
            MonitorIndex = monitorIndex,
            WindowTitle = windowTitle,
            WindowProcessName = windowProcess,
            WindowHandle = windowHandle,
            Region = region,
            OutputFilePath = savePath,
            SaveToFile = !string.IsNullOrWhiteSpace(savePath),
            ReturnPngBytes = returnImage,
            MaxReturnDimension = returnImage ? maxDimension : null,
            DelaySeconds = delaySeconds,
            IncludeCursor = includeCursor,
            AutoBlur = effectiveAutoBlur,
            FailIfOcrUnavailable = effectiveAutoBlur,
            RedactionStyle = redactionStyle,
            IncludeFooter = includeFooter,
            CollectContext = true,
            Settings = settings
        };

        var result = await _pipeline.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        return BuildCaptureToolResponse(result, enforcedByPolicy);
    }

    private async Task<JsonObject> ExecuteRedactImageAsync(
        JsonObject args,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        string? inputPath = GetString(args, "input_path");
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return BuildToolError("Missing required parameter 'input_path'.");
        }
        if (!TryValidateLocalImagePath(inputPath, isOutput: false, out string inputPathError))
        {
            return BuildToolError(inputPathError);
        }

        if (!TryParseExtraBoxes(args, out var extraBoxes, out string extraBoxesError))
        {
            return BuildToolError(extraBoxesError);
        }

        if (!TryParseExcludeBoxes(args, out var excludeBoxes, out string excludeBoxesError))
        {
            return BuildToolError(excludeBoxesError);
        }

        var settings = _settingsProvider();
        var mcp = settings.Mcp ?? new McpSettings();

        if (excludeBoxes.Count > 0 && !mcp.AllowUnredacted)
        {
            return BuildToolError(
                "Parameter 'exclude_boxes' is disabled by policy (Mcp.AllowUnredacted=false in settings.json). Enable 'Allow unredacted capture' in Settings -> MCP to override auto-detected PII boxes.");
        }

        bool? requestedAutoBlur = GetBool(args, "auto_blur");
        var (effectiveAutoBlur, enforcedByPolicy) = ResolveEffectiveAutoBlur(mcp, requestedAutoBlur);

        if (!effectiveAutoBlur)
        {
            await stderr.WriteLineAsync("[MuteSnip MCP] Unredacted redact_image served (AllowUnredacted=true in settings.json).").ConfigureAwait(false);
        }

        if (excludeBoxes.Count > 0)
        {
            await stderr.WriteLineAsync($"[MuteSnip MCP] redact_image exclude_boxes ({excludeBoxes.Count}) applied (AllowUnredacted=true in settings.json).").ConfigureAwait(false);
        }

        string styleStr = GetString(args, "redaction_style") ?? mcp.DefaultRedactionStyle;
        var redactionStyle = string.Equals(styleStr, "mosaic", StringComparison.OrdinalIgnoreCase)
            ? RedactionStyle.Mosaic
            : RedactionStyle.Solid;

        bool returnImage = GetBool(args, "return_image") ?? true;
        string? outputPath = GetString(args, "output_path");
        if (!string.IsNullOrWhiteSpace(outputPath) && !TryValidateLocalImagePath(outputPath, isOutput: true, out string outputPathError))
        {
            return BuildToolError(outputPathError);
        }
        if (string.IsNullOrWhiteSpace(outputPath) && !returnImage)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(inputPath)) ?? Directory.GetCurrentDirectory();
            string name = Path.GetFileNameWithoutExtension(inputPath);
            outputPath = Path.Combine(dir, $"{name}_redacted.png");
        }

        int maxDimension = Math.Clamp(GetInt(args, "max_dimension") ?? DefaultMaxImageDimension, 64, MaxAllowedImageDimension);

        var request = new HeadlessCaptureRequest
        {
            Target = HeadlessCaptureTarget.InputFile,
            InputFilePath = inputPath,
            OutputFilePath = outputPath,
            SaveToFile = !string.IsNullOrWhiteSpace(outputPath),
            ReturnPngBytes = returnImage,
            MaxReturnDimension = returnImage ? maxDimension : null,
            AutoBlur = effectiveAutoBlur,
            FailIfOcrUnavailable = effectiveAutoBlur,
            RedactionStyle = redactionStyle,
            IncludeFooter = false,
            CollectContext = false,
            Settings = settings,
            ExtraBlurBoxes = extraBoxes.Count > 0 ? extraBoxes : null,
            ExcludeBlurBoxes = excludeBoxes.Count > 0 ? excludeBoxes : null
        };

        var result = await _pipeline.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        return BuildCaptureToolResponse(result, enforcedByPolicy);
    }

    private async Task<JsonObject> ExecuteInspectOcrBoxesAsync(
        JsonObject args,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        string? inputPath = GetString(args, "input_path");
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return BuildToolError("Missing required parameter 'input_path'.");
        }
        if (!TryValidateLocalImagePath(inputPath, isOutput: false, out string inputPathError))
        {
            return BuildToolError(inputPathError);
        }

        bool includeText = GetBool(args, "include_text") ?? true;
        int maxBoxes = Math.Clamp(GetInt(args, "max_boxes") ?? DefaultMaxOcrBoxes, 1, MaxAllowedOcrBoxes);

        var settings = _settingsProvider();
        var mcp = settings.Mcp ?? new McpSettings();
        bool maskPiiText = !mcp.AllowUnredacted;

        var inspection = await _pipeline
            .InspectImageOcrAsync(inputPath, settings, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!maskPiiText && inspection.AutoPiiBoxes.Count > 0)
        {
            await stderr.WriteLineAsync("[MuteSnip MCP] Unmasked inspect_ocr_boxes served (AllowUnredacted=true in settings.json).").ConfigureAwait(false);
        }

        var boxes = new List<object>(Math.Min(maxBoxes, 64));
        var safeLines = new List<string>(inspection.DeduplicatedLines.Count);
        int totalBoxes = 0;

        foreach (var line in inspection.DeduplicatedLines)
        {
            var rowWords = new List<string>(line.Words.Count);
            foreach (var word in line.Words)
            {
                string? autoPiiCategory = FindOverlappingPiiCategory(word.Bounds, inspection.AutoPiiBoxes);
                string safeText = maskPiiText && autoPiiCategory is not null
                    ? "[REDACTED]"
                    : word.Text;

                rowWords.Add(safeText);
                totalBoxes++;

                if (boxes.Count < maxBoxes)
                {
                    boxes.Add(new
                    {
                        id = totalBoxes,
                        text = safeText,
                        x = word.Bounds.X,
                        y = word.Bounds.Y,
                        width = word.Bounds.Width,
                        height = word.Bounds.Height,
                        autoPiiCategory
                    });
                }
            }

            if (rowWords.Count > 0)
            {
                safeLines.Add(string.Join(" ", rowWords));
            }
        }

        var autoPiiBoxes = inspection.AutoPiiBoxes.Select(static m => new
        {
            x = m.Bounds.X,
            y = m.Bounds.Y,
            width = m.Bounds.Width,
            height = m.Bounds.Height,
            category = m.Category
        }).ToList();

        var payload = new
        {
            imageWidth = inspection.Width,
            imageHeight = inspection.Height,
            piiTextMasked = maskPiiText,
            totalBoxes,
            returnedBoxes = boxes.Count,
            truncated = totalBoxes > boxes.Count,
            autoPiiCount = inspection.AutoPiiBoxes.Count,
            extractedText = includeText ? string.Join(Environment.NewLine, safeLines) : null,
            boxes,
            autoPiiBoxes,
            warnings = inspection.Warnings
        };

        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = JsonSerializer.Serialize(payload, PrettyJsonOptions)
                }
            }
        };
    }

    private JsonObject ExecuteGetQaContext(JsonObject args)
    {
        var settings = _settingsProvider();
        var context = _contextCollector.CaptureForegroundContext();
        if (settings.SanitizeContextUrl && !string.IsNullOrWhiteSpace(context.BrowserUrl))
        {
            context = context with { BrowserUrl = UrlSanitizer.Sanitize(context.BrowserUrl) };
        }

        string format = GetString(args, "format")?.ToLowerInvariant() ?? "json";
        string text = format == "markdown"
            ? ContextFormatter.FormatMarkdown(context, screenshotFileName: null)
            : JsonSerializer.Serialize(new
            {
                timestamp = context.Timestamp,
                osVersion = context.OsVersion,
                processName = context.ProcessName,
                appDisplayName = context.AppDisplayName,
                appVersion = context.AppVersion,
                appLabel = context.AppLabel,
                windowTitle = context.WindowTitle,
                browserUrl = context.BrowserUrl,
                screenWidth = context.ScreenWidth,
                screenHeight = context.ScreenHeight,
                dpiPercent = context.DpiPercent
            }, PrettyJsonOptions);

        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            }
        };
    }

    private JsonObject ExecuteListMonitors()
    {
        var monitors = _capturer.ListMonitors();
        var items = monitors.Select(m => new
        {
            index = m.Index,
            deviceName = m.DeviceName,
            isPrimary = m.IsPrimary,
            x = m.PhysicalBounds.X,
            y = m.PhysicalBounds.Y,
            width = m.PhysicalBounds.Width,
            height = m.PhysicalBounds.Height,
            dpiX = m.DpiX,
            dpiY = m.DpiY
        });

        string text = JsonSerializer.Serialize(new { monitors = items }, PrettyJsonOptions);
        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            }
        };
    }

    private JsonObject ExecuteListWindows(JsonObject args)
    {
        bool includeMinimized = GetBool(args, "include_minimized") ?? false;
        var windows = _capturer.ListWindows(includeMinimized);
        var items = windows.Select(w => new
        {
            handle = w.Handle,
            title = w.Title,
            processName = w.ProcessName,
            x = w.PhysicalBounds.X,
            y = w.PhysicalBounds.Y,
            width = w.PhysicalBounds.Width,
            height = w.PhysicalBounds.Height,
            isMinimized = w.IsMinimized
        });

        string text = JsonSerializer.Serialize(new { windows = items }, PrettyJsonOptions);
        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            }
        };
    }

    private static JsonObject BuildCaptureToolResponse(HeadlessCaptureResult result, bool enforcedByPolicy)
    {
        var summary = new
        {
            width = result.Width,
            height = result.Height,
            returnedWidth = result.ReturnedWidth,
            returnedHeight = result.ReturnedHeight,
            savedPath = result.SavedPath,
            autoBlur = result.AutoBlurApplied,
            redactionEnforcedByPolicy = enforcedByPolicy,
            redactionStyle = result.RedactionStyle.ToString().ToLowerInvariant(),
            piiRedactedCount = result.PiiRedactedCount,
            piiCategories = result.PiiCategories,
            extraBoxesApplied = result.ExtraBoxesApplied,
            autoMatchesExcluded = result.AutoMatchesExcluded,
            warnings = result.Warnings,
            context = result.Context is null
                ? null
                : new
                {
                    osVersion = result.Context.OsVersion,
                    appLabel = result.Context.AppLabel,
                    windowTitle = result.Context.WindowTitle,
                    browserUrl = result.Context.BrowserUrl,
                    dpiPercent = result.Context.DpiPercent
                }
        };

        var content = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = JsonSerializer.Serialize(summary, PrettyJsonOptions)
            }
        };

        if (result.PngBytes is { Length: > 0 })
        {
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(result.PngBytes),
                ["mimeType"] = "image/png"
            });
        }

        return new JsonObject
        {
            ["content"] = content
        };
    }

    private static JsonObject BuildToolsListResult() => new()
    {
        ["tools"] = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "capture_screen",
                ["description"] = "Capture a screenshot of the Windows desktop (primary monitor, all monitors, specific monitor, or active foreground window) with automatic on-device Windows OCR PII/secret redaction. Safe for NDA workflows; raw redacted text is never returned.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["target"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("primary", "all", "monitor", "active_window", "window"),
                            ["description"] = "Capture target (default: primary). Use 'window' to capture a specific window in the background via PrintWindow without stealing focus."
                        },
                        ["monitor_index"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 0,
                            ["description"] = "0-based monitor index when target is 'monitor' (discover via list_monitors)."
                        },
                        ["window_title"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Case-insensitive window title substring when target is 'window' (discover via list_windows)."
                        },
                        ["window_process"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Process name filter (e.g. 'chrome', 'msedge', 'Code') when target is 'window'."
                        },
                        ["window_handle"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["description"] = "Exact Win32 window handle from list_windows when target is 'window'."
                        },
                        ["region"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["description"] = "Optional physical pixel crop rectangle.",
                            ["properties"] = new JsonObject
                            {
                                ["x"] = new JsonObject { ["type"] = "integer" },
                                ["y"] = new JsonObject { ["type"] = "integer" },
                                ["width"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                                ["height"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 }
                            },
                            ["required"] = new JsonArray("x", "y", "width", "height")
                        },
                        ["delay_seconds"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 0,
                            ["maximum"] = 60,
                            ["description"] = "Optional delay in seconds before capture (default: 0)."
                        },
                        ["include_cursor"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Include mouse cursor in capture (default: true)."
                        },
                        ["include_footer"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Append QA environment context footer below the screenshot (default: false)."
                        },
                        ["redaction_style"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("solid", "mosaic"),
                            ["description"] = "Redaction style (default: solid from settings.json)."
                        },
                        ["auto_blur"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Request PII auto-redaction (default: true; setting false is only honored if user enabled Mcp.AllowUnredacted in local settings.json)."
                        },
                        ["save_path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optional local file path to save the full-resolution redacted PNG."
                        },
                        ["return_image"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Return base64 PNG image content block (default: true)."
                        },
                        ["max_dimension"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 64,
                            ["maximum"] = MaxAllowedImageDimension,
                            ["description"] = "Max width/height in pixels for returned base64 PNG (default: 1920)."
                        }
                    }
                }
            },
            new JsonObject
            {
                ["name"] = "redact_image",
                ["description"] = "Run on-device Windows OCR + MuteSnip PII/secret redaction (including custom company rules in settings.json) on an existing local PNG/image file. Supports Vision-assisted refinement via extra_boxes (additional rectangles to redact) and exclude_boxes (suppress false-positive auto-blur boxes when Mcp.AllowUnredacted=true).",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["input_path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Path to the local image file to redact."
                        },
                        ["output_path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optional output path to save the redacted PNG."
                        },
                        ["redaction_style"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("solid", "mosaic"),
                            ["description"] = "Redaction style (default: solid)."
                        },
                        ["auto_blur"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Request PII auto-redaction (default: true; false requires Mcp.AllowUnredacted=true in local settings.json)."
                        },
                        ["extra_boxes"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["maxItems"] = MaxRedactionBoxesPerCall,
                            ["description"] = "Optional additional pixel rectangles to redact (e.g., NDA terms, logos, or missed items identified by a Vision LLM via inspect_ocr_boxes).",
                            ["items"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JsonObject
                                {
                                    ["x"] = new JsonObject { ["type"] = "integer" },
                                    ["y"] = new JsonObject { ["type"] = "integer" },
                                    ["width"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                                    ["height"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                                    ["label"] = new JsonObject { ["type"] = "string", ["description"] = "Optional category label (default: 'Vision/Manual')." }
                                },
                                ["required"] = new JsonArray("x", "y", "width", "height")
                            }
                        },
                        ["exclude_boxes"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["maxItems"] = MaxRedactionBoxesPerCall,
                            ["description"] = "Optional pixel rectangles where auto-detected PII boxes should be suppressed (for false positives). Requires Mcp.AllowUnredacted=true in settings.json.",
                            ["items"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JsonObject
                                {
                                    ["x"] = new JsonObject { ["type"] = "integer" },
                                    ["y"] = new JsonObject { ["type"] = "integer" },
                                    ["width"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                                    ["height"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 }
                                },
                                ["required"] = new JsonArray("x", "y", "width", "height")
                            }
                        },
                        ["return_image"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Return base64 PNG image content block (default: true)."
                        },
                        ["max_dimension"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 64,
                            ["maximum"] = MaxAllowedImageDimension,
                            ["description"] = "Max width/height in pixels for returned base64 PNG (default: 1920)."
                        }
                    },
                    ["required"] = new JsonArray("input_path")
                }
            },
            new JsonObject
            {
                ["name"] = "inspect_ocr_boxes",
                ["description"] = "Run on-device Windows OCR on a local image and return image dimensions, deduplicated word bounding boxes with auto-detected PII categories, and clean reading-order text. Designed for 2-step Vision-assisted redaction paired with redact_image(extra_boxes/exclude_boxes). Fail-closed: auto-detected PII text is replaced with '[REDACTED]' unless Mcp.AllowUnredacted=true.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["input_path"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Path to the local image file to inspect."
                        },
                        ["include_text"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Include reading-order extracted text (default: true; PII words are masked as '[REDACTED]' when Mcp.AllowUnredacted=false)."
                        },
                        ["max_boxes"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["minimum"] = 1,
                            ["maximum"] = MaxAllowedOcrBoxes,
                            ["description"] = "Maximum number of word boxes to return (default: 200, max: 500)."
                        }
                    },
                    ["required"] = new JsonArray("input_path")
                }
            },
            new JsonObject
            {
                ["name"] = "get_qa_context",
                ["description"] = "Collect sanitized QA environment context for the foreground window (OS version, active app/version, window title, resolution/DPI, and secret-sanitized browser URL) without taking a screenshot.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["format"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("json", "markdown"),
                            ["description"] = "Output format (default: json)."
                        }
                    }
                }
            },
            new JsonObject
            {
                ["name"] = "list_monitors",
                ["description"] = "List connected Windows displays with physical pixel bounds, primary flag, and effective DPI.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject()
                }
            },
            new JsonObject
            {
                ["name"] = "list_windows",
                ["description"] = "List visible top-level Windows application windows (handle, title, processName, bounds, isMinimized) for background capture via capture_screen(target='window').",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["include_minimized"] = new JsonObject
                        {
                            ["type"] = "boolean",
                            ["description"] = "Include minimized windows in the list (default: false; minimized windows cannot be captured until restored)."
                        }
                    }
                }
            }
        }
    };

    private static JsonObject BuildToolError(string message) => new()
    {
        ["content"] = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = message
            }
        },
        ["isError"] = true
    };

    private static JsonObject BuildJsonRpcResult(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result
    };

    private static JsonObject BuildJsonRpcError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    };

    private static bool TryValidateLocalImagePath(string rawPath, bool isOutput, out string error)
    {
        string trimmed = rawPath.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) && !trimmed.StartsWith(@"\\?\", StringComparison.Ordinal)
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            error = "UNC and network share paths are not permitted in MuteSnip MCP (100% offline policy).";
            return false;
        }

        string ext;
        try
        {
            string full = Path.GetFullPath(trimmed);
            if (new Uri(full).IsUnc)
            {
                error = "UNC and network share paths are not permitted in MuteSnip MCP (100% offline policy).";
                return false;
            }

            ext = Path.GetExtension(full);
        }
        catch (Exception ex)
        {
            error = $"Invalid file path: {ex.Message}";
            return false;
        }

        bool allowedExt = isOutput
            ? ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            : ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
              || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase);

        if (!allowedExt)
        {
            error = isOutput
                ? "Output path must use an image extension (.png, .jpg, or .jpeg)."
                : "Input path must use an image extension (.png, .jpg, .jpeg, .bmp, or .gif).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    internal static string? FindOverlappingPiiCategory(Rectangle wordBounds, IReadOnlyList<AutoPiiBox> matches)
    {
        if (wordBounds.Width <= 0 || wordBounds.Height <= 0 || matches.Count == 0)
        {
            return null;
        }

        // Fail-closed: mask any word with a non-trivial overlap (>=2px in both axes) with a detected PII box.
        foreach (var match in matches)
        {
            var inter = Rectangle.Intersect(wordBounds, match.Bounds);
            if (inter.Width >= 2 && inter.Height >= 2)
            {
                return match.Category;
            }
        }

        return null;
    }

    private static bool TryParseExtraBoxes(
        JsonObject args,
        out List<ManualBlurBox> boxes,
        out string error)
    {
        boxes = [];
        error = string.Empty;

        if (!args.TryGetPropertyValue("extra_boxes", out var node) || node is null)
        {
            return true;
        }

        if (node is not JsonArray array)
        {
            error = "Parameter 'extra_boxes' must be an array of { x, y, width, height, label? } objects.";
            return false;
        }

        if (array.Count > MaxRedactionBoxesPerCall)
        {
            error = $"Parameter 'extra_boxes' exceeds the maximum of {MaxRedactionBoxesPerCall} boxes per call.";
            return false;
        }

        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject obj
                || !TryReadPositiveRectangle(obj, out var rect))
            {
                error = $"Invalid box at 'extra_boxes[{i}]'. Expected integer x, y and positive width, height.";
                return false;
            }

            string? label = GetString(obj, "label");
            if (label is not null && label.Length > 64)
            {
                label = label[..64];
            }

            boxes.Add(new ManualBlurBox(rect, label));
        }

        return true;
    }

    private static bool TryParseExcludeBoxes(
        JsonObject args,
        out List<Rectangle> boxes,
        out string error)
    {
        boxes = [];
        error = string.Empty;

        if (!args.TryGetPropertyValue("exclude_boxes", out var node) || node is null)
        {
            return true;
        }

        if (node is not JsonArray array)
        {
            error = "Parameter 'exclude_boxes' must be an array of { x, y, width, height } objects.";
            return false;
        }

        if (array.Count > MaxRedactionBoxesPerCall)
        {
            error = $"Parameter 'exclude_boxes' exceeds the maximum of {MaxRedactionBoxesPerCall} boxes per call.";
            return false;
        }

        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject obj
                || !TryReadPositiveRectangle(obj, out var rect))
            {
                error = $"Invalid box at 'exclude_boxes[{i}]'. Expected integer x, y and positive width, height.";
                return false;
            }

            boxes.Add(rect);
        }

        return true;
    }

    private const int MaxBoxCoordinateMagnitude = 100_000;

    private static bool TryReadPositiveRectangle(JsonObject obj, out Rectangle rect)
    {
        int? x = GetInt(obj, "x");
        int? y = GetInt(obj, "y");
        int? w = GetInt(obj, "width");
        int? h = GetInt(obj, "height");
        if (x is null || y is null || w is null || h is null
            || Math.Abs(x.Value) > MaxBoxCoordinateMagnitude
            || Math.Abs(y.Value) > MaxBoxCoordinateMagnitude
            || w.Value <= 0 || w.Value > MaxBoxCoordinateMagnitude
            || h.Value <= 0 || h.Value > MaxBoxCoordinateMagnitude)
        {
            rect = Rectangle.Empty;
            return false;
        }

        rect = new Rectangle(x.Value, y.Value, w.Value, h.Value);
        return true;
    }

    private static string? GetString(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<string>(out string? s)
            ? s
            : null;

    private static int? GetInt(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<int>(out int i)
            ? i
            : null;

    private static long? GetLong(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<long>(out long l)
            ? l
            : null;

    private static bool? GetBool(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<bool>(out bool b)
            ? b
            : null;
}
