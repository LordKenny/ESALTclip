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
    private CancellationTokenSource? _downloadCancellation;
    private PreparedUpdate? _preparedUpdate;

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
        if (_updateChecking || _updatesClosed || _shutdownInProgress || _closeRequested || _downloadCancellation is not null || _preparedUpdate is not null) return;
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
            DownloadUpdateButton.Visibility = release is not null && PortableUpdateInstaller.IsPackaged ? Visibility.Visible : Visibility.Collapsed;
            UpdateHomeText.Text = release is null ? "" : "Version " + release.Version;
            UpdateNotes.Text = release?.Notes ?? "";
            UpdateStatus.Text = release is null
                ? "Aucune mise à jour stable disponible."
                : "Version " + release.Version + " disponible. " + (PortableUpdateInstaller.IsPackaged ? "Téléchargement et installation à ton initiative." : "Utilise une version portable distribuée pour installer depuis ESALT.");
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

    private bool UpdateCaptureIdle =>
        !_recording && !_busy && !_savingClip && !_replayBusy && !_replayExpected &&
        !_replay.IsRunning && !_audioTesting && !_shutdownInProgress && !_closeRequested &&
        !(_audioStudioView?.BlocksSoftwareUpdate ?? false);

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null || _updateChecking || _downloadCancellation is not null ||
            _preparedUpdate is not null || !PortableUpdateInstaller.IsPackaged) return;
        if (!UpdateCaptureIdle)
        {
            UpdateStatus.Text = "Désactive le replay, termine les opérations de capture et ferme le clip dans l’éditeur avant le téléchargement.";
            return;
        }
        var release = _availableUpdate;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_updateLifetime.Token);
        cancellation.CancelAfter(TimeSpan.FromMinutes(15));
        _downloadCancellation = cancellation;
        DownloadUpdateButton.IsEnabled = false;
        CheckUpdateButton.IsEnabled = false;
        CancelUpdateButton.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateStatus.Text = "Téléchargement et vérification…";
        try
        {
            var progress = new Progress<double>(p =>
            {
                if (!_updatesClosed && _downloadCancellation == cancellation)
                    UpdateProgress.Value = Math.Clamp(p, 0, 100);
            });
            _preparedUpdate = await Task.Run(() =>
                PortableUpdateInstaller.PrepareAsync(release, progress, cancellation.Token), cancellation.Token);
            if (_updatesClosed) return;
            UpdateProgress.Value = 100;
            DownloadUpdateButton.Visibility = Visibility.Collapsed;
            InstallUpdateButton.Visibility = Visibility.Visible;
            UpdateStatus.Text = "Version " + release.Version + " vérifiée et prête. Clique sur Installer et redémarrer lorsque tu le souhaites.";
        }
        catch (OperationCanceledException)
        {
            if (!_updatesClosed) UpdateStatus.Text = "Téléchargement annulé ou délai dépassé. La version actuelle est intacte.";
        }
        catch (Exception ex)
        {
            if (!_updatesClosed) UpdateStatus.Text = "Échec de préparation : " + ex.Message;
            Debug.WriteLine(ex);
        }
        finally
        {
            _downloadCancellation = null;
            if (!_updatesClosed)
            {
                DownloadUpdateButton.IsEnabled = true;
                CheckUpdateButton.IsEnabled = _preparedUpdate is null;
                CancelUpdateButton.Visibility = Visibility.Collapsed;
                if (_preparedUpdate is null) UpdateProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void CancelUpdate_Click(object sender, RoutedEventArgs e) => _downloadCancellation?.Cancel();

    private void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_preparedUpdate is null || _downloadCancellation is not null) return;
        if (!UpdateCaptureIdle)
        {
            UpdateStatus.Text = "Installation bloquée : désactive le replay, termine les captures et ferme le clip dans l’éditeur.";
            return;
        }
        if (!PortableUpdateInstaller.ValidatePrepared(_preparedUpdate))
        {
            _preparedUpdate = null;
            InstallUpdateButton.Visibility = Visibility.Collapsed;
            DownloadUpdateButton.Visibility = Visibility.Visible;
            CheckUpdateButton.IsEnabled = true;
            UpdateProgress.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = "Le paquet préparé est introuvable ou invalide. Télécharge-le à nouveau.";
            return;
        }
        InstallUpdateButton.IsEnabled = false;
        ((App)Application.Current).PendingUpdateLaunch = _preparedUpdate.Executable;
        // The existing asynchronous shutdown releases all capture resources.
        Close();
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
