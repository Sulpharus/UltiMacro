using System.Runtime.InteropServices;
using UltiMacro.Models;
using static UltiMacro.Input.Native;

namespace UltiMacro.Input;

/// <summary>Injects input with SendInput. Works for most apps; cannot reach elevated windows unless UltiMacro is elevated too.</summary>
public sealed class SoftwareBackend : IInputBackend
{
    private const uint MOVE = 0x1, ABSOLUTE = 0x8000, VIRTUALDESK = 0x4000, WHEEL = 0x800;
    private const uint KEYUP = 0x2, EXTENDED = 0x1, UNICODE = 0x4;

    private readonly HashSet<int> _keys = new();
    private readonly HashSet<MouseBtn> _buttons = new();

    public string Name => "Software";

    public void MoveTo(int x, int y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        int nx = (int)Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1));
        int ny = (int)Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1));
        Mouse(nx, ny, 0, MOVE | ABSOLUTE | VIRTUALDESK);
    }

    public void MouseDown(MouseBtn b)
    {
        _buttons.Add(b);
        Mouse(0, 0, 0, b switch { MouseBtn.Left => 0x2u, MouseBtn.Right => 0x8u, _ => 0x20u });
    }

    public void MouseUp(MouseBtn b)
    {
        _buttons.Remove(b);
        Mouse(0, 0, 0, b switch { MouseBtn.Left => 0x4u, MouseBtn.Right => 0x10u, _ => 0x40u });
    }

    public void Scroll(int clicks) => Mouse(0, 0, unchecked((uint)(clicks * 120)), WHEEL);

    public void KeyDown(int vk) { _keys.Add(vk); Key(vk, 0); }
    public void KeyUp(int vk) { _keys.Remove(vk); Key(vk, KEYUP); }

    public void TypeText(string text)
    {
        foreach (char c in text)
        {
            if (c == '\r') continue;
            if (c == '\n') { Key(KeyMap.VkEnter, 0); Key(KeyMap.VkEnter, KEYUP); continue; }
            Send(new INPUT { type = 1, U = { ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE } } });
            Send(new INPUT { type = 1, U = { ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE | KEYUP } } });
        }
    }

    public void ReleaseAll()
    {
        foreach (int vk in _keys.ToArray()) KeyUp(vk);
        foreach (var b in _buttons.ToArray()) MouseUp(b);
    }

    private static void Key(int vk, uint flags)
    {
        if (KeyMap.IsExtended(vk)) flags |= EXTENDED;
        ushort scan = (ushort)MapVirtualKey((uint)vk, 0);
        Send(new INPUT { type = 1, U = { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags } } });
    }

    private static void Mouse(int dx, int dy, uint data, uint flags) =>
        Send(new INPUT { type = 0, U = { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } });

    private static void Send(INPUT input) => SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
}
