using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using ClipForge.Helpers;
using Forms = System.Windows.Forms;

namespace ClipForge;

public partial class MainWindow
{
    private ClipSavedOverlay? _clipSavedOverlay;

    private void ApplyOverlaySettings()
    {
        ClipOverlayEnabledCheckBox.IsChecked = _settings.OverlayEnabled;
        ClipOverlayAnimationsCheckBox.IsChecked = _settings.OverlayAnimations;
        ClipOverlayDurationSlider.Value = _settings.OverlaySeconds;
        foreach (ComboBoxItem item in ClipOverlayCornerComboBox.Items)
            if (Equals(item.Tag, _settings.OverlayCorner)) ClipOverlayCornerComboBox.SelectedItem = item;
    }

    private string SelectedOverlayCorner =>
        (ClipOverlayCornerComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "top-right";

    private void ReadOverlaySettings()
    {
        _settings.OverlayEnabled = ClipOverlayEnabledCheckBox.IsChecked == true;
        _settings.OverlayAnimations = ClipOverlayAnimationsCheckBox.IsChecked == true;
        _settings.OverlayCorner = SelectedOverlayCorner;
        _settings.OverlaySeconds = Math.Clamp((int)ClipOverlayDurationSlider.Value, 1, 8);
        if (!_settings.OverlayEnabled) CloseClipOverlay();
    }

    private void SaveClipOverlay_Click(object sender, RoutedEventArgs e)
    {
        if (_shutdownInProgress || _closeRequested) return;
        try
        {
            ReadOverlaySettings();
            Configuration.SettingsService.Save(_settings);
            ClipOverlayStatus.Text = "Overlay enregistré. Replay et tampon conservés.";
        }
        catch (Exception ex) { ClipOverlayStatus.Text = ex.Message; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private static Forms.Screen? GetOverlayScreen()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            return hwnd != IntPtr.Zero ? Forms.Screen.FromHandle(hwnd) : Forms.Screen.PrimaryScreen;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return null; }
    }

    private void PreviewClipOverlay_Click(object sender, RoutedEventArgs e) =>
        ShowClipOverlayCore(GetOverlayScreen(), SelectedOverlayCorner,
            (int)ClipOverlayDurationSlider.Value, ClipOverlayAnimationsCheckBox.IsChecked == true, preview: true);

    private void ShowClipOverlay(Forms.Screen? screen) =>
        ShowClipOverlayCore(screen, _settings.OverlayCorner, _settings.OverlaySeconds, _settings.OverlayAnimations, preview: false);

    private void ShowClipOverlayCore(Forms.Screen? screen, string corner, int seconds, bool animate, bool preview)
    {
        if (_shutdownInProgress || _closeRequested) return;
        try
        {
            CloseClipOverlay();
            var overlay = new ClipSavedOverlay(screen, corner, seconds, animate, preview);
            _clipSavedOverlay = overlay;
            overlay.Closed += (_, _) => { if (ReferenceEquals(_clipSavedOverlay, overlay)) _clipSavedOverlay = null; };
            overlay.ShowNotification();
        }
        catch (Exception ex)
        {
            // Notification failures must never turn a saved replay into an error.
            Debug.WriteLine(ex);
            CloseClipOverlay();
            if (preview) ClipOverlayStatus.Text = "Overlay indisponible : " + ex.Message;
        }
    }

    private void CloseClipOverlay()
    {
        var overlay = _clipSavedOverlay;
        _clipSavedOverlay = null;
        if (overlay is not null)
        {
            try { overlay.Close(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }
}
