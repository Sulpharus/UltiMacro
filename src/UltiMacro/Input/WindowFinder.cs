using System.Text;
using static UltiMacro.Input.Native;

namespace UltiMacro.Input;

/// <summary>A top-level window: the screen position and size of its content area.</summary>
public readonly record struct WindowInfo(IntPtr Handle, int X, int Y, int Width, int Height, bool Focused);

public static class WindowFinder
{
    /// <summary>
    /// The first visible window of another program whose title contains <paramref name="title"/>
    /// (case-insensitive); the focused window wins when several match.
    /// </summary>
    public static WindowInfo? Find(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        IntPtr foreground = GetForegroundWindow(), found = IntPtr.Zero;
        var text = new StringBuilder(512);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == Environment.ProcessId) return true;
            text.Clear();
            GetWindowText(hwnd, text, text.Capacity);
            if (!text.ToString().Contains(title, StringComparison.OrdinalIgnoreCase)) return true;
            if (found == IntPtr.Zero || hwnd == foreground) found = hwnd;
            return hwnd != foreground; // stop early once the focused match is found
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) return null;

        var origin = new POINT();
        ClientToScreen(found, ref origin);
        GetClientRect(found, out RECT r);
        return new WindowInfo(found, origin.X, origin.Y, r.Right, r.Bottom, found == foreground);
    }

    /// <summary>Asks the window to close, as the X button does; the program may still ask to save.</summary>
    public static void Close(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
    }

    /// <summary>Restores the window if minimised and brings it to the front.</summary>
    public static void Focus(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
        // Windows only lets the foreground thread hand over focus, so borrow its input queue.
        uint me = GetCurrentThreadId(), front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        bool attached = front != 0 && front != me && AttachThreadInput(me, front, true);
        SetForegroundWindow(hwnd);
        if (attached) AttachThreadInput(me, front, false);
    }
}
