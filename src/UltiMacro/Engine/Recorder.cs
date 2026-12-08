using System.Diagnostics;
using System.Runtime.InteropServices;
using UltiMacro.Input;
using UltiMacro.Models;
using static UltiMacro.Input.Native;

namespace UltiMacro.Engine;

/// <summary>
/// Records mouse movement, clicks, drags, scrolls and key presses system-wide into steps, with waits between them.
/// Must be started from the UI thread: low-level hooks are delivered through its message loop.
/// </summary>
public sealed class Recorder
{
    private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const int WM_MOUSEMOVE = 0x200, WM_MOUSEWHEEL = 0x20A;
    private const int PathSampleMs = 8;    // ~125 samples per second
    private const int MinPathExtent = 4;   // smaller movements are hand tremor, not a path

    private readonly HookProc _keyProc, _mouseProc; // fields keep the delegates alive while hooked
    private IntPtr _keyHook, _mouseHook;
    private readonly List<Step> _steps = new();
    private readonly HashSet<int> _mods = new();
    private readonly Stopwatch _clock = new();
    private long _last;
    private int[] _ignore = Array.Empty<int>();

    // Movement since the last recorded step; times are relative to _pathStart.
    private readonly List<(int T, int X, int Y)> _path = new();
    private long _pathStart;
    private ClickStep? _pendingDown;

    private bool _movement = true, _mergeTyping;
    private int _offsetX, _offsetY;

    public bool IsRecording => _keyHook != IntPtr.Zero;

    public Recorder()
    {
        _keyProc = OnKey;
        _mouseProc = OnMouse;
    }

    /// <param name="ignoreCombo">A hotkey (the stop hotkey) that should not be recorded.</param>
    /// <param name="movement">Record the path the mouse takes, not just where it clicks.</param>
    /// <param name="mergeTyping">Turn runs of typed letters, digits and spaces into "Type text" steps.</param>
    /// <param name="origin">Subtracted from every position, to record relative to a window.</param>
    public void Start(string? ignoreCombo, bool movement = true, bool mergeTyping = false, (int X, int Y) origin = default)
    {
        if (IsRecording) return;
        _ignore = KeyMap.TryParse(ignoreCombo, out var vks) ? vks : Array.Empty<int>();
        _movement = movement;
        _mergeTyping = mergeTyping;
        (_offsetX, _offsetY) = origin;
        Reset();
        _clock.Restart();
        IntPtr module = GetModuleHandle(null);
        _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, module, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
    }

    public List<Step> Stop()
    {
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyHook = _mouseHook = IntPtr.Zero;
        var steps = Steps();
        // Whatever the hand did after the last real action (reaching for the stop button) is not part of the macro.
        while (steps.Count > 0 && steps[^1] is PathStep or WaitStep) steps.RemoveAt(steps.Count - 1);
        return _mergeTyping ? MergeTyping(steps) : steps;
    }

    /// <summary>Replaces runs of two or more plain character presses with one text step.</summary>
    internal static List<Step> MergeTyping(List<Step> steps)
    {
        var result = new List<Step>();
        for (int i = 0; i < steps.Count;)
        {
            var text = new System.Text.StringBuilder();
            int end = i;
            for (int j = i; j < steps.Count; j++)
            {
                if (steps[j] is KeyStep { Count: 1 } key && Typed(key.Keys) is { } ch) { text.Append(ch); end = j + 1; }
                else if (text.Length == 0 || steps[j] is not WaitStep { Ms: < 1000 }) break; // short pauses between keys are dropped
            }
            if (text.Length >= 2) { result.Add(new TextStep { Text = text.ToString() }); i = end; }
            else result.Add(steps[i++]);
        }
        return result;
    }

    private static char? Typed(string keys)
    {
        if (keys == "Space") return ' ';
        if (keys.Length == 1 && char.IsAsciiLetterOrDigit(keys[0])) return char.ToLowerInvariant(keys[0]);
        if (keys.Length == 7 && keys.StartsWith("Shift+") && char.IsAsciiLetter(keys[6])) return keys[6];
        return null;
    }

