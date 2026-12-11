using System.Windows;
using System.Windows.Input;

namespace ClipForge;

public partial class MainWindow
{
    // Convenience gate only, not a security boundary: source is public.
    // Never persist the code or unlock state in settings.
    private bool _developerUnlocked;

    private void UnlockDeveloper_Click(object sender, RoutedEventArgs e) => UnlockDeveloper();

    private void DeveloperCodeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        UnlockDeveloper();
    }

    private void UnlockDeveloper()
    {
        if (_shutdownInProgress || _closeRequested) return;
        bool valid = string.Equals(DeveloperCodeBox.Password, "5269", StringComparison.Ordinal);
        DeveloperCodeBox.Clear();
        if (!valid)
        {
            DeveloperAccessStatus.Text = "Code incorrect.";
            return;
        }
        _developerUnlocked = true;
        DeveloperAccessStatus.Text = "";
        DeveloperAccessCard.Visibility = Visibility.Collapsed;
        DeveloperTab.IsEnabled = true;
        DeveloperTab.Visibility = Visibility.Visible;
        SettingsTabs.SelectedItem = DeveloperTab;
    }

    private void LockDeveloper_Click(object sender, RoutedEventArgs e)
    {
        _developerUnlocked = false;
        _benchmarkCancellation?.Cancel();
        if (_developerPreviewActive) CloseClipOverlay();
        SettingsTabs.SelectedItem = DiagnosticsTab;
        DeveloperTab.IsEnabled = false;
        DeveloperTab.Visibility = Visibility.Collapsed;
        DeveloperAccessCard.Visibility = Visibility.Visible;
        DeveloperCodeBox.Clear();
        DeveloperAccessStatus.Text = "Accès verrouillé.";
    }

    private void ShowDeveloperOverlay_Click(object sender, RoutedEventArgs e)
    {
        if (!_developerUnlocked || _shutdownInProgress || _closeRequested) return;
        ShowClipOverlayCore(GetOverlayScreen(), SelectedOverlayCorner, 15,
            ClipOverlayAnimationsCheckBox.IsChecked == true, preview: true, capturablePreview: true);
    }

    private void HideDeveloperOverlay_Click(object sender, RoutedEventArgs e)
    {
        if (_developerUnlocked && _developerPreviewActive) CloseClipOverlay();
    }
}
