using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MuteSnip.SystemIntegration;

public sealed class GlobalHotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    public const uint VK_SNAPSHOT = 0x2C; // PrintScreen
    private const uint VK_S = 0x53;       // S

    private const int PrintScreenId = 1;
    private const int CustomHotkeyId = 2;

    private readonly HwndSource _hwndSource;
    private readonly List<int> _registeredIds = [];
    private readonly List<string> _activeLabels = [];

    public event Action? CaptureRequested;

    public bool IsPrintScreenRegistered { get; private set; }
    public bool IsCustomHotkeyRegistered { get; private set; }

    public GlobalHotkeyManager()
    {
        var parameters = new HwndSourceParameters("MuteSnipHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public void RegisterDefaultHotkeys()
    {
        RegisterConfiguredHotkeys(enablePrintScreen: true, customHotkey: "Ctrl+Shift+S");
    }

    public void RegisterConfiguredHotkeys(bool enablePrintScreen, string? customHotkey)
    {
        UnregisterAll();

        if (enablePrintScreen && RegisterHotKey(_hwndSource.Handle, PrintScreenId, MOD_NOREPEAT, VK_SNAPSHOT))
        {
            _registeredIds.Add(PrintScreenId);
            _activeLabels.Add("PrintScreen");
            IsPrintScreenRegistered = true;
        }

        if (!TryParseHotkey(customHotkey, out uint mods, out uint vk, out string label))
        {
            mods = MOD_CONTROL | MOD_SHIFT;
            vk = VK_S;
            label = "Ctrl+Shift+S";
        }

        // Avoid registering PrintScreen twice if user set CaptureHotkey to PrintScreen
        bool isDuplicatePrintScreen = enablePrintScreen && mods == 0 && vk == VK_SNAPSHOT;
        if (!isDuplicatePrintScreen && RegisterHotKey(_hwndSource.Handle, CustomHotkeyId, mods | MOD_NOREPEAT, vk))
        {
            _registeredIds.Add(CustomHotkeyId);
            _activeLabels.Add(label);
            IsCustomHotkeyRegistered = true;
        }
    }

    public static bool TryParseHotkey(string? spec, out uint modifiers, out uint virtualKey, out string normalizedLabel)
    {
        modifiers = 0;
        virtualKey = 0;
        normalizedLabel = string.Empty;

        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        string[] tokens = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        string? keyLabel = null;
        foreach (string rawToken in tokens)
        {
            string upper = rawToken.ToUpperInvariant();
            switch (upper)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= MOD_CONTROL;
                    continue;
                case "ALT":
                    modifiers |= MOD_ALT;
                    continue;
                case "SHIFT":
                    modifiers |= MOD_SHIFT;
                    continue;
                case "WIN":
                case "WINDOWS":
                    modifiers |= MOD_WIN;
                    continue;
            }

            if (virtualKey != 0)
            {
                // More than one primary key is invalid
                return false;
            }

            if (!TryParseVirtualKey(upper, out virtualKey, out keyLabel))
            {
                return false;
            }
        }

        if (virtualKey == 0 || keyLabel is null)
        {
            return false;
        }

        var labelParts = new List<string>(4);
        if ((modifiers & MOD_CONTROL) != 0) labelParts.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) labelParts.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) labelParts.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) labelParts.Add("Win");
        labelParts.Add(keyLabel);

        normalizedLabel = string.Join("+", labelParts);
        return true;
    }

    private static bool TryParseVirtualKey(string upperToken, out uint vk, out string label)
    {
        vk = 0;
        label = string.Empty;

        if (upperToken.Length == 1)
        {
            char c = upperToken[0];
            if (c is >= 'A' and <= 'Z' || c is >= '0' and <= '9')
            {
                vk = c;
                label = upperToken;
                return true;
            }
        }

        if (upperToken.StartsWith('F') && upperToken.Length is 2 or 3
            && int.TryParse(upperToken[1..], out int fNum) && fNum is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + (fNum - 1));
            label = $"F{fNum}";
            return true;
        }

        switch (upperToken)
        {
            case "PRINTSCREEN":
            case "PRTSC":
            case "SNAPSHOT":
                vk = VK_SNAPSHOT;
                label = "PrintScreen";
                return true;
            case "INSERT":
            case "INS":
                vk = 0x2D;
                label = "Insert";
                return true;
            case "DELETE":
            case "DEL":
                vk = 0x2E;
                label = "Delete";
                return true;
            case "HOME":
                vk = 0x24;
                label = "Home";
                return true;
            case "END":
                vk = 0x23;
                label = "End";
                return true;
            case "SPACE":
                vk = 0x20;
                label = "Space";
                return true;
            default:
                return false;
        }
    }

    public string GetActiveHotkeysLabel()
    {
        return _activeLabels.Count > 0 ? string.Join(" / ", _activeLabels) : "tray menu";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id is PrintScreenId or CustomHotkeyId)
            {
                CaptureRequested?.Invoke();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void UnregisterAll()
    {
        foreach (int id in _registeredIds)
        {
            UnregisterHotKey(_hwndSource.Handle, id);
        }

        _registeredIds.Clear();
        _activeLabels.Clear();
        IsPrintScreenRegistered = false;
        IsCustomHotkeyRegistered = false;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
