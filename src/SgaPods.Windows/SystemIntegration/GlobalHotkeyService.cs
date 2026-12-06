using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace SgaPods.Windows.SystemIntegration;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int HotkeyIdConnect = 1;
    private const int HotkeyIdPopup = 2;
    private const uint VkA = 0x41;
    private const uint VkP = 0x50;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _hwndSource;
    private string _connectShortcut = "Ctrl+Alt+A";
    private string _popupShortcut = "Ctrl+Alt+P";
    private bool _disposed;

    public bool IsEnabled { get; private set; }
    public bool ConnectHotkeyRegistered { get; private set; }
    public bool PopupHotkeyRegistered { get; private set; }

    public event EventHandler? ToggleConnectRequested;
    public event EventHandler? TogglePopupRequested;

    public void SetEnabled(bool enabled) => Configure(enabled, _connectShortcut, _popupShortcut);

    public void Configure(bool enabled, string connectShortcut, string popupShortcut)
    {
        if (_disposed)
        {
            return;
        }

        IsEnabled = enabled;
        _connectShortcut = string.IsNullOrWhiteSpace(connectShortcut) ? "Ctrl+Alt+A" : connectShortcut.Trim();
        _popupShortcut = string.IsNullOrWhiteSpace(popupShortcut) ? "Ctrl+Alt+P" : popupShortcut.Trim();

        UnregisterAll();

        if (!enabled)
        {
            return;
        }

        EnsureWindowHandle();
        if (_hwndSource is null)
        {
            return;
        }

        if (!TryParseHotkey(_connectShortcut, out uint connMods, out uint connVk))
        {
            connMods = ModControl | ModAlt;
            connVk = VkA;
        }

        if (!TryParseHotkey(_popupShortcut, out uint popMods, out uint popVk))
        {
            popMods = ModControl | ModAlt;
            popVk = VkP;
        }

        IntPtr handle = _hwndSource.Handle;
        ConnectHotkeyRegistered = RegisterHotKey(handle, HotkeyIdConnect, connMods | ModNoRepeat, connVk);
        PopupHotkeyRegistered = RegisterHotKey(handle, HotkeyIdPopup, popMods | ModNoRepeat, popVk);
    }

    public static bool TryParseHotkey(string? text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        foreach (string part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModControl;
                continue;
            }

            if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModAlt;
                continue;
            }

            if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModShift;
                continue;
            }

            if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModWin;
                continue;
            }

            if (vk != 0 || !TryParseVirtualKey(part, out uint parsedVk))
            {
                return false;
            }

            vk = parsedVk;
        }

        return modifiers != 0 && vk != 0;
    }

    private static bool TryParseVirtualKey(string token, out uint vk)
    {
        vk = 0;
        string upper = token.Trim().ToUpperInvariant();

        if (upper.Length == 1)
        {
            char c = upper[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = c;
                return true;
            }
            return false;
        }

        if (upper.StartsWith('F') &&
            int.TryParse(upper[1..], out int fn) &&
            fn is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + (fn - 1));
            return true;
        }

        return false;
    }

    private void EnsureWindowHandle()
    {
        if (_hwndSource is not null)
        {
            return;
        }

        var parameters = new HwndSourceParameters("SgaPodsHotkeyHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    private void UnregisterAll()
    {
        if (_hwndSource is not null)
        {
            if (ConnectHotkeyRegistered)
            {
                UnregisterHotKey(_hwndSource.Handle, HotkeyIdConnect);
                ConnectHotkeyRegistered = false;
            }
            if (PopupHotkeyRegistered)
            {
                UnregisterHotKey(_hwndSource.Handle, HotkeyIdPopup);
                PopupHotkeyRegistered = false;
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotKey)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyIdConnect)
            {
                ToggleConnectRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
            else if (id == HotkeyIdPopup)
            {
                TogglePopupRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        UnregisterAll();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
