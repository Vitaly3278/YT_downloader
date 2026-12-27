using System;
using System.Drawing;
using System.Windows.Forms;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.App.Services;

/// <summary>System tray icon with a minimal context menu and balloon notifications.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private bool _disposed;

    public TrayService()
    {
        Icon? icon = null;
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                icon = Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch
        {
            // fall through to the system icon
        }

        _icon = new NotifyIcon
        {
            Icon = icon ?? SystemIcons.Application,
            Text = "YouTube Downloader",
            Visible = true,
        };

        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Открыть YouTube Downloader");
        open.Click += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
        var exit = new ToolStripMenuItem("Выход");
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ShowRequested;
    public event EventHandler? ExitRequested;

    public void ShowBalloon(string title, string text)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Balloon notification failed: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
        catch
        {
            // ignore shutdown races
        }
    }
}

