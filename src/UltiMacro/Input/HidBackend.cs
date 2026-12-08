using System.IO.Ports;
using UltiMacro.Models;

namespace UltiMacro.Input;

/// <summary>
/// Drives a microcontroller that enumerates as a real USB keyboard and mouse (see firmware/pico).
/// Protocol, one text line per command over the board's data serial port:
///   P                      → "ULTIMACRO 1"
///   K mod k1 k2 k3 k4 k5 k6 → "OK"   (hex; full keyboard report state)
///   M buttons dx dy wheel   → "OK"   (decimal; relative mouse report)
/// </summary>
public sealed class HidBackend : IInputBackend, IDisposable
{
    private readonly object _lock = new();
    private SerialPort? _port;
    private byte _buttons, _mods;
    private readonly List<byte> _keys = new();

    public string Name => "Hardware HID";
    public bool IsConnected => _port?.IsOpen == true;
    public string? PortName => _port?.PortName;

    /// <summary>Probes every serial port for the UltiMacro firmware.</summary>
    public bool Connect()
    {
        lock (_lock)
        {
            Close();
            foreach (string name in SerialPort.GetPortNames())
            {
                var port = new SerialPort(name, 115200) { ReadTimeout = 400, WriteTimeout = 400, DtrEnable = true, NewLine = "\n" };
                try
                {
                    port.Open();
                    port.DiscardInBuffer();
                    port.WriteLine("P");
                    if (port.ReadLine().Trim().StartsWith("ULTIMACRO", StringComparison.Ordinal))
                    {
                        _port = port;
                        return true;
                    }
                }
                catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException) { }
                port.Dispose();
            }
            return false;
        }
    }

    public void MoveTo(int x, int y)
    {
        // The board only sends relative motion, and Windows applies pointer acceleration to it,
        // so steer towards the target and re-read the real cursor position until it lands.
        for (int i = 0; i < 300; i++)
        {
            Native.GetCursorPos(out var p);
            int dx = x - p.X, dy = y - p.Y;
            if (dx == 0 && dy == 0) return;
            Send($"M {_buttons} {Math.Clamp(dx, -127, 127)} {Math.Clamp(dy, -127, 127)} 0");
            Thread.Sleep(2);
        }
    }

    public void MouseDown(MouseBtn b) { _buttons |= Bit(b); Send($"M {_buttons} 0 0 0"); }
    public void MouseUp(MouseBtn b) { _buttons &= (byte)~Bit(b); Send($"M {_buttons} 0 0 0"); }
    public void Scroll(int clicks) => Send($"M {_buttons} 0 0 {Math.Clamp(clicks, -127, 127)}");

    public void KeyDown(int vk) => SetKey(vk, true);
    public void KeyUp(int vk) => SetKey(vk, false);

    public void TypeText(string text)
    {
        foreach (char c in text)
        {
            if (c == '\r') continue;
            if (c == '\n') { Tap(KeyMap.VkEnter, 0); continue; }
            // A real keyboard can only send keys, so find the key + modifiers that produce this
            // character in the active layout. Characters the layout cannot type are skipped.
            short scan = Native.VkKeyScan(c);
            if (scan == -1) continue;
            Tap(scan & 0xFF, scan >> 8);
        }
    }

    public void ReleaseAll()
    {
        if (!IsConnected) return;
        _keys.Clear(); _mods = 0; _buttons = 0;
        SendKeyboard();
        Send("M 0 0 0 0");
    }

    public void Dispose() { lock (_lock) Close(); }

    private void Tap(int vk, int shiftState)
    {
        var mods = new List<int>();
        if ((shiftState & 1) != 0) mods.Add(KeyMap.VkShift);
        if ((shiftState & 2) != 0) mods.Add(KeyMap.VkCtrl);
        if ((shiftState & 4) != 0) mods.Add(KeyMap.VkAlt);
        foreach (int m in mods) KeyDown(m);
        KeyDown(vk);
        KeyUp(vk);
        foreach (int m in mods) KeyUp(m);
    }

    private void SetKey(int vk, bool down)
    {
        byte usage = KeyMap.ToHidUsage(vk);
        if (usage == 0) return;
        if (usage >= 0xE0)
        {
            byte bit = (byte)(1 << (usage - 0xE0));
            _mods = down ? (byte)(_mods | bit) : (byte)(_mods & ~bit);
        }
        else if (down) { if (!_keys.Contains(usage) && _keys.Count < 6) _keys.Add(usage); }
        else _keys.Remove(usage);
        SendKeyboard();
    }

    private void SendKeyboard()
    {
        var k = _keys.Concat(Enumerable.Repeat((byte)0, 6)).Take(6).Select(b => b.ToString("X2"));
        Send($"K {_mods:X2} {string.Join(' ', k)}");
    }

    private void Send(string command)
    {
        lock (_lock)
        {
            if (_port is not { IsOpen: true }) throw new InvalidOperationException("HID board is not connected.");
            try
            {
                _port.WriteLine(command);
                string reply = _port.ReadLine().Trim();
                if (reply != "OK") throw new InvalidOperationException($"HID board rejected '{command}': {reply}");
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                Close();
                throw new InvalidOperationException("HID board disconnected.", e);
            }
        }
    }

    private void Close()
    {
        try { _port?.Dispose(); } catch (IOException) { }
        _port = null;
    }

    private static byte Bit(MouseBtn b) => b switch { MouseBtn.Left => 1, MouseBtn.Right => 2, _ => 4 };
}
