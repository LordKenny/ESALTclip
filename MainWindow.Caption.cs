using System.Windows;
using System.Windows.Automation;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private void InitializeCaption()
    {
        var version = ReleaseUpdateService.CurrentVersion;
        Title = $"ESALT Clip {version} — Obsidian";
        CaptionVersion.Text = "v" + version;
        PageSubtitle.Text = $"ESALT Clip {version} · Ton espace de capture.";
        StateChanged += (_, _) => UpdateCaptionAction();
        UpdateCaptionAction();
    }

    private void UpdateCaptionAction()
    {
        string action = WindowState == WindowState.Maximized ? "Restaurer" : "Agrandir";
        CaptionMaximize.ToolTip = action;
        AutomationProperties.SetName(CaptionMaximize, action);
    }

    private void CaptionMinimize_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(this);

    private void CaptionMaximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    // The title-bar close button hides the UI, not the capture engine.
    private void CaptionClose_Click(object sender, RoutedEventArgs e) => HideToTray();
}
