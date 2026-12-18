using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Microsoft.Win32;

namespace MuteSnip.Context;

public sealed class QaContextCollector
{
    private static readonly TimeSpan DefaultUrlTimeout = TimeSpan.FromMilliseconds(350);

    private static readonly Dictionary<string, string> KnownBrowsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome",
        ["msedge"] = "Edge",
        ["firefox"] = "Firefox",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
        ["arc"] = "Arc",
        ["browser"] = "Yandex Browser",
        ["waterfox"] = "Waterfox",
        ["librewolf"] = "LibreWolf"
    };

    public QaContext CaptureForegroundContext(TimeSpan? urlTimeout = null)
    {
        var timestamp = DateTime.Now;
        string osVersion = ReadOsVersion();

        IntPtr hwnd = GetForegroundWindow();
        string? windowTitle = hwnd != IntPtr.Zero ? ReadWindowTitle(hwnd) : null;

        string? processName = null;
        string? appDisplayName = null;
        string? appVersion = null;
        string? browserUrl = null;

        if (hwnd != IntPtr.Zero)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0)
            {
                (processName, appDisplayName, appVersion) = ReadProcessMetadata((int)pid);
            }

            if (!string.IsNullOrWhiteSpace(processName) && KnownBrowsers.ContainsKey(processName))
            {
                browserUrl = TryReadBrowserUrlWithTimeout(hwnd, urlTimeout ?? DefaultUrlTimeout);
            }
        }

        var (screenWidth, screenHeight, dpiPercent) = ReadDisplayMetrics(hwnd);

        return new QaContext(
            Timestamp: timestamp,
            OsVersion: osVersion,
            ProcessName: processName,
            AppDisplayName: appDisplayName,
            AppVersion: appVersion,
            WindowTitle: windowTitle,
            BrowserUrl: browserUrl,
            ScreenWidth: screenWidth,
            ScreenHeight: screenHeight,
            DpiPercent: dpiPercent);
    }

    public static string? NormalizeAppVersion(string? rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return null;
        }

        string trimmed = rawVersion.Trim();
        int plusIndex = trimmed.IndexOf('+');
        if (plusIndex > 0)
        {
            trimmed = trimmed[..plusIndex];
        }

        int spaceIndex = trimmed.IndexOf(' ');
        if (spaceIndex > 0)
        {
            trimmed = trimmed[..spaceIndex];
        }

        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    public static string? NormalizeBrowserUrl(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        string candidate = rawValue.Trim();
        if (candidate.Contains('\r') || candidate.Contains('\n'))
        {
            return null;
        }

        // Chrome/Edge hide the "file:///" scheme in the omnibox and show "D:/dir/page.html?x=1" instead.
        if (candidate.Length >= 3 && char.IsAsciiLetter(candidate[0]) && candidate[1] == ':' && candidate[2] is '/' or '\\')
        {
            return "file:///" + candidate.Replace('\\', '/');
        }

        if (candidate.Contains(' '))
        {
            return null;
        }

        if (candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("edge://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return candidate;
        }

        if (candidate.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return $"http://{candidate}";
        }

        int slashIndex = candidate.IndexOf('/');
        string hostPart = slashIndex >= 0 ? candidate[..slashIndex] : candidate;
        if (hostPart.Contains('.') && !hostPart.StartsWith('.') && !hostPart.EndsWith('.'))
        {
            return $"https://{candidate}";
        }

        return null;
    }

    public static string FormatOsVersion(string? productName, string? displayVersion, string? buildNumber, int? ubr)
    {
        string name = string.IsNullOrWhiteSpace(productName) ? "Windows" : productName.Trim();

        if (int.TryParse(buildNumber, out int build) && build >= 22000 &&
            name.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
        {
            name = name.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
        }

        var sb = new StringBuilder(name);
        if (!string.IsNullOrWhiteSpace(displayVersion))
        {
            sb.Append(' ').Append(displayVersion.Trim());
        }

        if (!string.IsNullOrWhiteSpace(buildNumber))
        {
            sb.Append(" (Build ").Append(buildNumber.Trim());
            if (ubr is > 0)
            {
                sb.Append('.').Append(ubr.Value);
            }
            sb.Append(')');
        }

        return sb.ToString();
    }

    private static string ReadOsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                string? productName = key.GetValue("ProductName") as string;
                string? displayVersion = key.GetValue("DisplayVersion") as string
                                         ?? key.GetValue("ReleaseId") as string;
                string? buildNumber = key.GetValue("CurrentBuildNumber") as string
                                      ?? key.GetValue("CurrentBuild") as string;
                int? ubr = key.GetValue("UBR") is int ubrValue ? ubrValue : null;

                return FormatOsVersion(productName, displayVersion, buildNumber, ubr);
            }
        }
        catch
        {
            // Fall back to Environment.OSVersion below.
        }

        return Environment.OSVersion.VersionString;
    }

    private static string? ReadWindowTitle(IntPtr hwnd)
    {
        int length = GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return null;
        }

        var buffer = new StringBuilder(length + 1);
        int copied = GetWindowText(hwnd, buffer, buffer.Capacity);
        if (copied <= 0)
        {
            return null;
        }

        string title = buffer.ToString().Trim();
        return string.IsNullOrEmpty(title) ? null : title;
    }

    private static (string? ProcessName, string? DisplayName, string? Version) ReadProcessMetadata(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            string processName = process.ProcessName;
            string? displayName = KnownBrowsers.TryGetValue(processName, out string? browserName)
                ? browserName
                : null;
            string? version = null;

            try
            {
                string? exePath = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    var info = FileVersionInfo.GetVersionInfo(exePath);
                    version = NormalizeAppVersion(info.ProductVersion) ?? NormalizeAppVersion(info.FileVersion);

                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        displayName = !string.IsNullOrWhiteSpace(info.FileDescription)
                            ? info.FileDescription.Trim()
                            : !string.IsNullOrWhiteSpace(info.ProductName)
                                ? info.ProductName.Trim()
                                : processName;
                    }
                }
            }
            catch
            {
                // Access can be denied for elevated processes.
            }

            displayName ??= processName;
            return (processName, displayName, version);
        }
        catch
        {
            return (null, null, null);
        }
    }

    private static (int Width, int Height, int DpiPercent) ReadDisplayMetrics(IntPtr hwnd)
    {
        var screen = hwnd != IntPtr.Zero
            ? System.Windows.Forms.Screen.FromHandle(hwnd)
            : System.Windows.Forms.Screen.PrimaryScreen;

        int width = screen?.Bounds.Width ?? 0;
        int height = screen?.Bounds.Height ?? 0;

        int dpiPercent = 100;
        try
        {
            uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 96;
            if (dpi >= 96)
            {
                dpiPercent = (int)Math.Round(dpi * 100.0 / 96.0);
            }
        }
        catch
        {
            dpiPercent = 100;
        }

        return (width, height, dpiPercent);
    }

    private static string? TryReadBrowserUrlWithTimeout(IntPtr hwnd, TimeSpan timeout)
    {
        try
        {
            var task = Task.Run(() => ReadBrowserUrl(hwnd));
            return task.Wait(timeout) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadBrowserUrl(IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null)
            {
                return null;
            }

            var editCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
            var edits = root.FindAll(TreeScope.Descendants, editCondition);

            string? fallbackUrl = null;
            for (int i = 0; i < edits.Count; i++)
            {
                var element = edits[i];
                if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObj) ||
                    patternObj is not ValuePattern valuePattern)
                {
                    continue;
                }

                string? rawValue = valuePattern.Current.Value;
                string? normalized = NormalizeBrowserUrl(rawValue);
                if (normalized is null)
                {
                    continue;
                }

                string name = element.Current.Name ?? string.Empty;
                string automationId = element.Current.AutomationId ?? string.Empty;
                if (IsAddressBarElement(name, automationId))
                {
                    return normalized;
                }

                fallbackUrl ??= normalized;
            }

            return fallbackUrl;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsAddressBarElement(string name, string automationId)
    {
        return name.Contains("address", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("search", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("адрес", StringComparison.OrdinalIgnoreCase) ||
               automationId.Contains("urlbar", StringComparison.OrdinalIgnoreCase) ||
               automationId.Contains("address", StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);
}
