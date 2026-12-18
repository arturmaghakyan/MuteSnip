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
        Assert.Equal(5, tools.Count);

        var toolNames = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("capture_screen", toolNames);
        Assert.Contains("redact_image", toolNames);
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
