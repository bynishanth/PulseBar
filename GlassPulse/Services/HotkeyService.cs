namespace GlassPulse.Services;

public sealed class HotkeyService : IDisposable
{
    public const int HotkeyLockId = 0xA101;
    public const int HotkeyVisibilityId = 0xA102;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    private IntPtr _hwnd;
    private bool _registeredLock;
    private bool _registeredVisibility;

    public void RegisterAll(IntPtr hwnd, string lockHotkey, string visibilityHotkey)
    {
        UnregisterAll();
        _hwnd = hwnd;

        if (TryParseHotkey(lockHotkey, out uint lockMods, out uint lockVk))
        {
            _registeredLock = Win32Interop.RegisterHotKey(hwnd, HotkeyLockId, lockMods | MOD_NOREPEAT, lockVk);
        }

        if (TryParseHotkey(visibilityHotkey, out uint visMods, out uint visVk))
        {
            _registeredVisibility = Win32Interop.RegisterHotKey(hwnd, HotkeyVisibilityId, visMods | MOD_NOREPEAT, visVk);
        }
    }

    public void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero) return;

        if (_registeredLock)
        {
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyLockId);
            _registeredLock = false;
        }

        if (_registeredVisibility)
        {
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyVisibilityId);
            _registeredVisibility = false;
        }
    }

    private static bool TryParseHotkey(string spec, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;

        if (string.IsNullOrWhiteSpace(spec)) return false;

        string[] parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_CONTROL;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_SHIFT;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_ALT;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_WIN;
            }
            else if (Enum.TryParse<Keys>(part, ignoreCase: true, out var key))
            {
                vk = (uint)key;
            }
        }

        return vk != 0;
    }

    public void Dispose() => UnregisterAll();
}
