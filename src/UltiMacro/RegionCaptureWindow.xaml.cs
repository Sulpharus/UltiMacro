using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UltiMacro.Vision;

namespace UltiMacro;

/// <summary>Shows a frozen screenshot across all monitors and lets the user drag out a region.</summary>
public partial class RegionCaptureWindow : Window
{
    private readonly PixelBuffer _shot;
    private Point? _start;

    /// <summary>Selected region in screenshot pixels.</summary>
    public Int32Rect? Selection { get; private set; }

    public RegionCaptureWindow(PixelBuffer shot)
    {
        InitializeComponent();
        _shot = shot;
        Shot.Source = shot.ToBitmapSource();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }

    private void Overlay_Down(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(Overlay);
        Box.Visibility = Visibility.Visible;
        Overlay.CaptureMouse();
        Update(_start.Value);
    }

    private void Overlay_Move(object sender, MouseEventArgs e)
    {
        if (_start != null) Update(e.GetPosition(Overlay));
    }

    private void Overlay_Up(object sender, MouseButtonEventArgs e)
    {
        if (_start is not { } start) return;
        Overlay.ReleaseMouseCapture();
        var rect = new Rect(start, e.GetPosition(Overlay));
        // Window units → screenshot pixels.
        double sx = _shot.Width / Overlay.ActualWidth, sy = _shot.Height / Overlay.ActualHeight;
        int x = Math.Clamp((int)(rect.X * sx), 0, _shot.Width - 1), y = Math.Clamp((int)(rect.Y * sy), 0, _shot.Height - 1);
        int w = Math.Min((int)(rect.Width * sx), _shot.Width - x), h = Math.Min((int)(rect.Height * sy), _shot.Height - y);
        if (w < 3 || h < 3) { _start = null; Box.Visibility = Visibility.Collapsed; return; }
        Selection = new Int32Rect(x, y, w, h);
        DialogResult = true;
    }

    private void Update(Point current)
    {
        var rect = new Rect(_start!.Value, current);
        Canvas.SetLeft(Box, rect.X);
        Canvas.SetTop(Box, rect.Y);
        Box.Width = rect.Width;
        Box.Height = rect.Height;
    }
}
