using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MuteSnip.Configuration;
using MuteSnip.Mcp;
using Xunit;

namespace MuteSnip.Tests;

public sealed class McpStdioServerTests
{
    [Theory]
    [InlineData(false, true, null, true, false)]
    [InlineData(false, true, true, true, false)]
    [InlineData(false, true, false, true, true)]
    [InlineData(false, false, null, true, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, false, false, true, true)]
    [InlineData(true, true, null, true, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, null, false, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, false, false, false, false)]
    public void ResolveEffectiveAutoBlur_PolicyMatrix(
        bool allowUnredacted,
        bool defaultAutoBlur,
        bool? requestedAutoBlur,
        bool expectedAutoBlur,
        bool expectedEnforcedByPolicy)
    {
        var settings = new McpSettings
        {
            AllowUnredacted = allowUnredacted,
            DefaultAutoBlur = defaultAutoBlur
        };

        (bool autoBlur, bool enforcedByPolicy) = McpStdioServer.ResolveEffectiveAutoBlur(settings, requestedAutoBlur);

        Assert.Equal(expectedAutoBlur, autoBlur);
        Assert.Equal(expectedEnforcedByPolicy, enforcedByPolicy);
    }

    [Fact]
    public async Task Stdio_Initialize_Notification_Ping_ToolsList_And_Errors()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string[] input =
        {
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\"}}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"unknown/method\"}",
            "{ this is not valid json",
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"does_not_exist\",\"arguments\":{}}}"
        };

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, input);

        // notifications/initialized produces no response line; everything else does.
        Assert.Equal(6, responses.Count);

        JsonObject? init = FindResponse(responses, 1);
        Assert.NotNull(init);
        JsonObject initResult = init!["result"]!.AsObject();
        Assert.Equal("2024-11-05", initResult["protocolVersion"]!.GetValue<string>());
        Assert.True(initResult["capabilities"]!.AsObject().ContainsKey("tools"));
        Assert.Equal("mutesnip", initResult["serverInfo"]!.AsObject()["name"]!.GetValue<string>());

        JsonObject? ping = FindResponse(responses, 2);
        Assert.NotNull(ping);
        JsonObject pingResult = ping!["result"]!.AsObject();
        Assert.Empty(pingResult);

        JsonObject? toolsList = FindResponse(responses, 3);
        Assert.NotNull(toolsList);
        JsonArray tools = toolsList!["result"]!.AsObject()["tools"]!.AsArray();
        Assert.Equal(6, tools.Count);

        var toolNames = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("capture_screen", toolNames);
        Assert.Contains("redact_image", toolNames);
        Assert.Contains("inspect_ocr_boxes", toolNames);
        Assert.Contains("get_qa_context", toolNames);
        Assert.Contains("list_monitors", toolNames);
        Assert.Contains("list_windows", toolNames);

        foreach (JsonNode? tool in tools)
        {
            Assert.NotNull(tool!["inputSchema"]);
        }

        JsonObject? unknownMethod = FindResponse(responses, 4);
        Assert.NotNull(unknownMethod);
        Assert.Equal(-32601, unknownMethod!["error"]!.AsObject()["code"]!.GetValue<int>());

        JsonObject? parseError = responses.FirstOrDefault(r => r["id"] is null);
        Assert.NotNull(parseError);
        Assert.Equal(-32700, parseError!["error"]!.AsObject()["code"]!.GetValue<int>());

        JsonObject? unknownTool = FindResponse(responses, 5);
        Assert.NotNull(unknownTool);
        Assert.Equal(-32602, unknownTool!["error"]!.AsObject()["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ToolsCall_ListMonitors_And_GetQaContext_ReturnText()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string[] input =
        {
            "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"list_monitors\",\"arguments\":{}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"tools/call\",\"params\":{\"name\":\"get_qa_context\",\"arguments\":{\"format\":\"json\"}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":12,\"method\":\"tools/call\",\"params\":{\"name\":\"get_qa_context\",\"arguments\":{\"format\":\"markdown\"}}}"
        };

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, input);
        Assert.Equal(3, responses.Count);

        foreach (int id in new[] { 10, 11, 12 })
        {
            JsonObject? response = FindResponse(responses, id);
            Assert.NotNull(response);

            JsonObject result = response!["result"]!.AsObject();
            Assert.True(result["isError"] is null);

            JsonArray content = result["content"]!.AsArray();
            Assert.NotEmpty(content);

            JsonObject first = content[0]!.AsObject();
            Assert.Equal("text", first["type"]!.GetValue<string>());
            Assert.False(string.IsNullOrWhiteSpace(first["text"]!.GetValue<string>()));
        }
    }

    [Fact]
    public async Task ToolsCall_ListWindows_ReturnsTextJsonWithWindowsArray()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string input = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 80,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "list_windows",
                ["arguments"] = new JsonObject()
            }
        }.ToJsonString();

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { input });
        JsonObject? response = FindResponse(responses, 80);
        Assert.NotNull(response);

        JsonObject result = response!["result"]!.AsObject();
        Assert.True(result["isError"] is null);

        JsonArray content = result["content"]!.AsArray();
        Assert.NotEmpty(content);

        JsonObject first = content[0]!.AsObject();
        Assert.Equal("text", first["type"]!.GetValue<string>());

        using var doc = JsonDocument.Parse(first["text"]!.GetValue<string>());
        Assert.True(doc.RootElement.TryGetProperty("windows", out var windowsEl));
        Assert.Equal(JsonValueKind.Array, windowsEl.ValueKind);
    }

    [Fact]
    public async Task ToolsCall_CaptureScreen_WindowTarget_WithoutWindowInfo_ReturnsError()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string input = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 90,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "capture_screen",
                ["arguments"] = new JsonObject
                {
                    ["target"] = "window"
                }
            }
        }.ToJsonString();

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { input });
        JsonObject? response = FindResponse(responses, 90);
        Assert.NotNull(response);

        JsonObject result = response!["result"]!.AsObject();
        Assert.True(result["isError"]!.GetValue<bool>());

        JsonArray content = result["content"]!.AsArray();
        Assert.NotEmpty(content);

        JsonObject first = content[0]!.AsObject();
        Assert.Equal("text", first["type"]!.GetValue<string>());
        Assert.Contains("window", first["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsCall_RedactImage_MissingInputPath_ReturnsError()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string input = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 50,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "redact_image",
                ["arguments"] = new JsonObject()
            }
        }.ToJsonString();

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { input });
        JsonObject? response = FindResponse(responses, 50);
        Assert.NotNull(response);

        JsonObject result = response!["result"]!.AsObject();
        Assert.True(result["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ToolsCall_RedactImage_AutoBlurFalse_EnforcedByPolicy()
    {
        string pngPath = Path.Combine(Path.GetTempPath(), $"mutesnip-test-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticPng(pngPath);

            var settings = new AppSettings
            {
                Mcp = new McpSettings
                {
                    AllowUnredacted = false,
                    DefaultAutoBlur = true
                }
            };
            var server = new McpStdioServer(settingsProvider: () => settings);

            string input = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 60,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = pngPath,
                        ["auto_blur"] = false,
                        ["return_image"] = true
                    }
                }
            }.ToJsonString();

            (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { input });
            JsonObject? response = FindResponse(responses, 60);
            Assert.NotNull(response);

            JsonObject result = response!["result"]!.AsObject();
            Assert.True(result["isError"] is null);

            JsonArray content = result["content"]!.AsArray();
            Assert.Equal(2, content.Count);

            JsonObject textItem = content[0]!.AsObject();
            Assert.Equal("text", textItem["type"]!.GetValue<string>());
            using (var summaryDoc = JsonDocument.Parse(textItem["text"]!.GetValue<string>()))
            {
                Assert.True(summaryDoc.RootElement.GetProperty("autoBlur").GetBoolean());
                Assert.True(summaryDoc.RootElement.GetProperty("redactionEnforcedByPolicy").GetBoolean());
            }

            JsonObject imageItem = content[1]!.AsObject();
            Assert.Equal("image", imageItem["type"]!.GetValue<string>());
            Assert.Equal("image/png", imageItem["mimeType"]!.GetValue<string>());

            byte[] pngBytes = Convert.FromBase64String(imageItem["data"]!.GetValue<string>());
            Assert.True(pngBytes.Length > 8);
            Assert.Equal(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                pngBytes.Take(8).ToArray());
        }
        finally
        {
            TryDelete(pngPath);
        }
    }

    [Fact]
    public async Task ToolsCall_RedactImage_AutoBlurFalse_AllowUnredacted_AuditsToStderr()
    {
        string pngPath = Path.Combine(Path.GetTempPath(), $"mutesnip-test-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticPng(pngPath);

            var settings = new AppSettings
            {
                Mcp = new McpSettings
                {
                    AllowUnredacted = true,
                    DefaultAutoBlur = true
                }
            };
            var server = new McpStdioServer(settingsProvider: () => settings);

            string input = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 70,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = pngPath,
                        ["auto_blur"] = false,
                        ["return_image"] = true
                    }
                }
            }.ToJsonString();

            (List<JsonObject> responses, string stderrText) = await RunJsonRpcAsync(server, new[] { input });
            JsonObject? response = FindResponse(responses, 70);
            Assert.NotNull(response);

            JsonObject result = response!["result"]!.AsObject();
            Assert.True(result["isError"] is null);

            JsonArray content = result["content"]!.AsArray();
            JsonObject textItem = content[0]!.AsObject();
            Assert.Equal("text", textItem["type"]!.GetValue<string>());

            using (var summaryDoc = JsonDocument.Parse(textItem["text"]!.GetValue<string>()))
            {
                Assert.False(summaryDoc.RootElement.GetProperty("autoBlur").GetBoolean());
                Assert.False(summaryDoc.RootElement.GetProperty("redactionEnforcedByPolicy").GetBoolean());
            }

            Assert.Contains("Unredacted redact_image served", stderrText);
        }
        finally
        {
            TryDelete(pngPath);
        }
    }

    [Fact]
    public async Task ToolsCall_RejectsUncAndNonImagePaths_AndMalformedMethodDoesNotCrash()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string badMethod = """{"jsonrpc":"2.0","id":80,"method":123}""";
        string uncInput = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 81,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "redact_image",
                ["arguments"] = new JsonObject { ["input_path"] = @"\\10.0.0.5\share\shot.png" }
            }
        }.ToJsonString();
        string nonImageSave = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 82,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "capture_screen",
                ["arguments"] = new JsonObject { ["save_path"] = Path.Combine(Path.GetTempPath(), "settings.json") }
            }
        }.ToJsonString();

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { badMethod, uncInput, nonImageSave });

        JsonObject? r80 = FindResponse(responses, 80);
        Assert.NotNull(r80);
        Assert.Equal(-32600, r80!["error"]!["code"]!.GetValue<int>());

        JsonObject? r81 = FindResponse(responses, 81);
        Assert.NotNull(r81);
        Assert.True(r81!["result"]!["isError"]!.GetValue<bool>());

        JsonObject? r82 = FindResponse(responses, 82);
        Assert.NotNull(r82);
        Assert.True(r82!["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ToolsCall_InspectOcrBoxes_FailClosedMasksPii_And_AllowUnredactedRevealsText()
    {
        string pngPath = Path.Combine(Path.GetTempPath(), $"mutesnip-ocr-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticTextPng(pngPath, "Status OK", "qa.demo@example.com");

            var failClosedServer = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = false, DefaultAutoBlur = true }
            });

            string reqMasked = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 101,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "inspect_ocr_boxes",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = pngPath,
                        ["include_text"] = true,
                        ["max_boxes"] = 50
                    }
                }
            }.ToJsonString();

            (List<JsonObject> maskedResponses, string _) = await RunJsonRpcAsync(failClosedServer, new[] { reqMasked });
            JsonObject maskedResult = FindResponse(maskedResponses, 101)!["result"]!.AsObject();
            Assert.True(maskedResult["isError"] is null);

            string maskedJson = maskedResult["content"]!.AsArray()[0]!.AsObject()["text"]!.GetValue<string>();
            using (var doc = JsonDocument.Parse(maskedJson))
            {
                var root = doc.RootElement;
                Assert.Equal(640, root.GetProperty("imageWidth").GetInt32());
                Assert.Equal(180, root.GetProperty("imageHeight").GetInt32());
                Assert.True(root.GetProperty("piiTextMasked").GetBoolean());
                Assert.True(root.GetProperty("autoPiiCount").GetInt32() >= 1);

                string extractedText = root.GetProperty("extractedText").GetString() ?? string.Empty;
                Assert.DoesNotContain("qa.demo@example.com", extractedText, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("[REDACTED]", extractedText, StringComparison.Ordinal);

                bool hasMaskedPiiBox = root.GetProperty("boxes").EnumerateArray().Any(b =>
                    b.GetProperty("text").GetString() == "[REDACTED]"
                    && b.GetProperty("autoPiiCategory").ValueKind == JsonValueKind.String);
                Assert.True(hasMaskedPiiBox);
            }

            var unredactedServer = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = true, DefaultAutoBlur = true }
            });

            string reqUnmasked = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 102,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "inspect_ocr_boxes",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = pngPath,
                        ["include_text"] = true,
                        ["max_boxes"] = 1
                    }
                }
            }.ToJsonString();

            (List<JsonObject> unmaskedResponses, string stderrText) = await RunJsonRpcAsync(unredactedServer, new[] { reqUnmasked });
            JsonObject unmaskedResult = FindResponse(unmaskedResponses, 102)!["result"]!.AsObject();
            Assert.True(unmaskedResult["isError"] is null);

            string unmaskedJson = unmaskedResult["content"]!.AsArray()[0]!.AsObject()["text"]!.GetValue<string>();
            using (var doc = JsonDocument.Parse(unmaskedJson))
            {
                var root = doc.RootElement;
                Assert.False(root.GetProperty("piiTextMasked").GetBoolean());
                Assert.Equal(1, root.GetProperty("returnedBoxes").GetInt32());
                Assert.True(root.GetProperty("truncated").GetBoolean());
                string extractedText = root.GetProperty("extractedText").GetString() ?? string.Empty;
                Assert.Contains("qa.demo@example.com", extractedText, StringComparison.OrdinalIgnoreCase);
            }

            Assert.Contains("Unmasked inspect_ocr_boxes served", stderrText);
        }
        finally
        {
            TryDelete(pngPath);
        }
    }

    [Fact]
    public async Task ToolsCall_InspectOcrBoxes_RejectsUncPath()
    {
        var server = new McpStdioServer(settingsProvider: () => new AppSettings());

        string req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 103,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "inspect_ocr_boxes",
                ["arguments"] = new JsonObject
                {
                    ["input_path"] = @"\\10.0.0.5\share\shot.png"
                }
            }
        }.ToJsonString();

        (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { req });
        JsonObject result = FindResponse(responses, 103)!["result"]!.AsObject();
        Assert.True(result["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ToolsCall_RedactImage_ExtraBoxes_RedactsPixels()
    {
        string inputPath = Path.Combine(Path.GetTempPath(), $"mutesnip-extra-in-{Guid.NewGuid():N}.png");
        string outputPath = Path.Combine(Path.GetTempPath(), $"mutesnip-extra-out-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticPng(inputPath);

            var server = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = true, DefaultAutoBlur = false }
            });

            string req = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 104,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = inputPath,
                        ["output_path"] = outputPath,
                        ["auto_blur"] = false,
                        ["redaction_style"] = "solid",
                        ["return_image"] = false,
                        ["extra_boxes"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["x"] = 20,
                                ["y"] = 20,
                                ["width"] = 80,
                                ["height"] = 40,
                                ["label"] = "NDA Logo"
                            }
                        }
                    }
                }
            }.ToJsonString();

            (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { req });
            JsonObject result = FindResponse(responses, 104)!["result"]!.AsObject();
            Assert.True(result["isError"] is null);

            string summaryJson = result["content"]!.AsArray()[0]!.AsObject()["text"]!.GetValue<string>();
            using (var doc = JsonDocument.Parse(summaryJson))
            {
                var root = doc.RootElement;
                Assert.Equal(1, root.GetProperty("extraBoxesApplied").GetInt32());
                Assert.Equal(1, root.GetProperty("piiRedactedCount").GetInt32());
                Assert.Contains("NDA Logo", root.GetProperty("piiCategories").EnumerateArray().Select(e => e.GetString()));
            }

            Assert.True(File.Exists(outputPath));
            using var redacted = new Bitmap(outputPath);
            Color insideBox = redacted.GetPixel(50, 40);
            Color outsideBox = redacted.GetPixel(180, 100);
            Assert.NotEqual(Color.White.ToArgb(), insideBox.ToArgb());
            Assert.Equal(Color.White.ToArgb(), outsideBox.ToArgb());
        }
        finally
        {
            TryDelete(inputPath);
            TryDelete(outputPath);
        }
    }

    [Fact]
    public async Task ToolsCall_RedactImage_ExcludeBoxes_EnforcesPolicyAndSuppressesAutoMatches()
    {
        string inputPath = Path.Combine(Path.GetTempPath(), $"mutesnip-excl-in-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticTextPng(inputPath, "Status OK", "qa.demo@example.com");

            JsonObject BuildExcludeCall(int id) => new()
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = inputPath,
                        ["auto_blur"] = true,
                        ["return_image"] = false,
                        ["exclude_boxes"] = new JsonArray
                        {
                            new JsonObject { ["x"] = 0, ["y"] = 0, ["width"] = 640, ["height"] = 180 }
                        }
                    }
                }
            };

            var failClosedServer = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = false, DefaultAutoBlur = true }
            });

            (List<JsonObject> blockedResponses, string _) = await RunJsonRpcAsync(failClosedServer, new[] { BuildExcludeCall(105).ToJsonString() });
            JsonObject blockedResult = FindResponse(blockedResponses, 105)!["result"]!.AsObject();
            Assert.True(blockedResult["isError"]!.GetValue<bool>());
            Assert.Contains("exclude_boxes", blockedResult["content"]!.AsArray()[0]!.AsObject()["text"]!.GetValue<string>());

            var allowedServer = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = true, DefaultAutoBlur = true }
            });

            string outputPath = Path.Combine(Path.GetTempPath(), $"mutesnip-excl-out-{Guid.NewGuid():N}.png");
            try
            {
                var allowedCall = BuildExcludeCall(106);
                allowedCall["params"]!["arguments"]!["output_path"] = outputPath;

                (List<JsonObject> allowedResponses, string stderrText) = await RunJsonRpcAsync(allowedServer, new[] { allowedCall.ToJsonString() });
                JsonObject allowedResult = FindResponse(allowedResponses, 106)!["result"]!.AsObject();
                Assert.True(allowedResult["isError"] is null);

                string summaryJson = allowedResult["content"]!.AsArray()[0]!.AsObject()["text"]!.GetValue<string>();
                using var doc = JsonDocument.Parse(summaryJson);
                Assert.True(doc.RootElement.GetProperty("autoMatchesExcluded").GetInt32() >= 1);
                Assert.Equal(0, doc.RootElement.GetProperty("piiRedactedCount").GetInt32());
                Assert.Contains("exclude_boxes", stderrText);
            }
            finally
            {
                TryDelete(outputPath);
            }
        }
        finally
        {
            TryDelete(inputPath);
        }
    }

    [Fact]
    public async Task ToolsCall_RedactImage_InvalidBoxes_ReturnsError()
    {
        string inputPath = Path.Combine(Path.GetTempPath(), $"mutesnip-badbox-{Guid.NewGuid():N}.png");
        try
        {
            CreateSyntheticPng(inputPath);
            var server = new McpStdioServer(settingsProvider: () => new AppSettings
            {
                Mcp = new McpSettings { AllowUnredacted = true, DefaultAutoBlur = false }
            });

            string badExtraType = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 107,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = inputPath,
                        ["extra_boxes"] = "not-an-array"
                    }
                }
            }.ToJsonString();

            string zeroWidthBox = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 108,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = inputPath,
                        ["extra_boxes"] = new JsonArray
                        {
                            new JsonObject { ["x"] = 10, ["y"] = 10, ["width"] = 0, ["height"] = 20 }
                        }
                    }
                }
            }.ToJsonString();

            string hugeBox = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 109,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "redact_image",
                    ["arguments"] = new JsonObject
                    {
                        ["input_path"] = inputPath,
                        ["extra_boxes"] = new JsonArray
                        {
                            new JsonObject { ["x"] = 10, ["y"] = 10, ["width"] = 2_000_000_000, ["height"] = 20 }
                        }
                    }
                }
            }.ToJsonString();

            (List<JsonObject> responses, string _) = await RunJsonRpcAsync(server, new[] { badExtraType, zeroWidthBox, hugeBox });
            Assert.True(FindResponse(responses, 107)!["result"]!["isError"]!.GetValue<bool>());
            Assert.True(FindResponse(responses, 108)!["result"]!["isError"]!.GetValue<bool>());
            Assert.True(FindResponse(responses, 109)!["result"]!["isError"]!.GetValue<bool>());
        }
        finally
        {
            TryDelete(inputPath);
        }
    }

    [Fact]
    public void FindOverlappingPiiCategory_MasksPartialWordOverlap_FailClosed()
    {
        var wordBounds = new Rectangle(100, 40, 120, 20);
        var partialMatch = new MuteSnip.Automation.AutoPiiBox(new Rectangle(210, 42, 30, 16), "Email");
        var disjointMatch = new MuteSnip.Automation.AutoPiiBox(new Rectangle(300, 40, 50, 20), "Phone");

        Assert.Equal("Email", McpStdioServer.FindOverlappingPiiCategory(wordBounds, new[] { partialMatch }));
        Assert.Null(McpStdioServer.FindOverlappingPiiCategory(wordBounds, new[] { disjointMatch }));
    }

    private static async Task<(List<JsonObject> Responses, string Stderr)> RunJsonRpcAsync(
        McpStdioServer server,
        IEnumerable<string> inputLines)
    {
        string inputText = string.Join("\n", inputLines) + "\n";
        byte[] inputBytes = Encoding.UTF8.GetBytes(inputText);

        using var inputStream = new MemoryStream(inputBytes);
        using var outputStream = new MemoryStream();
        using var stderr = new StringWriter();

        await server.RunAsync(inputStream, outputStream, stderr);

        string outputText = Encoding.UTF8.GetString(outputStream.ToArray());
        var responses = new List<JsonObject>();
        foreach (string rawLine in outputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            responses.Add((JsonObject)JsonNode.Parse(line)!);
        }

        return (responses, stderr.ToString());
    }

    private static JsonObject? FindResponse(IEnumerable<JsonObject> responses, int id)
    {
        return responses.FirstOrDefault(r =>
            r.TryGetPropertyValue("id", out JsonNode? idNode) &&
            idNode is JsonValue idValue &&
            idValue.TryGetValue<int>(out int parsed) &&
            parsed == id);
    }

    private static void CreateSyntheticPng(string path)
    {
        using var bmp = new Bitmap(200, 120);
        using (Graphics graphics = Graphics.FromImage(bmp))
        {
            graphics.Clear(Color.White);
        }

        bmp.Save(path, ImageFormat.Png);
    }

    private static void CreateSyntheticTextPng(string path, string line1, string line2)
    {
        using var bmp = new Bitmap(640, 180, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe UI", 24f, FontStyle.Regular, GraphicsUnit.Pixel);
            g.DrawString(line1, font, Brushes.Black, new PointF(24f, 24f));
            g.DrawString(line2, font, Brushes.Black, new PointF(24f, 92f));
        }

        bmp.Save(path, ImageFormat.Png);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup only.
        }
    }
}
