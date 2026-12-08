using System.Windows;
using System.Windows.Interop;
using UltiMacro.Input;

namespace UltiMacro.Engine;

/// <summary>Global hotkeys via RegisterHotKey, delivered to the main window's message loop.</summary>
public sealed class HotkeyService
{
    private const int WM_HOTKEY = 0x312;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    private readonly Dictionary<int, Action> _handlers = new();
    private IntPtr _hwnd;
    private int _nextId = 1;

    public void Attach(Window window)
    {
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
    }

    /// <summary>Registers modifiers plus exactly one key. Returns false if the combo is invalid or already taken.</summary>
    public bool Register(string combo, Action handler)
    {
        if (!KeyMap.TryParse(combo, out int[] vks)) return false;
        uint mods = MOD_NOREPEAT;
        int key = 0;
        foreach (int vk in vks)
        {
            switch (vk)
            {
                case KeyMap.VkCtrl: mods |= MOD_CONTROL; break;
                case KeyMap.VkAlt: mods |= MOD_ALT; break;
                case KeyMap.VkShift: mods |= MOD_SHIFT; break;
                case KeyMap.VkWin: mods |= MOD_WIN; break;
                default:
                    if (key != 0) return false;
                    key = vk;
                    break;
            }
        }
        if (key == 0 || !Native.RegisterHotKey(_hwnd, _nextId, mods, (uint)key)) return false;
        _handlers[_nextId++] = handler;
        return true;
    }

    public void Clear()
    {
        foreach (int id in _handlers.Keys) Native.UnregisterHotKey(_hwnd, id);
        _handlers.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _handlers.TryGetValue((int)wParam, out var handler))
        {
            handler();
            handled = true;
        }
        return IntPtr.Zero;
    }
}