    private void Reset()
    {
        _steps.Clear(); _mods.Clear(); _path.Clear();
        _pendingDown = null;
        _last = 0;
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = (int)Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam).vkCode;
            int msg = (int)wParam;
            if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
            {
                if (KeyMap.IsModifier(vk)) _mods.Add(KeyMap.Normalize(vk));
                else if (!IsOwnWindow(GetForegroundWindow()) && !IsIgnored(vk))
                    OnKeyPress(KeyMap.Format(_mods, vk), _clock.ElapsedMilliseconds);
            }
            else if (msg is WM_KEYUP or WM_SYSKEYUP && KeyMap.IsModifier(vk)) _mods.Remove(KeyMap.Normalize(vk));
        }
        return CallNextHookEx(_keyHook, code, wParam, lParam);
    }

    private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            long now = _clock.ElapsedMilliseconds;
            var screenPoint = info.pt; // window lookups below need the untranslated position
            info.pt.X -= _offsetX;
            info.pt.Y -= _offsetY;
            if (msg == WM_MOUSEMOVE) { if (_movement) OnMove(info.pt.X, info.pt.Y, now); }
            else if (!IsOwnWindow(WindowFromPoint(screenPoint)))
            {
                if (msg == WM_MOUSEWHEEL) OnWheel((short)(info.mouseData >> 16) / 120, now);
                else if (msg is >= 0x201 and <= 0x208)
                {
                    // 0x201-0x208: left, right, middle × down, up, double-click.
                    var button = (MouseBtn)((msg - 0x201) / 3);
                    int kind = (msg - 0x201) % 3;
                    if (kind == 0) OnButtonDown(button, info.pt.X, info.pt.Y, now);
                    else if (kind == 1) OnButtonUp(button, info.pt.X, info.pt.Y, now);
                }
            }
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    // The handlers below take explicit positions and times so they can be driven without real hooks.

    internal void OnMove(int x, int y, long now)
    {
        if (_path.Count == 0) { _pathStart = now; _path.Add((0, x, y)); }
        else if (now - _pathStart - _path[^1].T >= PathSampleMs) _path.Add(((int)(now - _pathStart), x, y));
    }

    internal void OnButtonDown(MouseBtn button, int x, int y, long now)
    {
        FlushPath();
        Add(_pendingDown = new ClickStep { Button = button, Action = ClickAction.Down, X = x, Y = y }, now);
    }

    internal void OnButtonUp(MouseBtn button, int x, int y, long now)
    {
        // Press and release in one place is a click; anything else is a drag and keeps its movement.
        if (_pendingDown is { } down && down.Button == button && ReferenceEquals(_steps[^1], down) && PathExtent() < MinPathExtent
            && Math.Abs(x - down.X) < MinPathExtent && Math.Abs(y - down.Y) < MinPathExtent)
        {
            down.Action = ClickAction.Click;
            _path.Clear();
            _last = now;
        }
        else
        {
            FlushPath();
            Add(new ClickStep { Button = button, Action = ClickAction.Up, X = x, Y = y }, now);
        }
        _pendingDown = null;
    }

    internal void OnWheel(int clicks, long now)
    {
        FlushPath();
        Add(new ScrollStep { Clicks = clicks }, now);
    }

    internal void OnKeyPress(string combo, long now)
    {
        FlushPath();
        Add(new KeyStep { Keys = combo }, now);
    }

    internal List<Step> Steps()
    {
        FlushPath();
        return _steps.ToList();
    }

    /// <summary>Turns the movement gathered so far into a path step.</summary>
    private void FlushPath()
    {
        if (_path.Count >= 2 && PathExtent() >= MinPathExtent)
        {
            AddWait(_pathStart);
            _steps.Add(new PathStep { Points = PathStep.Format(_path) });
            _last = _pathStart + _path[^1].T;
        }
        _path.Clear();
    }

    private int PathExtent() =>
        _path.Count == 0 ? 0 : _path.Max(p => Math.Max(Math.Abs(p.X - _path[0].X), Math.Abs(p.Y - _path[0].Y)));

    private void Add(Step step, long now)
    {
        AddWait(now);
        _last = now;
        _steps.Add(step);
    }

    private void AddWait(long until)
    {
        if (_steps.Count > 0 && until - _last >= 30) _steps.Add(new WaitStep { Ms = (int)(until - _last) });
    }

    private bool IsIgnored(int vk) =>
        _ignore.Length > 0 && _ignore.ToHashSet().SetEquals(_mods.Append(KeyMap.Normalize(vk)));

    private static bool IsOwnWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == Environment.ProcessId;
    }
}
