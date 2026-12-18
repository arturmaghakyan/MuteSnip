using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuteSnip.SystemIntegration;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripItem _captureMenuItem;
    private readonly ToolStripMenuItem _startupMenuItem;
    private string _outputDirectory;

    public event Action? CaptureRequested;
    public event Action<int>? DelayedCaptureRequested;
    public event Action? OpenImageRequested;
    public event Action? PasteImageRequested;
    public event Action? CopyLastMarkdownRequested;
    public event Action<string>? OutputDirectoryChanged;
    public event Action? OpenSettingsRequested;
    public event Action? ReloadSettingsRequested;
    public event Action<bool>? StartWithWindowsToggled;
    public event Action? ExitRequested;

    public TrayService(string outputDirectory, string activeHotkeysLabel, bool startWithWindowsEnabled = false)
    {
        _outputDirectory = outputDirectory;
        _trayIcon = CreateAppIcon();

        var menu = new ContextMenuStrip();
        _contextMenu = menu;
        _captureMenuItem = menu.Items.Add($"Capture screenshot ({activeHotkeysLabel})", null, (_, _) => CaptureRequested?.Invoke());
        menu.Items.Add("Capture with 3s delay", null, (_, _) => DelayedCaptureRequested?.Invoke(3));
        menu.Items.Add("Capture with 5s delay", null, (_, _) => DelayedCaptureRequested?.Invoke(5));
        menu.Items.Add("Open image...", null, (_, _) => OpenImageRequested?.Invoke());
        menu.Items.Add("Paste image from clipboard", null, (_, _) => PasteImageRequested?.Invoke());
        menu.Items.Add("Copy last environment (MD)", null, (_, _) => CopyLastMarkdownRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open screenshots folder", null, (_, _) => OpenOutputFolder());
        menu.Items.Add("Change save folder...", null, (_, _) => ChooseOutputFolder());
        menu.Items.Add("Edit settings.json...", null, (_, _) => OpenSettingsRequested?.Invoke());
        menu.Items.Add("Reload settings", null, (_, _) => ReloadSettingsRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());

        _startupMenuItem = new ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = startWithWindowsEnabled
        };
        _startupMenuItem.Click += (_, _) => StartWithWindowsToggled?.Invoke(_startupMenuItem.Checked);
        menu.Items.Add(_startupMenuItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = FormatTrayTooltip(activeHotkeysLabel),
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                CaptureRequested?.Invoke();
            }
        };
    }

    public void UpdateConfiguration(string outputDirectory, string activeHotkeysLabel)
    {
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            _outputDirectory = outputDirectory;
        }

        _captureMenuItem.Text = $"Capture screenshot ({activeHotkeysLabel})";
        _notifyIcon.Text = FormatTrayTooltip(activeHotkeysLabel);
    }

    private static string FormatTrayTooltip(string activeHotkeysLabel)
    {
        string text = $"MuteSnip ({activeHotkeysLabel})";
        return text[..Math.Min(63, text.Length)];
    }

    public void SetStartWithWindowsChecked(bool isChecked)
    {
        _startupMenuItem.Checked = isChecked;
    }

    public void ShowNotification(string title, string message)
    {
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(2500);
    }

    private void OpenOutputFolder()
    {
        try
        {
            string fullPath = Path.GetFullPath(_outputDirectory);
            if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathRooted(fullPath))
            {
                ShowNotification("Cannot open folder", "Only local, rooted folders can be opened.");
                return;
            }

            Directory.CreateDirectory(fullPath);

            var startInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(fullPath);
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            ShowNotification("Cannot open folder", ex.Message);
        }
    }

    private void ChooseOutputFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select folder for saving screenshots",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(_outputDirectory)
                ? _outputDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };

        if (dialog.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _outputDirectory = dialog.SelectedPath;
            OutputDirectoryChanged?.Invoke(_outputDirectory);
        }
    }

    private static Icon CreateAppIcon()
    {
        try
        {
            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                using var associated = Icon.ExtractAssociatedIcon(processPath);
                if (associated is not null)
                {
                    return (Icon)associated.Clone();
                }
            }
        }
        catch
        {
            // Fallback to generated vector icon
        }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(14, 165, 233)); // #0EA5E9
            g.FillEllipse(bgBrush, 2, 2, 28, 28);

            using var pen = new Pen(Color.White, 2.5f);
            g.DrawRectangle(pen, 8, 10, 16, 12);
            g.DrawEllipse(pen, 13, 13, 6, 6);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip = null;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _trayIcon.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
