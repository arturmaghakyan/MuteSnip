using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MuteSnip.Evidence;

namespace MuteSnip.SystemIntegration;

public sealed class TrayService : IDisposable
{
    private static readonly Color MenuSurfaceColor = Color.FromArgb(43, 43, 43);
    private static readonly Color MenuTextColor = Color.FromArgb(243, 243, 243);

    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _captureMenuItem;
    private readonly ToolStripMenuItem _evidenceMenu;
    private readonly ToolStripMenuItem _evidenceCaptureStepItem;
    private readonly ToolStripMenuItem _evidenceFinishItem;
    private readonly ToolStripMenuItem _evidenceDiscardItem;
    private readonly ToolStripMenuItem _startupMenuItem;
    private string _outputDirectory;
    private string _activeHotkeysLabel;
    private int _activeEvidenceSteps;

    public event Action? CaptureRequested;
    public event Action<int>? DelayedCaptureRequested;
    public event Action? CaptureEvidenceStepRequested;
    public event Action? FinishEvidenceRequested;
    public event Action? DiscardEvidenceRequested;
    public event Action? OpenImageRequested;
    public event Action? PasteImageRequested;
    public event Action? CopyLastMarkdownRequested;
    public event Action? OpenSettingsRequested;
    public event Action<bool>? StartWithWindowsToggled;
    public event Action? ExitRequested;

