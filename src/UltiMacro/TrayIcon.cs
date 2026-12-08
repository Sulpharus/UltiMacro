using System.Drawing;
using Forms = System.Windows.Forms;

namespace UltiMacro;

/// <summary>Notification-area icon, so the app stays reachable while its window is hidden.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _image;

    public TrayIcon(Action open, Action stop, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open UltiMacro", null, (_, _) => open());
        menu.Items.Add("Stop macro or recording", null, (_, _) => stop());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        // Pick the image in the .ico that matches the tray's size at the current display scaling.
        using (var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/UltiMacro.ico")).Stream)
            _image = new Icon(stream, Forms.SystemInformation.SmallIconSize);

        _icon = new Forms.NotifyIcon { Icon = _image, Text = "UltiMacro", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    /// <summary>A Windows notification coming from the icon.</summary>
    public void Notify(string title, string text) => _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Dispose();
        _image.Dispose();
    }
}
