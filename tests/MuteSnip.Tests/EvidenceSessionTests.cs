using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using MuteSnip.Context;
using MuteSnip.Evidence;
using MuteSnip.Export;
using MuteSnip.SystemIntegration;
using Xunit;

namespace MuteSnip.Tests;

public class EvidenceSessionTests
{
    private static QaContext CreateStepContext(
        DateTime timestamp,
        string appName = "Chrome",
        string appVersion = "131.0.0.0",
        string windowTitle = "Cart - Demo Shop",
        string? url = "https://shop.example.com/cart",
        int screenW = 1920,
        int screenH = 1080,
        int dpi = 125,
        int selW = 640,
        int selH = 360) => new(
        Timestamp: timestamp,
        OsVersion: "Windows 11 Pro 24H2",
        ProcessName: "chrome",
        AppDisplayName: appName,
        AppVersion: appVersion,
        WindowTitle: windowTitle,
        BrowserUrl: url,
        ScreenWidth: screenW,
        ScreenHeight: screenH,
        DpiPercent: dpi,
        SelectionWidth: selW,
        SelectionHeight: selH);

    private static Bitmap CreateSolidBitmap(int width, int height, Color color)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    [Fact]
    public void AddStep_EncodesPngAndJpegBytesImmediatelyAfterSourceDisposed()
    {
        var session = new EvidenceSession();
        var t0 = new DateTime(2026, 12, 27, 14, 10, 0);

        using (var bmp1 = CreateSolidBitmap(120, 80, Color.CornflowerBlue))
        {
            session.AddStep(bmp1, CreateStepContext(t0, selW: 0, selH: 0), ExportImageFormat.Png, caption: "Open cart");
        }

        using (var bmp2 = CreateSolidBitmap(140, 90, Color.FromArgb(128, 220, 50, 50)))
        {
            session.AddStep(bmp2, CreateStepContext(t0.AddSeconds(5)), ExportImageFormat.Jpeg, jpegQuality: 85);
        }

        Assert.Equal(2, session.StepCount);
        Assert.True(session.HasSteps);
        Assert.Equal(3, session.NextStepNumber);
        Assert.Equal(t0, session.StartedAt);

        var step1 = session.Steps[0];
        Assert.Equal("step-01.png", step1.FileName);
        Assert.Equal(120, step1.Width);
        Assert.Equal(80, step1.Height);
        Assert.Equal("120x80 px", step1.Context.SelectionLabel);
        // PNG signature: 89 50 4E 47
        Assert.True(step1.ImageBytes.Length > 8);
        Assert.Equal(0x89, step1.ImageBytes[0]);
        Assert.Equal(0x50, step1.ImageBytes[1]);
        Assert.Equal(0x4E, step1.ImageBytes[2]);
        Assert.Equal(0x47, step1.ImageBytes[3]);

        var step2 = session.Steps[1];
        Assert.Equal("step-02.jpg", step2.FileName);
        // JPEG SOI marker: FF D8
        Assert.True(step2.ImageBytes.Length > 4);
        Assert.Equal(0xFF, step2.ImageBytes[0]);
        Assert.Equal(0xD8, step2.ImageBytes[1]);
    }

    [Fact]
    public void Export_WritesFolderStepFilesAndMarkdownReport_ThenResetsSession()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "MuteSnip_EvidenceTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EvidenceSession();
            var t0 = new DateTime(2026, 12, 27, 15, 20, 30);

            using (var b1 = CreateSolidBitmap(80, 60, Color.White))
            {
                session.AddStep(b1, CreateStepContext(t0), caption: "Open checkout");
            }
            using (var b2 = CreateSolidBitmap(80, 60, Color.LightGray))
            {
                session.AddStep(
                    b2,
                    CreateStepContext(t0.AddSeconds(9), url: "https://shop.example.com/checkout"),
                    caption: "Click Pay");
            }
            using (var b3 = CreateSolidBitmap(80, 60, Color.DarkRed))
            {
                session.AddStep(
                    b3,
                    CreateStepContext(t0.AddSeconds(14), url: "https://shop.example.com/checkout?err=500"),
                    caption: "Observe 500 banner");
            }

