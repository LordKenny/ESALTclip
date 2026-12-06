using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ClipForge.Configuration;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private readonly CancellationTokenSource _updateLifetime = new();
    private readonly DispatcherTimer _updateTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromHours(1)
    };
    private AvailableRelease? _availableUpdate;
    private bool _updateChecking;
    private bool _updatesClosed;

    private void InitializeUpdates()
    {
        UpdateCurrentVersion.Text = "Version " + ReleaseUpdateService.CurrentVersion;
        AutoUpdateCheckBox.IsChecked = _settings.AutoCheckUpdates;
        AutoUpdateCheckBox.Checked += UpdatePreferenceChanged;
        AutoUpdateCheckBox.Unchecked += UpdatePreferenceChanged;
        Loaded += UpdatesLoaded;
        Closed += (_, _) =>
        {
            _updatesClosed = true;
            _updateTimer.Stop();
            _updateLifetime.Cancel();
            // The in-flight request may still be unwinding; do not dispose its CTS here.
        };
        _updateTimer.Tick += async (_, _) =>
        {
            if (_settings.AutoCheckUpdates) await CheckForUpdatesAsync(false);
        };
    }

    private async void UpdatesLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= UpdatesLoaded;
        if (!_settings.AutoCheckUpdates) return;
        _updateTimer.Start();
        await CheckForUpdatesAsync(false);
    }

    private void UpdatePreferenceChanged(object sender, RoutedEventArgs e)
    {
        bool enabled = AutoUpdateCheckBox.IsChecked == true;
        bool previous = _settings.AutoCheckUpdates;
        if (enabled == previous) return;
        _settings.AutoCheckUpdates = enabled;
        try
        {
            // Save only the preference; do not call the capture-settings restart path.
            SettingsService.Save(_settings);
            if (enabled) _updateTimer.Start();
            else _updateTimer.Stop();
            UpdateStatus.Text = enabled ? "Recherche automatique activée." : "Recherche automatique désactivée.";
        }
        catch (Exception ex)
        {
            _settings.AutoCheckUpdates = previous;
            AutoUpdateCheckBox.IsChecked = previous;
            UpdateStatus.Text = "Préférence non enregistrée.";
            Debug.WriteLine(ex);
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(true);

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_updateChecking || _updatesClosed || _shutdownInProgress || _closeRequested) return;
        _updateChecking = true;
        CheckUpdateButton.IsEnabled = false;
        if (manual) UpdateStatus.Text = "Recherche en cours…";
        try
        {
            var release = await ReleaseUpdateService.CheckAsync(_updateLifetime.Token);
            if (_updatesClosed || (!manual && !_settings.AutoCheckUpdates)) return;
            _availableUpdate = release;
            UpdateHomeCard.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
            OpenUpdateButton.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
            UpdateHomeText.Text = release is null ? "" : "Version " + release.Version;
            UpdateNotes.Text = release?.Notes ?? "";
            UpdateStatus.Text = release is null
                ? "Aucune mise à jour stable disponible."
                : "Version " + release.Version + " disponible. Téléchargement et installation à ton initiative.";
        }
        catch (OperationCanceledException) when (_updatesClosed) { }
        catch (Exception ex)
        {
            if (!_updatesClosed && (manual || _settings.AutoCheckUpdates))
                UpdateStatus.Text = "Recherche indisponible. Réessaie plus tard.";
            Debug.WriteLine(ex);
        }
        finally
        {
            _updateChecking = false;
            if (!_updatesClosed) CheckUpdateButton.IsEnabled = true;
        }
    }

    private void ShowUpdates_Click(object sender, RoutedEventArgs e)
    {
        SettingsNav_Click(sender, e);
        SettingsTabs.SelectedItem = UpdatesTab;
    }

    private void OpenUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(_availableUpdate.Page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = "Impossible d’ouvrir GitHub.";
            Debug.WriteLine(ex);
        }
    }
}
