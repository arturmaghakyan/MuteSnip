using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using MuteSnip.Annotations;
using MuteSnip.Automation;
using MuteSnip.Cli;
using Xunit;

namespace MuteSnip.Tests;

public sealed class CliAndHeadlessTests
{
    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MuteSnipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static void CreateSamplePng(string path, int width, int height)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
        }

        bitmap.Save(path, ImageFormat.Png);
    }

    // ---------------------------------------------------------------
    // CliCommandParser.Parse tests
    // ---------------------------------------------------------------

    [Fact]
    public void Parse_EmptyArgs_ReturnsGui()
    {
        var result = CliCommandParser.Parse(Array.Empty<string>());

        Assert.Equal(CliCommandKind.Gui, result.Kind);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("help")]
    public void Parse_HelpFlags_ReturnHelp(string flag)
    {
        var result = CliCommandParser.Parse(new[] { flag });

        Assert.Equal(CliCommandKind.Help, result.Kind);
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-v")]
    [InlineData("version")]
    public void Parse_VersionFlags_ReturnVersion(string flag)
    {
        var result = CliCommandParser.Parse(new[] { flag });

        Assert.Equal(CliCommandKind.Version, result.Kind);
    }

    [Fact]
    public void Parse_Mcp_ReturnsMcp()
    {
        var result = CliCommandParser.Parse(new[] { "mcp" });

        Assert.Equal(CliCommandKind.Mcp, result.Kind);
    }

    [Fact]
    public void Parse_McpHelp_ReturnsHelp()
    {
        var result = CliCommandParser.Parse(new[] { "mcp", "--help" });

        Assert.Equal(CliCommandKind.Help, result.Kind);
    }

    [Fact]
    public void Parse_McpUnknownOption_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "mcp", "--unknown" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_AllOptions_ParsesCorrectly()
    {
        var args = new[]
        {
            "capture",
            "--out", "shot.png",
            "--auto-blur",
            "--solid",
            "--footer",
            "--no-cursor",
            "--json",
            "--delay", "5",
            "--monitor", "1",
            "--window", "active",
            "--region", "10,20,300,200"
        };

        var result = CliCommandParser.Parse(args);

        Assert.Equal(CliCommandKind.Capture, result.Kind);
        Assert.Equal("shot.png", result.OutputPath);
        Assert.True(result.AutoBlur);
        Assert.Equal(RedactionStyle.Solid, result.RedactionStyle);
        Assert.True(result.IncludeFooter);
        Assert.False(result.IncludeCursor);
        Assert.True(result.JsonOutput);
        Assert.Equal(5, result.DelaySeconds);
        // --window active overrides earlier --monitor 1 selection.
        Assert.Equal(HeadlessCaptureTarget.ActiveWindow, result.Target);
        Assert.Equal(new Rectangle(10, 20, 300, 200), result.Region);
    }

    [Fact]
    public void Parse_Capture_DefaultOptions()
    {
        var result = CliCommandParser.Parse(new[] { "capture" });

        Assert.Equal(CliCommandKind.Capture, result.Kind);
        Assert.Equal(HeadlessCaptureTarget.AllMonitors, result.Target);
        Assert.Null(result.MonitorIndex);
        Assert.Null(result.Region);
        Assert.Null(result.OutputPath);
        Assert.False(result.AutoBlur);
        Assert.Equal(RedactionStyle.Mosaic, result.RedactionStyle);
        Assert.False(result.IncludeFooter);
        Assert.True(result.IncludeCursor);
        Assert.Equal(0, result.DelaySeconds);
        Assert.False(result.JsonOutput);
    }

    [Fact]
    public void Parse_Capture_MosaicExplicit_DEFAULT_UNCHANGED()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--mosaic" });

        Assert.Equal(RedactionStyle.Mosaic, result.RedactionStyle);
    }

    [Fact]
    public void Parse_Capture_MonitorPrimary()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--monitor", "primary" });

        Assert.Equal(HeadlessCaptureTarget.PrimaryMonitor, result.Target);
        Assert.Null(result.MonitorIndex);
    }

    [Fact]
    public void Parse_Capture_MonitorAll()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--monitor", "all" });

        Assert.Equal(HeadlessCaptureTarget.AllMonitors, result.Target);
        Assert.Null(result.MonitorIndex);
    }

    [Fact]
    public void Parse_Capture_MonitorIndex()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--monitor", "1" });

        Assert.Equal(HeadlessCaptureTarget.MonitorIndex, result.Target);
        Assert.Equal(1, result.MonitorIndex);
    }

    [Fact]
    public void Parse_Capture_WindowActive()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window", "active" });

        Assert.Equal(HeadlessCaptureTarget.ActiveWindow, result.Target);
    }

    [Fact]
    public void Parse_Capture_WindowTitle()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window-title", "Sandbox" });

        Assert.Equal(CliCommandKind.Capture, result.Kind);
        Assert.Equal(HeadlessCaptureTarget.Window, result.Target);
        Assert.Equal("Sandbox", result.WindowTitle);
        Assert.Null(result.WindowProcessName);
    }

    [Fact]
    public void Parse_Capture_WindowProcess()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window-process", "chrome" });

        Assert.Equal(CliCommandKind.Capture, result.Kind);
        Assert.Equal(HeadlessCaptureTarget.Window, result.Target);
        Assert.Null(result.WindowTitle);
        Assert.Equal("chrome", result.WindowProcessName);
    }

    [Fact]
    public void Parse_Capture_WindowTitle_MissingValue_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window-title" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_WindowProcess_MissingValue_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window-process" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_MissingOutValue_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--out" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_InvalidMonitor_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--monitor", "foo" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_InvalidWindow_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--window", "other" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_InvalidRegion_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--region", "1,2,0,10" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_InvalidDelay_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--delay", "99" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Capture_UnknownFlag_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "capture", "--bogus" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Redact_SolidJson()
    {
        var args = new[] { "redact", "--in", "a.png", "--out", "b.png", "--solid", "--json" };

        var result = CliCommandParser.Parse(args);

        Assert.Equal(CliCommandKind.Redact, result.Kind);
        Assert.Equal("a.png", result.InputPath);
        Assert.Equal("b.png", result.OutputPath);
        Assert.True(result.AutoBlur);
        Assert.Equal(RedactionStyle.Solid, result.RedactionStyle);
        Assert.True(result.JsonOutput);
    }

    [Fact]
    public void Parse_Redact_MissingIn_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "redact", "--out", "b.png" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_Redact_MissingOut_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "redact", "--in", "a.png" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Parse_UnknownCommand_ReturnsError()
    {
        var result = CliCommandParser.Parse(new[] { "frobnicate" });

        Assert.Equal(CliCommandKind.Error, result.Kind);
        Assert.NotNull(result.ErrorMessage);
    }

    // ---------------------------------------------------------------
    // CliRunner.RunCoreAsync tests
    // ---------------------------------------------------------------

    [Fact]
    public async Task RunCoreAsync_Help_WritesUsageAndReturnsZero()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var parsed = new CliParseResult { Kind = CliCommandKind.Help };

        int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

        Assert.Equal(0, code);
        string output = stdout.ToString();
        Assert.Contains("MuteSnip", output);
        Assert.Contains("Usage:", output);
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public async Task RunCoreAsync_Version_WritesVersionAndReturnsZero()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var parsed = new CliParseResult { Kind = CliCommandKind.Version };

        int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

        Assert.Equal(0, code);
        string output = stdout.ToString();
        Assert.StartsWith("MuteSnip ", output);
        Assert.Contains(CliRunner.GetVersionString(), output);
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public async Task RunCoreAsync_Error_WritesStderrAndReturnsTwo()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var parsed = CliParseResult.Fail("boom");

        int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

        Assert.Equal(2, code);
        Assert.Contains("boom", stderr.ToString());
    }

    [Fact]
    public async Task RunCoreAsync_RedactMissingFile_ReturnsOne()
    {
        string tempDir = CreateTempDir();
        try
        {
            string missingInput = Path.Combine(tempDir, "does-not-exist.png");
            string output = Path.Combine(tempDir, "out.png");

            var parsed = new CliParseResult
            {
                Kind = CliCommandKind.Redact,
                Target = HeadlessCaptureTarget.InputFile,
                InputPath = missingInput,
                OutputPath = output,
                AutoBlur = true,
                RedactionStyle = RedactionStyle.Solid
            };

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

            Assert.Equal(1, code);
            Assert.Contains("Error:", stderr.ToString());
            Assert.False(File.Exists(output));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task RunCoreAsync_RedactMissingFile_Json_ReturnsOne()
    {
        string tempDir = CreateTempDir();
        try
        {
            string missingInput = Path.Combine(tempDir, "does-not-exist.png");
            string output = Path.Combine(tempDir, "out.png");

            var parsed = new CliParseResult
            {
                Kind = CliCommandKind.Redact,
                Target = HeadlessCaptureTarget.InputFile,
                InputPath = missingInput,
                OutputPath = output,
                AutoBlur = true,
                JsonOutput = true,
                RedactionStyle = RedactionStyle.Solid
            };

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

            Assert.Equal(1, code);
            using var doc = JsonDocument.Parse(stderr.ToString());
            Assert.True(doc.RootElement.TryGetProperty("error", out var errorElement));
            Assert.False(string.IsNullOrWhiteSpace(errorElement.GetString()));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task RunCoreAsync_Redact_EndToEnd_JsonOutput_CreatesPng()
    {
        string tempDir = CreateTempDir();
        try
        {
            string input = Path.Combine(tempDir, "input.png");
            string output = Path.Combine(tempDir, "output.png");
            CreateSamplePng(input, 400, 120);

            var parsed = new CliParseResult
            {
                Kind = CliCommandKind.Redact,
                Target = HeadlessCaptureTarget.InputFile,
                InputPath = input,
                OutputPath = output,
                AutoBlur = true,
                RedactionStyle = RedactionStyle.Solid,
                JsonOutput = true
            };

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            int code = await CliRunner.RunCoreAsync(parsed, stdout, stderr);

            Assert.Equal(0, code);
            Assert.True(File.Exists(output));
            Assert.Equal(string.Empty, stderr.ToString());

            using var doc = JsonDocument.Parse(stdout.ToString());
            var root = doc.RootElement;
            Assert.True(root.TryGetProperty("path", out var pathEl));
            Assert.False(string.IsNullOrWhiteSpace(pathEl.GetString()));
            Assert.Equal(400, root.GetProperty("width").GetInt32());
            Assert.Equal(120, root.GetProperty("height").GetInt32());
            Assert.True(root.GetProperty("autoBlur").GetBoolean());
            Assert.Equal("solid", root.GetProperty("redactionStyle").GetString());
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    // ---------------------------------------------------------------
    // HeadlessCapturePipeline helpers
    // ---------------------------------------------------------------

    [Fact]
    public void CropBitmap_ValidRegion_CropsWithCorrectDimensions()
    {
        using var source = new Bitmap(200, 100, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.Blue);
        }

        using var cropped = HeadlessCapturePipeline.CropBitmap(source, new Rectangle(10, 20, 50, 30));

        Assert.Equal(50, cropped.Width);
        Assert.Equal(30, cropped.Height);
        Assert.Equal(Color.Blue.ToArgb(), cropped.GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void CropBitmap_CompletelyOutsideImage_Throws()
    {
        using var source = new Bitmap(100, 100, PixelFormat.Format32bppArgb);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HeadlessCapturePipeline.CropBitmap(source, new Rectangle(500, 500, 50, 50)));
    }

    [Fact]
    public void EncodePngBytes_DownscalesProportionally()
    {
        using var source = new Bitmap(400, 200, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var result = HeadlessCapturePipeline.EncodePngBytes(source, 100);

        Assert.NotEmpty(result.Bytes);
        Assert.Equal(100, result.Width);
        Assert.Equal(50, result.Height);
    }

    [Fact]
    public void EncodePngBytes_MaxLargerThanLongestEdge_KeepsOriginal()
    {
        using var source = new Bitmap(100, 50, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var result = HeadlessCapturePipeline.EncodePngBytes(source, 500);

        Assert.NotEmpty(result.Bytes);
        Assert.Equal(100, result.Width);
        Assert.Equal(50, result.Height);
    }

    [Fact]
    public void EncodePngBytes_NullMax_KeepsOriginal()
    {
        using var source = new Bitmap(80, 60, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(source))
        {
            g.Clear(Color.White);
        }

        var result = HeadlessCapturePipeline.EncodePngBytes(source, null);

        Assert.NotEmpty(result.Bytes);
        Assert.Equal(80, result.Width);
        Assert.Equal(60, result.Height);
    }

    [Fact]
    public void SaveAtomically_CreatesParentDirectoriesAndLeavesNoTempFiles()
    {
        string tempDir = CreateTempDir();
        try
        {
            string outputPath = Path.Combine(tempDir, "nested", "dir", "shot.png");
            using var bitmap = new Bitmap(50, 40, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
            }

            string saved = HeadlessCapturePipeline.SaveAtomically(bitmap, outputPath);

            Assert.True(File.Exists(saved));

            string[] remainingTmp = Directory.GetFiles(tempDir, "*.tmp", SearchOption.AllDirectories);
            Assert.Empty(remainingTmp);

            using var loaded = new Bitmap(saved);
            Assert.Equal(50, loaded.Width);
            Assert.Equal(40, loaded.Height);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public void ShouldExcludeMatch_RespectsOverlapThreshold()
    {
        var match = new Rectangle(100, 100, 100, 20);

        Assert.True(HeadlessCapturePipeline.ShouldExcludeMatch(match, new[] { new Rectangle(100, 100, 100, 20) }));
        Assert.True(HeadlessCapturePipeline.ShouldExcludeMatch(match, new[] { new Rectangle(110, 100, 40, 20) }));
        // A tiny 1x1 box inside a large PII match must NOT suppress the entire match.
        Assert.False(HeadlessCapturePipeline.ShouldExcludeMatch(match, new[] { new Rectangle(120, 105, 1, 1) }));
        Assert.False(HeadlessCapturePipeline.ShouldExcludeMatch(match, new[] { new Rectangle(198, 100, 50, 20) }));
        Assert.False(HeadlessCapturePipeline.ShouldExcludeMatch(match, new[] { new Rectangle(300, 300, 50, 20) }));
    }
}
