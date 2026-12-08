using System.Runtime.InteropServices;
using static UltiMacro.Input.Native;

namespace UltiMacro.Vision;

public static class ScreenCapture
{
    /// <summary>Captures all monitors into one buffer.</summary>
    public static PixelBuffer CaptureVirtualScreen()
    {
        int x = GetSystemMetrics(SM_XVIRTUALSCREEN), y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int w = GetSystemMetrics(SM_CXVIRTUALSCREEN), h = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, // negative = top-down rows
            biPlanes = 1, biBitCount = 32,
        };
        IntPtr dib = CreateDIBSection(screen, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);
        try
        {
            if (dib == IntPtr.Zero) throw new InvalidOperationException("Screen capture failed.");
            IntPtr old = SelectObject(mem, dib);
            BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT
            var data = new byte[w * h * 4];
            Marshal.Copy(bits, data, 0, data.Length);
            SelectObject(mem, old);
            return new PixelBuffer(w, h, data) { OriginX = x, OriginY = y };
        }
        finally
        {
            if (dib != IntPtr.Zero) DeleteObject(dib);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
