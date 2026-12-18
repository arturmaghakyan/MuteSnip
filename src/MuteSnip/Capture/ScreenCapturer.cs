using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MuteSnip.Capture;

public sealed record CapturedScreen(Bitmap Image, Rectangle PhysicalBounds) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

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
    private const int MDT_EFFECTIVE_DPI = 0;
    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public CapturedScreen CaptureVirtualScreen(bool includeCursor = true)
    {
        IntPtr prevDpiContext = TryEnterPerMonitorV2DpiContext();
        try
        {
            var bounds = GetVirtualScreenPhysicalBoundsCore();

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
        finally
        {
            RestoreDpiContext(prevDpiContext);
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

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
