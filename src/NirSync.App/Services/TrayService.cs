using System.Drawing;
using System.Windows;
using System.Windows.Forms;

namespace NirSync.App.Services;

/// <summary>
/// Manages the Windows system tray icon so NirSync can run cleanly in the background
/// during movies and music sessions.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Window _window;
    private readonly Action _toggleEngine;
    private readonly Action _exitApp;

    public TrayService(Window window, Action toggleEngine, Action exitApp)
    {
        _window = window;
        _toggleEngine = toggleEngine;
        _exitApp = exitApp;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open NirSync", null, (_, _) => ShowWindow());
        menu.Items.Add("Start / Stop Sync", null, (_, _) => _toggleEngine());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => _exitApp());

        Icon trayIcon = SystemIcons.Application;
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && System.IO.File.Exists(exePath))
                trayIcon = Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application;
        }
        catch { }

        _notifyIcon = new NotifyIcon
        {
            Text = "NirSync — Dual Audio Sync",
            Icon = trayIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowWindow();
    }

    public void ShowBalloon(string title, string message)
    {
        _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.Info);
    }

    private void ShowWindow()
    {
        _window.Dispatcher.Invoke(() =>
        {
            _window.Show();
            if (_window.WindowState == WindowState.Minimized)
                _window.WindowState = WindowState.Normal;
            _window.Activate();
        });
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