            var exported = session.Export(tempDir);

            Assert.Equal(0, session.StepCount);
            Assert.False(session.HasSteps);
            Assert.Null(session.StartedAt);

            Assert.Equal(3, exported.StepCount);
            Assert.Equal("Evidence_2026-12-27_15-20-30", Path.GetFileName(exported.DirectoryPath));
            Assert.True(Directory.Exists(exported.DirectoryPath));
            Assert.True(File.Exists(exported.ReportFilePath));
            Assert.Equal(3, exported.StepFilePaths.Count);
            Assert.All(exported.StepFilePaths, p => Assert.True(File.Exists(p)));

            string diskMarkdown = File.ReadAllText(exported.ReportFilePath).TrimEnd();
            Assert.Equal(exported.Markdown, diskMarkdown);
            Assert.Contains("## QA Evidence Report", diskMarkdown);
            Assert.Contains("- **Steps:** 3", diskMarkdown);
            Assert.Contains("#### Step 1 — Open checkout", diskMarkdown);
            Assert.Contains("#### Step 2 — Click Pay", diskMarkdown);
            Assert.Contains("(+9s)", diskMarkdown);
            Assert.Contains("- **URL:** https://shop.example.com/checkout?err=500", diskMarkdown);
            Assert.Contains("![Step 3 — Observe 500 banner](step-03.png)", diskMarkdown);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Export_DuplicateTimestampDirectory_AppendsUniqueNumericSuffix()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "MuteSnip_EvidenceCollision_" + Guid.NewGuid().ToString("N"));
        try
        {
            var timestamp = new DateTime(2026, 12, 27, 16, 0, 0);

            var firstSession = new EvidenceSession();
            using (var b1 = CreateSolidBitmap(40, 40, Color.Blue))
            {
                firstSession.AddStep(b1, CreateStepContext(timestamp));
            }
            var firstExport = firstSession.Export(tempDir);

            var secondSession = new EvidenceSession();
            using (var b2 = CreateSolidBitmap(40, 40, Color.Green))
            {
                secondSession.AddStep(b2, CreateStepContext(timestamp));
            }
            var secondExport = secondSession.Export(tempDir);

            Assert.NotEqual(firstExport.DirectoryPath, secondExport.DirectoryPath);
            Assert.Equal("Evidence_2026-12-27_16-00-00", Path.GetFileName(firstExport.DirectoryPath));
            Assert.Equal("Evidence_2026-12-27_16-00-00_1", Path.GetFileName(secondExport.DirectoryPath));
            Assert.True(File.Exists(firstExport.ReportFilePath));
            Assert.True(File.Exists(secondExport.ReportFilePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Clear_DiscardsInMemoryStepsAndAllowsFreshSessionRestart()
    {
        var session = new EvidenceSession();
        var t0 = new DateTime(2026, 12, 27, 17, 0, 0);
        using (var bmp = CreateSolidBitmap(50, 50, Color.Orange))
        {
            session.AddStep(bmp, CreateStepContext(t0), caption: "Discarded attempt");
        }

        Assert.Equal(1, session.StepCount);
        session.Clear();

        Assert.Equal(0, session.StepCount);
        Assert.False(session.HasSteps);
        Assert.Equal(1, session.NextStepNumber);
        Assert.Null(session.StartedAt);

        // Starting a new session after Clear() resets numbering to step-01 and updates StartedAt
        var t1 = t0.AddMinutes(5);
        using (var bmp2 = CreateSolidBitmap(60, 40, Color.Teal))
        {
            var freshStep = session.AddStep(bmp2, CreateStepContext(t1));
            Assert.Equal(1, freshStep.StepNumber);
            Assert.Equal("step-01.png", freshStep.FileName);
            Assert.Equal(t1, session.StartedAt);
        }
    }

    [Fact]
    public void FormatEvidenceMarkdown_TracksOnlyContextDeltasAndSanitizesBracketCaptions()
    {
        var session = new EvidenceSession();
        var t0 = new DateTime(2026, 12, 27, 18, 0, 0);

        using var bmp = CreateSolidBitmap(100, 50, Color.Black);
        session.AddStep(
            bmp,
            CreateStepContext(t0, appName: "Chrome", windowTitle: "Login - Portal", url: "https://portal.example.org/login"),
            caption: "Enter credentials");

        // Step 2: identical app & window, changed URL -> only URL delta should appear under Step 2
        session.AddStep(
            bmp,
            CreateStepContext(t0.AddSeconds(7), appName: "Chrome", windowTitle: "Login - Portal", url: "https://portal.example.org/2fa"),
            caption: "Submit [OTP] token");

        // Step 3: +75s (+1m 15s), switched app & screen, no custom caption
        session.AddStep(
            bmp,
            CreateStepContext(
                t0.AddSeconds(75),
                appName: "Authenticator",
                appVersion: "2.4.0",
                windowTitle: "OTP Codes",
                url: null,
                screenW: 2560,
                screenH: 1440,
                dpi: 150));

        string md = ContextFormatter.FormatEvidenceMarkdown(session.Steps);

        // Baseline environment appears once at top
        Assert.Contains("- **Started:** 2026-12-27 18:00:00", md);
        Assert.Contains("- **URL:** https://portal.example.org/login", md);

        // Step 2 checks: elapsed +7s, changed URL, sanitized brackets in image alt text, no redundant App line
        int step2Idx = md.IndexOf("#### Step 2", StringComparison.Ordinal);
        int step3Idx = md.IndexOf("#### Step 3", StringComparison.Ordinal);
        Assert.True(step2Idx > 0 && step3Idx > step2Idx);

        string step2Block = md[step2Idx..step3Idx];
        Assert.Contains("(+7s)", step2Block);
        Assert.Contains("- **URL:** https://portal.example.org/2fa", step2Block);
        Assert.DoesNotContain("- **App:**", step2Block);
        Assert.DoesNotContain("- **Window:**", step2Block);
        Assert.Contains("- ![Step 2 — Submit (OTP) token](step-02.png)", step2Block);

        string step3Block = md[step3Idx..];
        Assert.Contains("(+1m 15s)", step3Block);
        Assert.Contains("- **App:** Authenticator 2.4.0", step3Block);
        Assert.Contains("- **Window:** OTP Codes", step3Block);
        Assert.Contains("- **URL:** *(none)*", step3Block);
        Assert.Contains("- **Screen:** 2560x1440 @ 150%", step3Block);
        Assert.Contains("- ![Step 3](step-03.png)", step3Block);
    }

    [Fact]
    public void FormatEvidenceMarkdown_EscapesHtmlAndMarkdownMetacharactersInCaptionsAndTitles()
    {
        var session = new EvidenceSession();
        var t0 = new DateTime(2026, 12, 27, 18, 30, 0);

        using var bmp = CreateSolidBitmap(64, 64, Color.DarkSlateBlue);
        session.AddStep(
            bmp,
            CreateStepContext(t0, windowTitle: "Dialog <admin_mode> *unsaved*"),
            caption: "Injected <img src=x onerror=alert(1)> *bold* `code`");

        string md = ContextFormatter.FormatEvidenceMarkdown(session.Steps);

        Assert.DoesNotContain(" <img", md);
        Assert.Contains(@"\<img src=x onerror=alert(1)\> \*bold\* \`code\`", md);
        Assert.Contains(@"Dialog \<admin\_mode\> \*unsaved\*", md);
        Assert.Contains("![Step 1 — Injected (img src=x onerror=alert(1)) *bold* `code`](step-01.png)", md);
    }

    [Fact]
    public void NormalizeCaption_NeverSplitsUtf16SurrogatePairAtMaxLengthBoundary()
    {
        // Place a 2-char UTF-16 surrogate pair (emoji "🧪" = \uD83E\uDDEA) right across index 159..160
        string prefix = new('x', EvidenceSession.MaxCaptionLength - 1);
        string input = prefix + "🧪trailing";

        string? normalized = EvidenceSession.NormalizeCaption(input);

        Assert.NotNull(normalized);
        Assert.Equal(EvidenceSession.MaxCaptionLength - 1, normalized.Length);
        Assert.False(char.IsHighSurrogate(normalized[^1]));
    }

    [Fact]
    public void Export_LeavesNoStagingDirectoriesBehind()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "MuteSnip_EvidenceStaging_" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EvidenceSession();
            using (var bmp = CreateSolidBitmap(32, 32, Color.Purple))
            {
                session.AddStep(bmp, CreateStepContext(new DateTime(2026, 12, 27, 19, 15, 0)));
            }

            session.Export(tempDir);

            string[] dirs = Directory.GetDirectories(tempDir);
            Assert.Single(dirs);
            Assert.DoesNotContain(dirs, d => Path.GetFileName(d).StartsWith(".evidence_staging_", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void NormalizeCaption_CollapsesMultilineWhitespaceAndClampsLength()
    {
        Assert.Null(EvidenceSession.NormalizeCaption(null));
        Assert.Null(EvidenceSession.NormalizeCaption("   \r\n\t  "));
        Assert.Equal("Click Submit button", EvidenceSession.NormalizeCaption("  Click \r\n\t Submit   \n button  "));

        string longInput = new('A', 220);
        string? normalized = EvidenceSession.NormalizeCaption(longInput);
        Assert.NotNull(normalized);
        Assert.Equal(EvidenceSession.MaxCaptionLength, normalized.Length);
    }

    [Fact]
    public void EvidenceSession_EnforcesMaxStepsAndRejectsEmptyExport()
    {
        var session = new EvidenceSession();
        Assert.Throws<InvalidOperationException>(() => session.Export(@"C:\Projects\demo\out"));

        using var bmp = CreateSolidBitmap(16, 16, Color.Gray);
        var t0 = new DateTime(2026, 12, 27, 19, 0, 0);
        for (int i = 0; i < EvidenceSession.MaxSteps; i++)
        {
            Assert.True(session.CanAddStep);
            session.AddStep(bmp, CreateStepContext(t0.AddSeconds(i)));
        }

        Assert.False(session.CanAddStep);
        Assert.Throws<InvalidOperationException>(() => session.AddStep(bmp, CreateStepContext(t0.AddSeconds(99))));
    }

    [Fact]
    public void FormatTrayTooltip_IncludesEvidenceCountAndStaysWithin63CharLimit()
    {
        string idle = TrayService.FormatTrayTooltip("PrintScreen / Ctrl+Shift+S", activeEvidenceSteps: 0);
        Assert.Equal("MuteSnip (PrintScreen / Ctrl+Shift+S)", idle);
        Assert.True(idle.Length <= 63);

        string activeLong = TrayService.FormatTrayTooltip(
            "PrintScreen / Ctrl+Alt+Shift+PageDown+ExtraLongLabel",
            activeEvidenceSteps: 4);
        Assert.StartsWith("MuteSnip [Evidence: 4]", activeLong, StringComparison.Ordinal);
        Assert.True(activeLong.Length <= 63);
    }

    [Fact]
    public void FormatEvidenceMarkdown_EscapesBracketsAndNewlinesAndShows2xCaptureSize()
    {
        var session = new EvidenceSession();
        using var bmp = CreateSolidBitmap(64, 36, Color.SteelBlue);
        var ctx = CreateStepContext(
            new DateTime(2026, 12, 30, 12, 0, 0),
            windowTitle: "Alert ![img](https://example.org/p.png)\nSecondLine")
            .WithSelectionSize(64, 36);

        session.AddStep(bmp, ctx, caption: "Upscaled step", upscale2x: true);

        string md = ContextFormatter.FormatEvidenceMarkdown(session.Steps);
        Assert.Contains("128x72 px (2×)", md);
        Assert.Contains(@"Alert !\[img\](https://example.org/p.png) SecondLine", md);
        Assert.DoesNotContain("\nSecondLine", md);
    }
}
