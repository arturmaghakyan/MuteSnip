using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MuteSnip.Capture;

public sealed record CapturedScreen(Bitmap Image, Rectangle PhysicalBounds) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

public sealed record MonitorInfo(
    int Index,
    string DeviceName,
    bool IsPrimary,
    Rectangle PhysicalBounds,
    uint DpiX,
    uint DpiY);

public sealed record WindowInfo(
    long Handle,
    string Title,
    string ProcessName,
    Rectangle PhysicalBounds,
    bool IsMinimized);

internal readonly record struct CursorPlacement(int DrawX, int DrawY, int DrawWidth, int DrawHeight);

public sealed class ScreenCapturer
{
    private const int SM_CXCURSOR = 13;
    private const int SM_CYCURSOR = 14;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int CURSOR_SHOWING = 0x00000001;
    private const uint DI_NORMAL = 0x0003;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const int MDT_EFFECTIVE_DPI = 0;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public CapturedScreen CaptureVirtualScreen(bool includeCursor = true)
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            var bounds = GetVirtualScreenPhysicalBoundsCore();
            return CapturePhysicalBoundsCore(bounds, includeCursor);
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    public CapturedScreen CaptureRegion(Rectangle physicalBounds, bool includeCursor = true)
    {
        if (physicalBounds.Width <= 0 || physicalBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(physicalBounds), "Capture region width and height must be positive.");
        }

        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            var virtualBounds = GetVirtualScreenPhysicalBoundsCore();
            var clamped = Rectangle.Intersect(physicalBounds, virtualBounds);
            if (clamped.Width <= 0 || clamped.Height <= 0)
            {
                throw new InvalidOperationException(
                    $"Requested capture region ({physicalBounds.X},{physicalBounds.Y},{physicalBounds.Width},{physicalBounds.Height}) does not intersect the virtual screen ({virtualBounds.X},{virtualBounds.Y},{virtualBounds.Width},{virtualBounds.Height}).");
            }