    public TrayService(string outputDirectory, string activeHotkeysLabel, bool startWithWindowsEnabled = false)
    {
        _outputDirectory = outputDirectory;
        _activeHotkeysLabel = activeHotkeysLabel;
        _trayIcon = CreateAppIcon();

        var renderer = new DarkTrayMenuRenderer();

        var menu = new ContextMenuStrip
        {
            Renderer = renderer,
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Padding = new Padding(4),
            BackColor = MenuSurfaceColor,
            ForeColor = MenuTextColor
        };
        _contextMenu = menu;
        menu.HandleCreated += (_, _) => ApplyRoundedCorners(menu.Handle);

        _captureMenuItem = new ToolStripMenuItem("Capture screenshot")
        {
            ShortcutKeyDisplayString = activeHotkeysLabel
        };
        _captureMenuItem.Click += (_, _) => CaptureRequested?.Invoke();
        menu.Items.Add(_captureMenuItem);

        var delaySubMenu = new ToolStripMenuItem("Capture with delay");
        AddDelayItem(delaySubMenu, "3 seconds", 3);
        AddDelayItem(delaySubMenu, "5 seconds", 5);
        ConfigureDarkSubMenu(delaySubMenu, renderer);
        menu.Items.Add(delaySubMenu);

        _evidenceMenu = new ToolStripMenuItem("Evidence Mode");
        _evidenceCaptureStepItem = new ToolStripMenuItem("Capture step 1");
        _evidenceCaptureStepItem.Click += (_, _) => CaptureEvidenceStepRequested?.Invoke();
        _evidenceFinishItem = new ToolStripMenuItem("Finish & export")
        {
            Enabled = false
        };
        _evidenceFinishItem.Click += (_, _) => FinishEvidenceRequested?.Invoke();
        _evidenceDiscardItem = new ToolStripMenuItem("Discard session")
        {
            Enabled = false
        };
        _evidenceDiscardItem.Click += (_, _) => DiscardEvidenceRequested?.Invoke();
        _evidenceMenu.DropDownItems.Add(_evidenceCaptureStepItem);
        _evidenceMenu.DropDownItems.Add(_evidenceFinishItem);
        _evidenceMenu.DropDownItems.Add(new ToolStripSeparator());
        _evidenceMenu.DropDownItems.Add(_evidenceDiscardItem);
        ConfigureDarkSubMenu(_evidenceMenu, renderer);
        menu.Items.Add(_evidenceMenu);

        menu.Items.Add("Open image…", null, (_, _) => OpenImageRequested?.Invoke());
        menu.Items.Add("Paste from clipboard", null, (_, _) => PasteImageRequested?.Invoke());
        menu.Items.Add("Copy last environment (MD)", null, (_, _) => CopyLastMarkdownRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open screenshots folder", null, (_, _) => OpenOutputFolder());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettingsRequested?.Invoke());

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

        _activeHotkeysLabel = activeHotkeysLabel;
        _captureMenuItem.Text = "Capture screenshot";
        _captureMenuItem.ShortcutKeyDisplayString = activeHotkeysLabel;
        _notifyIcon.Text = FormatTrayTooltip(_activeHotkeysLabel, _activeEvidenceSteps);
    }

    public void UpdateEvidenceState(int activeSteps)
    {
        _activeEvidenceSteps = Math.Clamp(activeSteps, 0, EvidenceSession.MaxSteps);
        bool hasSteps = _activeEvidenceSteps > 0;
        bool canAddStep = _activeEvidenceSteps < EvidenceSession.MaxSteps;

        _evidenceMenu.Text = hasSteps ? $"Evidence Mode ({_activeEvidenceSteps})" : "Evidence Mode";
        _evidenceCaptureStepItem.Text = canAddStep
            ? $"Capture step {_activeEvidenceSteps + 1}"
            : $"Limit reached ({EvidenceSession.MaxSteps} steps)";
        _evidenceCaptureStepItem.Enabled = canAddStep;
        _evidenceFinishItem.Text = hasSteps
            ? $"Finish & export ({_activeEvidenceSteps} {(_activeEvidenceSteps == 1 ? "step" : "steps")})"
            : "Finish & export";
        _evidenceFinishItem.Enabled = hasSteps;
        _evidenceDiscardItem.Enabled = hasSteps;
        _notifyIcon.Text = FormatTrayTooltip(_activeHotkeysLabel, _activeEvidenceSteps);
    }

    internal static string FormatTrayTooltip(string activeHotkeysLabel, int activeEvidenceSteps = 0)
    {
        string text = activeEvidenceSteps > 0
            ? $"MuteSnip [Evidence: {activeEvidenceSteps}] ({activeHotkeysLabel})"
            : $"MuteSnip ({activeHotkeysLabel})";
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

    private void AddDelayItem(ToolStripMenuItem parent, string text, int seconds)
    {
        parent.DropDownItems.Add(text, null, (_, _) => DelayedCaptureRequested?.Invoke(seconds));
    }

    private static void ConfigureDarkSubMenu(ToolStripMenuItem parent, DarkTrayMenuRenderer renderer)
    {
        parent.DropDown.Renderer = renderer;
        if (parent.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.ShowImageMargin = false;
            dropDown.ShowCheckMargin = true;
            dropDown.Padding = new Padding(4);
            dropDown.BackColor = MenuSurfaceColor;
            dropDown.ForeColor = MenuTextColor;
            dropDown.HandleCreated += (_, _) => ApplyRoundedCorners(dropDown.Handle);
        }
    }

    private static void ApplyRoundedCorners(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            const int DwmwaWindowCornerPreference = 33;
            const int DwmwcpRound = 2;
            int preference = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        }
        catch
        {
            // Square corners remain on older Windows builds.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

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

internal sealed class DarkTrayColorTable : ProfessionalColorTable
{
    private static readonly Color Surface = Color.FromArgb(43, 43, 43);
    private static readonly Color Border = Color.FromArgb(58, 58, 58);
    private static readonly Color Hover = Color.FromArgb(56, 56, 56);
    private static readonly Color Separator = Color.FromArgb(56, 56, 56);

    public DarkTrayColorTable()
    {
        UseSystemColors = false;
    }

    public override Color ToolStripDropDownBackground => Surface;
    public override Color ImageMarginGradientBegin => Surface;
    public override Color ImageMarginGradientMiddle => Surface;
    public override Color ImageMarginGradientEnd => Surface;
    public override Color MenuBorder => Border;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color MenuItemSelected => Hover;
    public override Color MenuItemSelectedGradientBegin => Hover;
    public override Color MenuItemSelectedGradientEnd => Hover;
    public override Color MenuItemPressedGradientBegin => Hover;
    public override Color MenuItemPressedGradientMiddle => Hover;
    public override Color MenuItemPressedGradientEnd => Hover;
    public override Color SeparatorDark => Separator;
    public override Color SeparatorLight => Separator;
    public override Color MenuStripGradientBegin => Surface;
    public override Color MenuStripGradientEnd => Surface;
}

internal sealed class DarkTrayMenuRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color SurfaceColor = Color.FromArgb(43, 43, 43);
    private static readonly Color BorderColor = Color.FromArgb(58, 58, 58);
    private static readonly Color HoverColor = Color.FromArgb(56, 56, 56);
    private static readonly Color SeparatorColor = Color.FromArgb(56, 56, 56);
    private static readonly Color TextColor = Color.FromArgb(243, 243, 243);
    private static readonly Color DisabledTextColor = Color.FromArgb(109, 109, 109);
    private static readonly Color ShortcutTextColor = Color.FromArgb(157, 157, 157);

    public DarkTrayMenuRenderer()
        : base(new DarkTrayColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(SurfaceColor);
        e.Graphics.FillRectangle(brush, e.ToolStrip.ClientRectangle);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled)
        {
            return;
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle bounds = new(
            4,
            4,
            Math.Max(1, e.Item.Width - 8),
            Math.Max(1, e.Item.Height - 8));

        using var path = CreateRoundedRectangle(bounds, 4);
        using var brush = new SolidBrush(HoverColor);
        g.FillPath(brush, path);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        Rectangle bounds = e.AffectedBounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = new Rectangle(0, 0, e.ToolStrip.Width, e.ToolStrip.Height);
        }

        var rect = new Rectangle(
            bounds.Left,
            bounds.Top,
            Math.Max(1, bounds.Width - 1),
            Math.Max(1, bounds.Height - 1));

        using var pen = new Pen(BorderColor);
        e.Graphics.DrawRectangle(pen, rect);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        int left = 10;
        int right = Math.Max(left + 1, e.Item.Width - 10);

        using var pen = new Pen(SeparatorColor);
        e.Graphics.DrawLine(pen, left, y, right, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        Color color;
        if (!e.Item.Enabled)
        {
            color = DisabledTextColor;
        }
        else if (IsShortcutText(e))
        {
            color = ShortcutTextColor;
        }
        else
        {
            color = TextColor;
        }

        TextRenderer.DrawText(e.Graphics, e.Text, e.Item.Font, e.TextRectangle, color, e.TextFormat);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle r = e.ImageRectangle;
        if (r.Width <= 0 || r.Height <= 0)
        {
            r = new Rectangle(8, 8, 16, 16);
        }

        using var pen = new Pen(Color.White, 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        var points = new[]
        {
            new PointF(r.Left + r.Width * 0.18f, r.Top + r.Height * 0.55f),
            new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.78f),
            new PointF(r.Left + r.Width * 0.82f, r.Top + r.Height * 0.25f)
        };

        g.DrawLines(pen, points);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        ToolStripItem? item = e.Item;
        if (item is null)
        {
            return;
        }

        Color color = item.Selected && item.Enabled ? Color.White : ShortcutTextColor;
        Rectangle r = e.ArrowRectangle;
        if (r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        float cx = r.Left + (r.Width / 2f);
        float cy = r.Top + (r.Height / 2f);
        float half = Math.Max(Math.Min(r.Width, r.Height) / 4f, 2f);

        PointF[] points = e.Direction switch
        {
            ArrowDirection.Up => new[]
            {
                new PointF(cx - half, cy + (half / 2f)),
                new PointF(cx, cy - (half / 2f)),
                new PointF(cx + half, cy + (half / 2f))
            },
            ArrowDirection.Left => new[]
            {
                new PointF(cx + (half / 2f), cy - half),
                new PointF(cx - (half / 2f), cy),
                new PointF(cx + (half / 2f), cy + half)
            },
            ArrowDirection.Right => new[]
            {
                new PointF(cx - (half / 2f), cy - half),
                new PointF(cx + (half / 2f), cy),
                new PointF(cx - (half / 2f), cy + half)
            },
            _ => new[]
            {
                new PointF(cx - half, cy - (half / 2f)),
                new PointF(cx, cy + (half / 2f)),
                new PointF(cx + half, cy - (half / 2f))
            }
        };

        using var pen = new Pen(color, 1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(pen, points);
    }

    private static bool IsShortcutText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item is not ToolStripMenuItem menuItem)
        {
            return false;
        }

        string? shortcut = menuItem.ShortcutKeyDisplayString;
        return !string.IsNullOrEmpty(shortcut)
            && string.Equals(e.Text, shortcut, StringComparison.Ordinal);
    }

    private static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Max(1, radius * 2);

        if (bounds.Width <= diameter || bounds.Height <= diameter)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
