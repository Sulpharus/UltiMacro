using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using UltiMacro.Input;

namespace UltiMacro;

/// <summary>
/// A small pill at the top of the screen saying that a macro is running or recording.
/// Clicks pass through it, it never takes focus, and it is hidden from screen captures so
/// it cannot get in the way of image matching.
/// </summary>
public sealed class IndicatorWindow : Window
{
    private const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center };
    private bool _hiddenFromCapture;

    public IndicatorWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        FontSize = 12.5;
        Foreground = (Brush)Application.Current.Resources["Text"];
        Content = new Border
        {
            Background = (Brush)Application.Current.Resources["Surface"],
            BorderBrush = (Brush)Application.Current.Resources["BorderStrong"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(13, 5, 14, 6),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _dot, _text } },
        };
        SizeChanged += (_, _) => Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2;
        Top = SystemParameters.WorkArea.Top + 8;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowLong(hwnd, GWL_EXSTYLE,
            Native.GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        _hiddenFromCapture = Native.SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
    }

    public void Show(string text, bool recording)
    {
        _text.Text = text;
        _dot.Fill = (Brush)Application.Current.Resources[recording ? "Danger" : "Accent"];
        Show();
        // On Windows versions that cannot hide a window from captures, showing it would break image matching.
        if (!_hiddenFromCapture) Hide();
    }
}
