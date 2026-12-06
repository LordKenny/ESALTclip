using System.Windows;
using System.Diagnostics;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace ClipForge;

public partial class MainWindow
{
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _trayMenu;
    private Drawing.Icon? _trayIcon;
    private WindowState _stateBeforeTray = WindowState.Normal;

    private bool EnsureTray()
    {
        if (_tray is not null) return true;
        try
        {
            _trayIcon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ??
                (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
            _trayMenu = new Forms.ContextMenuStrip();
            _trayMenu.Items.Add("Ouvrir ESALT Clip", null, (_, _) =>
                Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add("Quitter ESALT Clip", null, (_, _) =>
                Dispatcher.BeginInvoke(new Action(Close)));
            _tray = new Forms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = "ESALT Clip",
                ContextMenuStrip = _trayMenu,
                Visible = false
            };
            _tray.MouseClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                    Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            };
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            DisposeTray();
            return false;
        }
    }

    private void HideToTray()
    {
        if (_shutdownInProgress || _closeRequested) return;
        // Never hide the main window if the recovery icon could not be created.
        if (!EnsureTray()) { WindowState = WindowState.Minimized; return; }
        _stateBeforeTray = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        try
        {
            _tray!.Visible = true;
            _audioStudioView?.DeactivatePage();
            Hide();
            RefreshUpdateNotice();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (ClipsPage.Visibility == Visibility.Visible) _audioStudioView?.ActivatePage();
            if (_tray is not null) _tray.Visible = false;
            Show();
            WindowState = WindowState.Minimized;
        }
    }

    private void RestoreFromTray()
    {
        if (_shutdownInProgress || _closeRequested) return;
        Show();
        WindowState = _stateBeforeTray;
        if (ClipsPage.Visibility == Visibility.Visible) _audioStudioView?.ActivatePage();
        Activate();
        if (_tray is not null) _tray.Visible = false;
        RefreshUpdateNotice();
    }

    private void DisposeTray()
    {
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        _trayMenu?.Dispose(); _trayMenu = null;
        _trayIcon?.Dispose(); _trayIcon = null;
    }
}