            return CapturePhysicalBoundsCore(clamped, includeCursor);
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    public CapturedScreen CaptureActiveWindow(bool includeCursor = true)
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("No active foreground window found to capture.");
            }

            RECT rect;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>());
            if (hr != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            {
                if (!GetWindowRect(hwnd, out rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                {
                    throw new InvalidOperationException("Could not determine bounds of the active foreground window.");
                }
            }

            var windowBounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            var virtualBounds = GetVirtualScreenPhysicalBoundsCore();
            var clamped = Rectangle.Intersect(windowBounds, virtualBounds);
            if (clamped.Width <= 0 || clamped.Height <= 0)
            {
                throw new InvalidOperationException("Active foreground window is outside the visible desktop bounds.");
            }

            return CapturePhysicalBoundsCore(clamped, includeCursor);
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    public IReadOnlyList<WindowInfo> ListWindows(bool includeMinimized = false)
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            var windows = new List<WindowInfo>();
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd))
                {
                    return true;
                }

                bool isMinimized = IsIconic(hwnd);
                if (isMinimized && !includeMinimized)
                {
                    return true;
                }

                // Skip DWM-cloaked windows (background UWP apps, other virtual desktops)
                if (DwmGetWindowAttributeInt(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                {
                    return true;
                }

                int titleLen = GetWindowTextLength(hwnd);
                if (titleLen <= 0)
                {
                    return true;
                }

                var sb = new System.Text.StringBuilder(titleLen + 1);
                if (GetWindowText(hwnd, sb, sb.Capacity) <= 0)
                {
                    return true;
                }

                string title = sb.ToString().Trim();
                if (string.IsNullOrWhiteSpace(title))
                {
                    return true;
                }

                Rectangle bounds = Rectangle.Empty;
                if (!isMinimized)
                {
                    if (!TryGetWindowPhysicalBounds(hwnd, out bounds) || bounds.Width < 32 || bounds.Height < 32)
                    {
                        return true;
                    }
                }

                string processName = ReadProcessNameSafe(hwnd);
                windows.Add(new WindowInfo(hwnd.ToInt64(), title, processName, bounds, isMinimized));
                return true;
            }, IntPtr.Zero);

            return windows;
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    public WindowInfo FindWindow(string? titleContains, string? processName, long? handle = null)
    {
        if (handle is > 0)
        {
            var all = ListWindows(includeMinimized: true);
            var byHandle = all.FirstOrDefault(w => w.Handle == handle.Value);
            if (byHandle is null)
            {
                throw new InvalidOperationException($"No visible window found with handle {handle.Value}.");
            }

            return byHandle;
        }

        if (string.IsNullOrWhiteSpace(titleContains) && string.IsNullOrWhiteSpace(processName))
        {
            throw new ArgumentException("Specify at least one of window_title, window_process, or window_handle.");
        }

        var windows = ListWindows(includeMinimized: true);
        var match = windows.FirstOrDefault(w =>
            (string.IsNullOrWhiteSpace(titleContains) || w.Title.Contains(titleContains.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(processName) || MatchesProcessName(w.ProcessName, processName.Trim())));

        if (match is null)
        {
            throw new InvalidOperationException(
                $"No visible window matched (title='{titleContains ?? "*"}', process='{processName ?? "*"}'). Call list_windows to inspect available windows.");
        }

        return match;
    }

    public CapturedScreen CaptureWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            throw new InvalidOperationException("Target window handle is invalid or no longer exists.");
        }

        if (IsIconic(hwnd))
        {
            throw new InvalidOperationException("Target window is minimized. Restore it (it can remain behind other windows) before capturing.");
        }

        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            if (!GetWindowRect(hwnd, out var rawRect) || rawRect.Right <= rawRect.Left || rawRect.Bottom <= rawRect.Top)
            {
                throw new InvalidOperationException("Could not determine dimensions of the target window.");
            }

            int fullWidth = rawRect.Right - rawRect.Left;
            int fullHeight = rawRect.Bottom - rawRect.Top;

            var fullBitmap = new Bitmap(fullWidth, fullHeight, PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(fullBitmap))
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        bool ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                        if (!ok)
                        {
                            ok = PrintWindow(hwnd, hdc, 0);
                        }

                        if (!ok)
                        {
                            throw new InvalidOperationException("PrintWindow failed for the target window.");
                        }
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }

                // Trim invisible DWM shadow border if DWMWA_EXTENDED_FRAME_BOUNDS is narrower than GetWindowRect.
                var fullBounds = Rectangle.FromLTRB(rawRect.Left, rawRect.Top, rawRect.Right, rawRect.Bottom);
                if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var extRect, Marshal.SizeOf<RECT>()) == 0
                    && extRect.Right > extRect.Left && extRect.Bottom > extRect.Top)
                {
                    int cropX = Math.Max(0, extRect.Left - rawRect.Left);
                    int cropY = Math.Max(0, extRect.Top - rawRect.Top);
                    int cropW = Math.Min(fullWidth - cropX, extRect.Right - extRect.Left);
                    int cropH = Math.Min(fullHeight - cropY, extRect.Bottom - extRect.Top);

                    if (cropW > 0 && cropH > 0 && (cropX > 0 || cropY > 0 || cropW < fullWidth || cropH < fullHeight))
                    {
                        var trimmed = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb);
                        using (var gt = Graphics.FromImage(trimmed))
                        {
                            gt.CompositingMode = CompositingMode.SourceCopy;
                            gt.DrawImage(fullBitmap, new Rectangle(0, 0, cropW, cropH), new Rectangle(cropX, cropY, cropW, cropH), GraphicsUnit.Pixel);
                        }

                        fullBitmap.Dispose();
                        return new CapturedScreen(trimmed, Rectangle.FromLTRB(extRect.Left, extRect.Top, extRect.Right, extRect.Bottom));
                    }
                }

                return new CapturedScreen(fullBitmap, fullBounds);
            }
            catch
            {
                fullBitmap.Dispose();
                throw;
            }
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    private static bool TryGetWindowPhysicalBounds(IntPtr hwnd, out Rectangle bounds)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var rect, Marshal.SizeOf<RECT>()) != 0
            || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            if (!GetWindowRect(hwnd, out rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            {
                bounds = Rectangle.Empty;
                return false;
            }
        }

        bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        return true;
    }

    private static string ReadProcessNameSafe(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
            {
                return string.Empty;
            }

            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool MatchesProcessName(string actual, string query)
    {
        if (string.IsNullOrWhiteSpace(actual))
        {
            return false;
        }

        string normalizedQuery = query.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? query[..^4]
            : query;
        return string.Equals(actual, normalizedQuery, StringComparison.OrdinalIgnoreCase)
               || actual.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<MonitorInfo> ListMonitors()
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            var monitors = new List<MonitorInfo>();
            uint systemDpi = GetSystemDpiSafe();

            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
                {
                    var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (GetMonitorInfo(hMonitor, ref info))
                    {
                        var bounds = Rectangle.FromLTRB(
                            info.rcMonitor.Left,
                            info.rcMonitor.Top,
                            info.rcMonitor.Right,
                            info.rcMonitor.Bottom);
                        bool isPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0;

                        uint dpiX = systemDpi;
                        uint dpiY = systemDpi;
                        try
                        {
                            if (GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dx, out uint dy) == 0)
                            {
                                if (dx > 0) dpiX = dx;
                                if (dy > 0) dpiY = dy;
                            }
                        }
                        catch
                        {
                            // Fallback to system DPI when shcore.dll is unavailable
                        }

                        monitors.Add(new MonitorInfo(
                            monitors.Count,
                            info.szDevice ?? $"DISPLAY{monitors.Count + 1}",
                            isPrimary,
                            bounds,
                            dpiX,
                            dpiY));
                    }

                    return true;
                },
                IntPtr.Zero);

            return monitors;
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    private static CapturedScreen CapturePhysicalBoundsCore(Rectangle bounds, bool includeCursor)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("Failed to acquire desktop device context.");
        }

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;

        try
        {
            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, bounds.Width, bounds.Height);
            if (memDc == IntPtr.Zero || hBitmap == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to allocate compatible GDI bitmap for capture.");
            }

            oldObj = SelectObject(memDc, hBitmap);
            BitBlt(memDc, 0, 0, bounds.Width, bounds.Height, screenDc, bounds.Left, bounds.Top, SRCCOPY);

            if (includeCursor)
            {
                DrawCursor(memDc, bounds.Left, bounds.Top);
            }

            SelectObject(memDc, oldObj);
            oldObj = IntPtr.Zero;

            using var ddb = Image.FromHbitmap(hBitmap);
            var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(ddb, 0, 0, bounds.Width, bounds.Height);
            }

            return new CapturedScreen(bitmap, bounds);
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                SelectObject(memDc, oldObj);
            }

            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }

            if (memDc != IntPtr.Zero)
            {
                DeleteDC(memDc);
            }

            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static Rectangle GetVirtualScreenPhysicalBounds()
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            return GetVirtualScreenPhysicalBoundsCore();
        }
        finally
        {
            RestoreDpiContext(prevDpiContext);
        }
    }

    internal static CursorPlacement ComputeCursorPlacement(
        int cursorPhysX,
        int cursorPhysY,
        int virtualLeft,
        int virtualTop,
        int srcWidth,
        int srcHeight,
        int hotspotX,
        int hotspotY,
        uint monitorDpiX,
        uint monitorDpiY,
        uint systemDpi)
    {
        uint baseDpi = systemDpi == 0 ? 96u : systemDpi;
        uint targetDpiX = monitorDpiX == 0 ? baseDpi : monitorDpiX;
        uint targetDpiY = monitorDpiY == 0 ? baseDpi : monitorDpiY;

        double scaleX = (double)targetDpiX / baseDpi;
        double scaleY = (double)targetDpiY / baseDpi;

        int drawWidth = srcWidth > 0 ? Math.Max(1, (int)Math.Round(srcWidth * scaleX)) : 0;
        int drawHeight = srcHeight > 0 ? Math.Max(1, (int)Math.Round(srcHeight * scaleY)) : 0;
        int scaledHotspotX = (int)Math.Round(hotspotX * scaleX);
        int scaledHotspotY = (int)Math.Round(hotspotY * scaleY);

        return new CursorPlacement(
            cursorPhysX - virtualLeft - scaledHotspotX,
            cursorPhysY - virtualTop - scaledHotspotY,
            drawWidth,
            drawHeight);
    }

    private static Rectangle GetVirtualScreenPhysicalBoundsCore()
    {
        int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        return new Rectangle(x, y, width, height);
    }

    private static void DrawCursor(IntPtr targetDc, int virtualLeft, int virtualTop)
    {
        var cursorInfo = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref cursorInfo) || (cursorInfo.flags & CURSOR_SHOWING) == 0 || cursorInfo.hCursor == IntPtr.Zero)
        {
            return;
        }

        if (!GetPhysicalCursorPos(out var physPos))
        {
            physPos = cursorInfo.ptScreenPos;
        }

        IntPtr copied = CopyIcon(cursorInfo.hCursor);
        bool ownsCopy = copied != IntPtr.Zero;
        IntPtr hDrawCursor = ownsCopy ? copied : cursorInfo.hCursor;

        try
        {
            int srcWidth = 0;
            int srcHeight = 0;
            int hotspotX = 0;
            int hotspotY = 0;

            if (GetIconInfo(hDrawCursor, out var iconInfo))
            {
                try
                {
                    hotspotX = iconInfo.xHotspot;
                    hotspotY = iconInfo.yHotspot;

                    IntPtr hbm = iconInfo.hbmColor != IntPtr.Zero ? iconInfo.hbmColor : iconInfo.hbmMask;
                    if (hbm != IntPtr.Zero && GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bm) > 0)
                    {
                        srcWidth = bm.bmWidth;
                        srcHeight = iconInfo.hbmColor != IntPtr.Zero ? bm.bmHeight : bm.bmHeight / 2;
                    }
                }
                finally
                {
                    if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
                    if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
                }
            }

            if (srcWidth <= 0 || srcHeight <= 0)
            {
                srcWidth = GetSystemMetrics(SM_CXCURSOR);
                srcHeight = GetSystemMetrics(SM_CYCURSOR);
            }

            uint systemDpi = GetSystemDpiSafe();
            var (monDpiX, monDpiY) = GetMonitorDpiAtPointSafe(physPos, systemDpi);

            var placement = ComputeCursorPlacement(
                physPos.x,
                physPos.y,
                virtualLeft,
                virtualTop,
                srcWidth,
                srcHeight,
                hotspotX,
                hotspotY,
                monDpiX,
                monDpiY,
                systemDpi);

            DrawIconEx(
                targetDc,
                placement.DrawX,
                placement.DrawY,
                hDrawCursor,
                placement.DrawWidth,
                placement.DrawHeight,
                0,
                IntPtr.Zero,
                DI_NORMAL);
        }
        finally
        {
            if (ownsCopy)
            {
                DestroyIcon(hDrawCursor);
            }
        }
    }

    private static IntPtr TryEnterPerMonitorV2DpiContext()
    {
        try
        {
            return SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static void RestoreDpiContext(IntPtr previousContext)
    {
        if (previousContext == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetThreadDpiAwarenessContext(previousContext);
        }
        catch
        {
            // Ignore on older OS builds without SetThreadDpiAwarenessContext
        }
    }

    private static uint GetSystemDpiSafe()
    {
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi > 0 ? dpi : 96u;
        }
        catch
        {
            return 96u;
        }
    }

    private static (uint DpiX, uint DpiY) GetMonitorDpiAtPointSafe(POINT pt, uint fallbackDpi)
    {
        try
        {
            IntPtr hMonitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0)
            {
                return (dpiX > 0 ? dpiX : fallbackDpi, dpiY > 0 ? dpiY : fallbackDpi);
            }
        }
        catch
        {
            // Fallback to system DPI when shcore.dll is unavailable
        }

        return (fallbackDpi, fallbackDpi);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        uint dwRop);

    [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
    private static extern int GetObject(IntPtr hObject, int nCount, out BITMAP lpObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetPhysicalCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CopyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyWidth,
        uint istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
