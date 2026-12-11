using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using ClipForge.Configuration;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipForge.Audio;
using ClipForge.Capture;
using ClipForge.Models;

namespace ClipForge;

public partial class MainWindow : Window
{
    private readonly Button[] _navigationButtons;
    private AudioStudioView? _audioStudioView;
    private Button? _currentPageNav;
    private static readonly Brush ReplayActiveBrush = CreateStatusBrush(121, 231, 190);
    private static readonly Brush ReplayTransitionBrush = CreateStatusBrush(250, 204, 117);
    private static readonly Brush ReplayIdleBrush = CreateStatusBrush(116, 127, 149);
    private static readonly Brush NavigationIdleBrush = CreateStatusBrush(156, 165, 184);
    private static readonly Brush NavigationActiveBrush = CreateStatusBrush(225, 216, 255);
    private static readonly Brush NavigationActiveBackground = CreateStatusBrush(52, 43, 80);

    private static Brush CreateStatusBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly AudioDeviceService _audioDeviceService = new();
    private readonly AudioCaptureService _audioCaptureService = new();
    private readonly VideoCaptureService _videoCaptureService = new();

    private string? _sessionDirectory;
    private bool _recording;
    private bool _busy;
    private CaptureSettings _settings = SettingsService.Load();

    public MainWindow()
    {
        InitializeComponent();
        InitializeCaption();
        Closed += (_, _) => DisposeTray();
        Loaded += MainWindow_Loaded;

        _navigationButtons =
        [
            HomeNav,
            ClipsNav,
            MontageNav,
            HighlightsNav,
            CompressorNav,
            CaptureNav,
            SettingsNav
        ];

        InitializeMotion();
        InitializeChristmasSnow();
        InitializeHiddenAudio();
        Closed += (_, _) => { _demoCancellation?.Cancel(); _avatarCancellation?.Cancel(); };
        InitializeUpdates();
        Closed += (_, _) => DisposeDiscordPresence();
        StateChanged += (_, _) => UpdateBackgroundMemoryState();
        IsVisibleChanged += (_, _) => UpdateBackgroundMemoryState();
        RefreshAudioDevices();
    }

    private void UpdateBackgroundMemoryState()
    {
        if (_shutdownInProgress || _closeRequested) return;
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            DeactivateStudio();
            return;
        }
        if (ClipsPage.Visibility == Visibility.Visible)
        {
            EnsureStudio();
            _audioStudioView!.ActivatePage();
        }
        UpdateReplayControls();
    }

    private void EnsureStudio()
    {
        if (_audioStudioView is null)
        {
            _audioStudioView = new AudioStudioView();
            _audioStudioView.OpenMontageRequested += () => MontageNav_Click(this, new RoutedEventArgs());
            _audioStudioView.OpenLibraryRequested += () => ClipsNav_Click(this, new RoutedEventArgs());
            ClipsPage.Children.Add(_audioStudioView);
        }
        _audioStudioView.SetMontageMode(ReferenceEquals(_currentPageNav, MontageNav));
    }

    private async void DeactivateStudio()
    {
        var studio = _audioStudioView;
        if (studio is null) return;
        studio.DeactivatePage();
        // Empty editor has no project or running work to preserve.
        if (!studio.CanReleaseInactiveStudio) return;
        _audioStudioView = null;
        ClipsPage.Children.Remove(studio);
        try { await studio.CloseForShutdownAsync(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private readonly DispatcherTimer _replayMonitor = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };
    private bool _shutdownInProgress;
    private bool _closeRequested;
    private bool _audioTesting;
    private bool _replayExpected;
    private CaptureSettings? _activeReplayProfile;
    private bool _restoreNativeReplayRequired;
    private string _activeHotkey = "F8";
    private int _activeReplaySeconds = 60;

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        ApplySettings();
        TryRecoverDemoProfile();
        RefreshDashboard();
        _replayMonitor.Tick += ReplayMonitor_Tick;
        UpdateReplayControls();
        TickGameDetection();
        if (_settings.AutoStartReplay)
            await SetReplayEnabledAsync(true);
        else
        {
            SetReplayStatus("Replay désactivé. Active-le depuis Capture.", Brushes.Gray);
            UpdateReplayControls();
        }
    }

    private void RefreshDashboard()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ClipForge");
            int count = 0;
            FileInfo? latest = null;
            if (Directory.Exists(folder))
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.mp4"))
                {
                    count++;
                    if (latest is null || file.LastWriteTimeUtc > latest.LastWriteTimeUtc) latest = file;
                }
            }
            HomeClipCount.Text = count.ToString();
            HomeClipSummary.Text = count == 0 ? "Aucun clip pour le moment" : "Disponibles dans la bibliothèque";
            HomeLatestClip.Text = latest is null ? "Aucun clip pour le moment" : latest.Name;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        var encoder = _replay.ActiveEncoder ?? _videoCaptureService.ActiveEncoder;
        HomeEncoderName.Text = _replay.IsNative ? "ESALT Core" : _replay.IsRunning ? "FFmpeg" : encoder?.Name ?? "Auto";
        HomeEncoderDetail.Text = _replay.IsNative ? "NVENC natif · sans FFmpeg pour la capture" : encoder is null ? "Aucun encodeur actif" : encoder.IsSoftware ? "CPU · impact FPS possible" : encoder.Direct ? "H.264 · GPU direct" : "H.264 · transfert mémoire";
        CaptureEncoderText.Text = _replay.IsNative ? "ESALT Core · DXGI / NVENC natif" : _replay.IsRunning ? "FFmpeg · "+encoder?.Description : encoder?.Description ?? "Aucun encodeur actif (H.264)";
        HomeReplayDuration.Text = $"{(_replay.IsRunning ? _activeReplaySeconds : _settings.ReplaySeconds)} sec";
        var configuredSource = CaptureSourceComboBox.Items.OfType<CaptureTarget>()
            .FirstOrDefault(source => source.Key == _settings.CaptureSourceKey);
        HomeSourceText.Text = configuredSource?.Label ?? (_settings.CaptureSourceKey == "gpu" ? "Écran GPU direct" : _settings.CaptureSourceKey);
        HomeProfileText.Text = $"{_settings.FPS} FPS · {_settings.Hotkey}";
    }

    private async void ReplayMonitor_Tick(object? sender, EventArgs e)
    {
        if (_shutdownInProgress || _replayBusy || _savingClip || _busy || _audioTesting) return;
        if (_closeRequested) { Close(); return; }
        TickGameDetection();
        RefreshDiscordPresence();
        if (_replayExpected && (!_replay.IsRunning || _replay.HasWorkerFailure))
        {
            string reason = _replay.LastError;
            _replayExpected = false;
            await SetReplayEnabledAsync(false);
            SetReplayStatus("Replay interrompu. Relance-le depuis Capture. " + reason, Brushes.OrangeRed);
        }
        else if (_replayExpected && IsVisible && WindowState != WindowState.Minimized)
        {
            UpdateReplayControls();
            if (_replay.IsRecovering)
                SetReplayStatus("ESALT Core : récupération de la capture DXGI…", Brushes.Gold);
            else if (ReplayStatusText.Text.StartsWith("ESALT Core : récupération", StringComparison.Ordinal))
                SetReplayStatus("Replay actif : capture DXGI rétablie.", Brushes.LightGreen);
        }
    }

    private void SetReplayStatus(string message, Brush color)
    {
        ReplayStatusText.Text = message;
        ReplayStatusText.Foreground = color;
        HomeReplayHint.Text = message.Length > 180 ? message[..180] + "…" : message;
    }

    private void UpdateReplayControls()
    {
        // Auto detection shares the existing one-second timer. If disabled,
        // idle capture does not poll. No process enumeration in this tick.
        bool needsMonitor = !_shutdownInProgress && (_replayExpected || _closeRequested || _settings.AutoDetectGame);
        if (needsMonitor && !_replayMonitor.IsEnabled) _replayMonitor.Start();
        else if (!needsMonitor && _replayMonitor.IsEnabled) _replayMonitor.Stop();
        bool running = _replay.IsRunning;
        RefreshDiscordPresence();
        bool idle = !_replayBusy && !_savingClip && !_busy && !_shutdownInProgress && !_closeRequested && !_audioTesting;
        bool buffered = running && _replay.HasBufferedClip;
        bool demoActive=_demoRenderCancellation is not null || _demoClipCancellation is not null;
        SetButtonEnabled(ReplayButton, idle && !_recording && !demoActive);
        SetButtonEnabled(RecordButton, idle && !running && !demoActive);
        SetButtonEnabled(SaveClipButton, idle && buffered);
        string buttonText = running ? "Désactiver le replay instantané" : "Activer le replay instantané";
        if (!Equals(ReplayButton.Content, buttonText)) ReplayButton.Content = buttonText;
        string status = _shutdownInProgress || _closeRequested ? "Fermeture…" : _replayBusy ? "Replay : transition" : _savingClip ? "Sauvegarde…" : running ? (buffered ? "Replay actif" : "Replay actif · tampon") : "Replay désactivé";
        if (GlobalReplayStatus.Text != status) GlobalReplayStatus.Text = status;
        Brush fill = running ? ReplayActiveBrush : _replayBusy ? ReplayTransitionBrush : ReplayIdleBrush;
        if (!ReferenceEquals(ReplayIndicator.Fill, fill)) ReplayIndicator.Fill = fill;
    }

    private static void SetButtonEnabled(Button button, bool enabled)
    { if (button.IsEnabled != enabled) button.IsEnabled = enabled; }

    private void ShowPage(
        Grid selectedPage,
        Button selectedButton,
        string title,
        string subtitle)
    {
        if (_shutdownInProgress || _closeRequested) return;

        bool pageChanged = selectedPage.Visibility != Visibility.Visible || !ReferenceEquals(_currentPageNav, selectedButton);
        if (!pageChanged) return;
        _currentPageNav = selectedButton;
        if (selectedPage != ClipsPage)
            DeactivateStudio();

        HomePage.Visibility = selectedPage == HomePage ? Visibility.Visible : Visibility.Collapsed;
        ClipsPage.Visibility = selectedPage == ClipsPage ? Visibility.Visible : Visibility.Collapsed;
        CapturePage.Visibility = selectedPage == CapturePage ? Visibility.Visible : Visibility.Collapsed;
        HighlightsPage.Visibility = selectedPage == HighlightsPage ? Visibility.Visible : Visibility.Collapsed;
        CompressorPage.Visibility = selectedPage == CompressorPage ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = selectedPage == SettingsPage ? Visibility.Visible : Visibility.Collapsed;

        if (selectedPage == ClipsPage)
        {
            EnsureStudio();
            _audioStudioView!.ActivatePage();
        }

        bool studio = ReferenceEquals(selectedButton, MontageNav);
        NavigationColumn.Width = new GridLength(studio ? 58 : 205);
        NavigationDock.Margin = studio ? new Thickness(6,16,6,10) : new Thickness(16,20,16,16);
        NavigationBrand.Visibility = NavigationLabel.Visibility = studio ? Visibility.Collapsed : Visibility.Visible;
        HomeNavLabel.Visibility = ClipsNavLabel.Visibility = MontageNavLabel.Visibility = HighlightsNavLabel.Visibility = CompressorNavLabel.Visibility = CaptureNavLabel.Visibility = SettingsNavLabel.Visibility = studio ? Visibility.Collapsed : Visibility.Visible;
        foreach (var nav in _navigationButtons) nav.Padding = studio ? new Thickness(9,12,5,12) : new Thickness(12);
        WorkspaceGrid.Margin = studio ? new Thickness(12,8,12,10) : new Thickness(26,19,26,22);
        HeadingRow.Height = new GridLength(studio ? 52 : 76);
        PageTitle.FontSize = studio ? 22 : 28;
        PageSubtitle.Visibility = studio ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = studio ? "Studio de montage" : title;
        PageSubtitle.Text = subtitle;

        foreach (var button in _navigationButtons)
        {
            bool selected = ReferenceEquals(button, selectedButton);
            Brush background = selected ? NavigationActiveBackground : Brushes.Transparent;
            Brush foreground = selected ? NavigationActiveBrush : NavigationIdleBrush;
            if (!ReferenceEquals(button.Background, background)) button.Background = background;
            if (!ReferenceEquals(button.Foreground, foreground)) button.Foreground = foreground;
        }

        UpdateNavigationMarker(selectedButton);
        RefreshUpdateNotice();
        if (pageChanged) AnimatePageEntry(selectedPage);
    }

    private void HomeNav_Click(
        object sender, RoutedEventArgs e)
    {
        ShowPage(HomePage, HomeNav,
            "Tableau de bord",
            $"ESALT Clip {ClipForge.Helpers.ReleaseUpdateService.CurrentVersion} · Ton espace de capture.");
        RefreshDashboard();
    }

    private void ClipsNav_Click(
        object sender, RoutedEventArgs e)
    {
        ShowPage(ClipsPage, ClipsNav,
            "Bibliothèque",
            "Parcours tes clips et choisis le prochain moment à monter.");
    }

    private void MontageNav_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(ClipsPage, MontageNav, "Studio de montage", "Découpe, mixe et exporte ton clip.");
    }

    private void CaptureNav_Click(
        object sender, RoutedEventArgs e)
    {
        ShowPage(CapturePage, CaptureNav,
            "Capture",
            "Pilote le replay et les enregistrements manuels.");
    }

    private bool _settingsListsInitialized;
    private bool _applicationOptionsLoaded;
    private bool _recognizerOptionsLoaded;

    private void SettingsNav_Click(
        object sender, RoutedEventArgs e)
    {
        if (!_settingsListsInitialized)
        {
            _settingsListsInitialized = true;
            RefreshCaptureSources(_settings.CaptureSourceKey);
            RefreshApplications();
            LoadVoiceRecognizers();
        }
        ShowPage(SettingsPage, SettingsNav,
            "Paramètres",
            "Un profil à ta mesure : vidéo, son et raccourcis.");
    }

    private void LoadVoiceRecognizers()
    {
        try
        {
            var voices = VoiceCommandService.Recognizers();
            VoiceRecognizerComboBox.ItemsSource = voices;
            VoiceRecognizerComboBox.SelectedItem = voices.FirstOrDefault(r => r.Id == _settings.VoiceRecognizerId)
                ?? voices.FirstOrDefault(r => r.Culture.Name == "en-US") ?? voices.FirstOrDefault();
            _recognizerOptionsLoaded = true;
            if (voices.Count == 0) VoiceStatusText.Text = "Installe une langue de reconnaissance vocale Windows.";
        }
        catch (Exception ex) { VoiceStatusText.Text = ex.Message; }
    }

    private void OpenDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipForge", "Diagnostics");
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
            DiagnosticsStatusText.Text = File.Exists(Path.Combine(folder, "capture.log"))
                ? "Journal disponible : capture.log" : "Aucun journal pour le moment. Lance une session de replay.";
        }
        catch (Exception ex) { DiagnosticsStatusText.Text = ex.Message; }
    }

    private void RefreshAudioDevices_Click(
        object sender, RoutedEventArgs e)
    {
        RefreshAudioDevices();
    }

    private void RefreshAudioDevices()
    {
        try
        {
            string? previousMicrophoneId =
                (MicrophoneComboBox.SelectedItem as AudioDevice)?.Id;

            string? previousSpeakerId =
                (SpeakerComboBox.SelectedItem as AudioDevice)?.Id;

            var devices =
                _audioDeviceService.GetAllDevices();

            var microphones =
                devices.Microphones.ToList();

            var speakers =
                devices.Speakers.ToList();

            MicrophoneComboBox.ItemsSource = microphones;
            SpeakerComboBox.ItemsSource = speakers;

            MicrophoneComboBox.SelectedItem =
                microphones.FirstOrDefault(
                    d => d.Id == previousMicrophoneId)
                ?? microphones.FirstOrDefault(d => d.IsDefault)
                ?? microphones.FirstOrDefault();

            SpeakerComboBox.SelectedItem =
                speakers.FirstOrDefault(
                    d => d.Id == previousSpeakerId)
                ?? speakers.FirstOrDefault(d => d.IsDefault)
                ?? speakers.FirstOrDefault();

            AudioStatusText.Text =
                $"{microphones.Count} microphone(s) et " +
                $"{speakers.Count} sortie(s) détectés.";
        }
        catch (Exception ex)
        {
            AudioStatusText.Text =
                $"Erreur audio : {ex.Message}";
        }
    }

    private async void RecordButton_Click(
        object sender, RoutedEventArgs e)
    {
        if (_demoRenderCancellation is not null || _demoClipCancellation is not null || _busy || _replayBusy || _replay.IsRunning || _shutdownInProgress || _closeRequested || _audioTesting)
            return;

        _busy = true;
        UpdateReplayControls();

        try
        {
            if (!_recording)
                await StartRecordingAsync();
            else
                await StopRecordingAsync();
        }
        catch (Exception ex)
        {
            CaptureStatusText.Text =
                $"Erreur : {ex.Message}";

            MessageBox.Show(
                ex.Message,
                "ESALT Clip",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            UpdateReplayControls();

            RecordButton.Content = _recording
                ? "Arrêter l'enregistrement"
                : "Démarrer l'enregistrement";
        }
    }

    private async Task StartRecordingAsync()
    {
        _sessionDirectory = Path.Combine(
            Path.GetTempPath(),
            "ClipForge",
            Guid.NewGuid().ToString());

        Directory.CreateDirectory(_sessionDirectory);

        string? microphoneId =
            (MicrophoneComboBox.SelectedItem as AudioDevice)?.Id;

        string? speakerId =
            (SpeakerComboBox.SelectedItem as AudioDevice)?.Id;

        try
        {
            ReadSettings();
            CaptureStatusText.Text = "Test de l’encodeur vidéo…";
            int fps = _settings.FPS;
            int quality = _settings.Quality;
            var target = CaptureTargets.Resolve(_settings);
            var profile = await VideoEncoder.SelectAsync(_settings.Encoder, fps, _settings.Resolution, quality, replay: false, target: target);
            await _audioCaptureService.StartAsync(
                _sessionDirectory,
                microphoneId,
                speakerId,
                MicrophoneEnabledCheckBox.IsChecked == true,
                GameAudioEnabledCheckBox.IsChecked == true,
                (float)(MicrophoneVolumeSlider.Value / 100),
                (float)(GameAudioVolumeSlider.Value / 100));

            _videoCaptureService.Start(
                Path.Combine(_sessionDirectory, "video.mp4"), fps, quality, profile, target);
            RefreshDashboard();

            _recording = true;

            CaptureStatusText.Text =
                "Enregistrement en cours · " + profile.Description;

            CaptureStatusText.Foreground =
                Brushes.OrangeRed;
        }
        catch
        {
            try { await _audioCaptureService.StopAsync(); } catch { }
            try { if (_sessionDirectory is not null) Directory.Delete(_sessionDirectory, true); } catch { }
            _sessionDirectory = null;
            throw;
        }
    }

    private async Task StopRecordingAsync()
    {
        CaptureStatusText.Text =
            "Finalisation de la vidéo...";

        try
        {
            await Task.WhenAll(
                _videoCaptureService.StopAsync(),
                _audioCaptureService.StopAsync());
        }
        finally
        {
            _recording = false;
        }

        string clipsDirectory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos),
            "ClipForge");

        Directory.CreateDirectory(clipsDirectory);

        string outputPath = Path.Combine(
            clipsDirectory,
            $"Clip_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.mp4");

        await _videoCaptureService.MergeAsync(
            _sessionDirectory!, outputPath, _settings.AudioBitrate);

        try { Directory.Delete(_sessionDirectory!, true); } catch (IOException) { }
        _sessionDirectory = null;
        RefreshDashboard();
        _audioStudioView?.RefreshAfterCapture();

        CaptureStatusText.Text =
            $"Clip enregistré : {outputPath}";

        CaptureStatusText.Foreground =
            Brushes.LightGreen;
    }

    private void ApplySettings()
    {
        foreach (ComboBoxItem item in EncoderComboBox.Items)
            if (item.Tag?.ToString() == _settings.Encoder) EncoderComboBox.SelectedItem = item;
        foreach (ComboBoxItem item in ResolutionComboBox.Items)
        {
            if (item.Tag?.ToString() == _settings.Resolution)
                ResolutionComboBox.SelectedItem = item;
        }

        SelectComboValue(FpsComboBox, _settings.FPS.ToString());

        SelectComboValue(
            AudioBitrateComboBox,
            _settings.AudioBitrate.ToString());

        QualitySlider.Value = _settings.Quality;

        ReplayDurationTextBox.Text =
            _settings.ReplaySeconds.ToString();

        HotkeyTextBox.Text = _settings.Hotkey;
        AutoStartReplayCheckBox.IsChecked = _settings.AutoStartReplay;
        NativeReplayCheckBox.IsChecked = _settings.ExperimentalNativeReplay;
        foreach(ComboBoxItem item in NativeBufferModeCombo.Items)
            if(item.Tag?.ToString()==_settings.NativeBufferMode)NativeBufferModeCombo.SelectedItem=item;
        NativeBufferLimitText.Text=_settings.NativeBufferLimitMiB.ToString();

        // Capture resolves its own source. Populate expensive configuration lists
        // only if the settings page is opened; a replay does not need these controls.
        VoiceEnabledCheckBox.IsChecked = _settings.VoiceEnabled;
        VoicePhraseTextBox.Text = _settings.VoicePhrase;

        SeparateAudioCheckBox.IsChecked =
            _settings.SeparateApplicationAudio;
        AutoDetectGameCheckBox.IsChecked = _settings.AutoDetectGame;
        if (!_settings.AutoDetectGame) ResetGameDetection();

        ApplyOverlaySettings();
        DiscordPresenceCheckBox.IsChecked = _settings.DiscordPresenceEnabled;
        Cs2MatchPresenceCheckBox.IsChecked = _settings.Cs2MatchPresenceEnabled;
        RefreshDiscordPresence();
        NotificationEnabledCheckBox.IsChecked =
            _settings.NotificationEnabled;

        NotificationVolumeSlider.Value =
            _settings.NotificationVolume;

        NotificationSoundTextBox.Text =
            string.IsNullOrWhiteSpace(_settings.NotificationSoundPath)
                ? "Son Windows par défaut"
                : _settings.NotificationSoundPath;

        MicrophoneEnabledCheckBox.IsChecked =
            _settings.MicrophoneEnabled;

        GameAudioEnabledCheckBox.IsChecked =
            _settings.GameAudioEnabled;

        MicrophoneVolumeSlider.Value =
            _settings.MicrophoneVolume;

        GameAudioVolumeSlider.Value =
            _settings.GameAudioVolume;

        if (_settings.MicrophoneId is not null)
        {
            var device = MicrophoneComboBox.Items
                .OfType<AudioDevice>()
                .FirstOrDefault(d => d.Id == _settings.MicrophoneId);

            if (device is not null)
                MicrophoneComboBox.SelectedItem = device;
        }

        if (_settings.SpeakerId is not null)
        {
            var device = SpeakerComboBox.Items
                .OfType<AudioDevice>()
                .FirstOrDefault(d => d.Id == _settings.SpeakerId);

            if (device is not null)
                SpeakerComboBox.SelectedItem = device;
        }
    }

    private static void SelectComboValue(
        ComboBox combo, string value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (item.Content?.ToString() == value)
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private static int GetComboValue(
        ComboBox combo, int fallback)
    {
        return int.TryParse(
            (combo.SelectedItem as ComboBoxItem)?
                .Content?.ToString(),
            out int value)
            ? value
            : fallback;
    }

    private void ReadSettings()
    {
        string hotkey = HotkeyTextBox.Text.Trim().ToUpperInvariant();
        _ = ParseHotkey(hotkey);
        _settings.Encoder = VideoEncoder.Normalize((EncoderComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString());
        _settings.Resolution =
            (ResolutionComboBox.SelectedItem as ComboBoxItem)?
                .Tag?.ToString() ?? "1080";

        _settings.FPS =
            GetComboValue(FpsComboBox, 60);

        _settings.AudioBitrate =
            GetComboValue(AudioBitrateComboBox, 320);

        _settings.Quality =
            (int)QualitySlider.Value;

        _settings.ReplaySeconds =
            int.TryParse(ReplayDurationTextBox.Text, out int duration)
                ? Math.Clamp(duration, 5, 600)
                : 60;

        _settings.Hotkey = hotkey;
        _settings.AutoStartReplay = AutoStartReplayCheckBox.IsChecked == true;
        _settings.ExperimentalNativeReplay = NativeReplayCheckBox.IsChecked == true;
        _settings.NativeBufferMode=(NativeBufferModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"auto";
        _settings.NativeBufferLimitMiB=int.TryParse(NativeBufferLimitText.Text,out int bufferLimit)?Math.Clamp(bufferLimit,128,2048):512;

        _settings.MicrophoneEnabled =
            MicrophoneEnabledCheckBox.IsChecked == true;

        _settings.GameAudioEnabled =
            GameAudioEnabledCheckBox.IsChecked == true;

        _settings.MicrophoneVolume =
            MicrophoneVolumeSlider.Value;

        _settings.GameAudioVolume =
            GameAudioVolumeSlider.Value;

        _settings.MicrophoneId =
            (MicrophoneComboBox.SelectedItem as AudioDevice)?.Id;

        _settings.SpeakerId =
            (SpeakerComboBox.SelectedItem as AudioDevice)?.Id;

        ReadOverlaySettings();
        _settings.DiscordPresenceEnabled = DiscordPresenceCheckBox.IsChecked == true;
        _settings.Cs2MatchPresenceEnabled = Cs2MatchPresenceCheckBox.IsChecked == true;
        RefreshDiscordPresence();
        _settings.NotificationEnabled =
            NotificationEnabledCheckBox.IsChecked == true;

        _settings.NotificationVolume =
            NotificationVolumeSlider.Value;

        _settings.SeparateApplicationAudio =
            SeparateAudioCheckBox.IsChecked == true;

        var selectedApps = (_applicationOptionsLoaded
            ? TrackedAppsList.SelectedItems.Cast<string>()
            : _settings.TrackedApplications).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool autoGame = AutoDetectGameCheckBox.IsChecked == true;
        if (selectedApps.Count > (autoGame ? 2 : 3))
            throw new InvalidOperationException(autoGame ? "Jeu automatique : sélectionne deux applications supplémentaires maximum." : "Sélectionne trois applications maximum.");
        _settings.AutoDetectGame = autoGame;
        _settings.GameDetectionSettingsVersion = 1;
        _settings.TrackedApplications = selectedApps;
        if (!autoGame) ResetGameDetection();
        UpdateReplayControls();
        if (CaptureSourceComboBox.SelectedItem is CaptureTarget source) _settings.CaptureSourceKey = source.Key;
        _settings.VoiceEnabled = VoiceEnabledCheckBox.IsChecked == true;
        _settings.VoicePhrase = VoicePhraseTextBox.Text.Trim();
        if (_recognizerOptionsLoaded && VoiceRecognizerComboBox.SelectedItem is System.Speech.Recognition.RecognizerInfo recognizer)
            _settings.VoiceRecognizerId = recognizer.Id;
        if (_settings.VoiceEnabled && string.IsNullOrWhiteSpace(_settings.VoicePhrase)) throw new InvalidOperationException("Saisis une commande vocale.");

        _settings.MenuAnimationsEnabled = MenuAnimationsCheckBox.IsChecked == true;
        _settings.StartupAnimationEnabled = StartupAnimationCheckBox.IsChecked == true;
        SettingsService.Save(_settings);
        RefreshDashboard();
    }

    private async void SaveSettings_Click(
        object sender, RoutedEventArgs e)
    {
        try
        {
            if (_demoRenderCancellation is not null || _demoClipCancellation is not null || _replayBusy || _savingClip || _recording || _busy || _audioTesting || _shutdownInProgress || _closeRequested)
            {
                SettingsStatusText.Text = "Une opération de capture est en cours. Réessaie après sa fin.";
                AudioSettingsStatusText.Text = SettingsStatusText.Text;
                return;
            }
            bool restart = _replay.IsRunning;
            ReadSettings();
            if (restart)
            {
                SettingsStatusText.Text = "Paramètres enregistrés. Redémarrage du replay (ancien tampon vidé)…";
                AudioSettingsStatusText.Text = SettingsStatusText.Text;
                await SetReplayEnabledAsync(true);
                SettingsStatusText.Text = _replay.IsRunning && _replayExpected
                    ? "Paramètres appliqués au nouveau replay."
                    : "Paramètres enregistrés, mais le replay n’a pas redémarré. Consulte Capture.";
            }
            else SettingsStatusText.Text = "Paramètres enregistrés.";
            AudioSettingsStatusText.Text = SettingsStatusText.Text;
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
            AudioSettingsStatusText.Text = ex.Message;
        }
    }

    private readonly ReplayCaptureService _replay = new();

    private HwndSource? _hotkeySource;

    private bool _replayBusy;
    private bool _savingClip;
    private bool _closingAfterReplay;

    private const int ReplayHotkeyId = 8001;
    private const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(
        IntPtr hWnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(
        IntPtr hWnd, int id);

    private void RegisterReplayHotkey()
    {
        var handle =
            new WindowInteropHelper(this).Handle;

        if (_hotkeySource is null)
        {
            _hotkeySource =
                HwndSource.FromHwnd(handle);

            _hotkeySource.AddHook(ReplayHotkeyHook);
        }

        var (modifiers, vk) = ParseHotkey(_settings.Hotkey);

        UnregisterHotKey(handle, ReplayHotkeyId);

        if (!RegisterHotKey(
                handle, ReplayHotkeyId, modifiers, vk))
        {
            throw new InvalidOperationException(
                "Raccourci indisponible ou déjà utilisé.");
        }
    }

    private static (uint Modifiers, uint VirtualKey) ParseHotkey(string hotkey)
    {
        string[] parts = hotkey.Split(
            '+',
            StringSplitOptions.TrimEntries |
            StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            throw new InvalidOperationException(
                "Raccourci clavier vide.");
        }

        uint modifiers = 0x4000;

        foreach (string part in parts.SkipLast(1))
        {
            modifiers |= part.ToUpperInvariant() switch
            {
                "CTRL" => 0x0002u,
                "ALT" => 0x0001u,
                "SHIFT" => 0x0004u,
                "WIN" => 0x0008u,

                _ => throw new InvalidOperationException(
                    $"Modificateur invalide : {part}")
            };
        }

        if (!Enum.TryParse<Key>(
                parts.Last(), true, out var key))
        {
            throw new InvalidOperationException(
                "Raccourci clavier invalide.");
        }

        uint vk =
            (uint)KeyInterop.VirtualKeyFromKey(key);

        if (vk == 0)
        {
            throw new InvalidOperationException(
                "Touche non prise en charge.");
        }

        return (modifiers, vk);
    }

    private void RemoveReplayHotkey()
    {
        UnregisterHotKey(
            new WindowInteropHelper(this).Handle,
            ReplayHotkeyId);
    }

    private IntPtr ReplayHotkeyHook(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if(msg==WM_HOTKEY&&wParam.ToInt32()==DemoConfirmHotkeyId)
        {
            handled=true;
            _=StartAutomaticHighlightAsync();
            return IntPtr.Zero;
        }
        if (msg == WM_HOTKEY &&
            wParam.ToInt32() == ReplayHotkeyId)
        {
            handled = true;

            _ = SaveReplayClipAsync();
        }

        return IntPtr.Zero;
    }

    private async void ReplayButton_Click(object sender, RoutedEventArgs e)
    {
        await SetReplayEnabledAsync(!_replay.IsRunning);
    }

    private async Task SetReplayEnabledAsync(bool enabled, CaptureSettings? resumeProfile = null, bool requireNative = false)
    {
        if(enabled&&(_demoRenderCancellation is not null||_demoClipCancellation is not null))return;
        if (_replayBusy || _savingClip || _recording || _busy || _shutdownInProgress || _closeRequested || _audioTesting)
            return;

        _replayBusy = true;
        UpdateReplayControls();
        try
        {
            if (!enabled)
            {
                _replayExpected = false;
                StopVoice();
                RemoveReplayHotkey();
                await _replay.StopAsync();
                SetReplayStatus("Replay désactivé.", Brushes.Gray);
                return;
            }

            SetReplayStatus("Test de l’encodeur vidéo et démarrage du replay…", Brushes.Gold);
            if(resumeProfile is null)ReadSettings();
            StopVoice();
            await _replay.StopAsync();
            RegisterReplayHotkey();

            // Use a session snapshot; a missing endpoint must not prevent video capture.
            var session = System.Text.Json.JsonSerializer.Deserialize<CaptureSettings>(
                System.Text.Json.JsonSerializer.Serialize(resumeProfile ?? _settings))!;
            var missing = new List<string>();
            if (session.MicrophoneEnabled && string.IsNullOrWhiteSpace(session.MicrophoneId))
            {
                session.MicrophoneEnabled = false;
                missing.Add("microphone indisponible");
            }
            if (session.GameAudioEnabled && !session.SeparateApplicationAudio && string.IsNullOrWhiteSpace(session.SpeakerId))
            {
                session.GameAudioEnabled = false;
                missing.Add("sortie audio indisponible");
            }
            _replay.SetAutomaticGame(session.AutoDetectGame ? _detectedGame?.Pid ?? 0 : 0);
            // A previous native replay must not silently become FFmpeg after a demo.
            bool nativeOnly=requireNative || session.ExperimentalNativeReplay;
            await _replay.StartAsync(session,nativeOnly);
            _activeReplayProfile=session;
            _restoreNativeReplayRequired=false;
            _lastGameWindow = IntPtr.Zero;
            TickGameDetection();
            _activeReplaySeconds = session.ReplaySeconds;
            _activeHotkey = session.Hotkey;
            _replayExpected = true;
            StartVoice(session);
            string warning = missing.Count == 0 ? "" : " · " + string.Join(", ", missing);
            var encoder = _replay.ActiveEncoder!;
            if (encoder.IsSoftware) warning += " · Encodage CPU : impact FPS possible";
            if (!_replay.IsNative) warning += " · Moteur FFmpeg sélectionné";
            SetReplayStatus($"Replay actif : {_activeReplaySeconds}s | {_activeHotkey} | {encoder.Description}{warning}", missing.Count == 0 && !encoder.IsSoftware ? Brushes.LightGreen : Brushes.Gold);
        }
        catch (Exception ex)
        {
            _replayExpected = false;
            StopVoice();
            RemoveReplayHotkey();
            try { await _replay.StopAsync(); } catch (Exception cleanup) { System.Diagnostics.Debug.WriteLine(cleanup); }
            ClipForge.Helpers.CaptureDiagnostics.Write("Replay start failed: "+ex.Message);
            SetReplayStatus($"Erreur : {ex.Message}", Brushes.OrangeRed);
        }
        finally
        {
            _replayBusy = false;
            UpdateReplayControls();
            RefreshDashboard();
        }
    }

    private async void SaveClipButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        await SaveReplayClipAsync();
    }

    private async Task SaveReplayClipAsync()
    {
        if (!_replay.IsRunning ||
            _savingClip ||
            _replayBusy || _shutdownInProgress || _closeRequested)
            return;

        if (!_replay.HasBufferedClip)
        {
            SetReplayStatus("Le tampon se remplit. Réessaie dans quelques secondes.", Brushes.Gold);
            return;
        }
        var overlayScreen = _settings.OverlayEnabled ? GetOverlayScreen() : null;
        _savingClip = true;

        UpdateReplayControls();

        try
        {
            SetReplayStatus("Sauvegarde du clip…", Brushes.Gold);

            string output =
                await _replay.SaveClipAsync(_settings.AutoDetectGame ? _detectedGame?.Name : null);
            PlayNotificationSound();
            if (!_shutdownInProgress && !_closeRequested && _settings.OverlayEnabled)
                ShowClipOverlay(overlayScreen);

            SetReplayStatus($"Clip sauvegardé : {Path.GetFileName(output)}", Brushes.LightGreen);
            RefreshDashboard();
            _audioStudioView?.RefreshAfterCapture();
        }
        catch (Exception ex)
        {
            SetReplayStatus(ex.Message, Brushes.OrangeRed);
        }
        finally
        {
            _savingClip = false;

            UpdateReplayControls();
        }
    }

    private void OpenClipsFolder_Click(
        object sender,
        RoutedEventArgs e)
    {
        string directory = System.IO.Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos),
            "ClipForge");

        System.IO.Directory.CreateDirectory(directory);

        System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
    }

    protected override async void OnClosing(
        System.ComponentModel.CancelEventArgs e)
    {
        if (_closingAfterReplay)
        {
            _hotkeySource?.RemoveHook(ReplayHotkeyHook);

            base.OnClosing(e);
            return;
        }

        e.Cancel = true;

        if (_shutdownInProgress) return;
        if (_savingClip || _replayBusy || _busy || _audioTesting)
        {
            _closeRequested = true;
            SetReplayStatus("Fermeture après l’opération en cours…", Brushes.Gold);
            UpdateReplayControls();
            return;
        }
        _shutdownInProgress = true;
        _benchmarkCancellation?.Cancel();
        _demoCancellation?.Cancel();
        _avatarCancellation?.Cancel();
        _demoRenderCancellation?.Cancel();
        _demoClipCancellation?.Cancel();
        UpdateChristmasSnow();
        _replayMonitor.Stop();
        UpdateReplayControls();

        try
        {
            if(_benchmarkTask is not null)try{await _benchmarkTask;}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            if(_demoClipTask is not null)try{await _demoClipTask;}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            await StopCompressionForShutdownAsync();
            ResetGameDetection();
            CloseClipOverlay();
            StopVoice();
            RemoveReplayHotkey();
            try { if (_audioStudioView is not null) await _audioStudioView.CloseForShutdownAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }

            await _replay.StopAsync();

            if (_recording)
                await StopRecordingAsync();

            ReadSettings();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            // Do not launch an update if capture shutdown failed.
            ((App)Application.Current).PendingUpdateLaunch = null;
        }
        finally
        {
            _notificationPlayer?.Close();
            _closingAfterReplay = true;

            _ = Dispatcher.BeginInvoke(
                new Action(Close));
        }
    }

    private MediaPlayer? _notificationPlayer;
    private MediaPlayer NotificationPlayer()
    {
        if (_notificationPlayer is not null) return _notificationPlayer;
        var player = new MediaPlayer();
        player.MediaEnded += (_, _) => player.Close();
        player.MediaFailed += (_, _) => player.Close();
        _notificationPlayer = player;
        return player;
    }

    private void PlayNotificationSound()
    {
        if (NotificationEnabledCheckBox.IsChecked != true)
            return;

        if (NotificationVolumeSlider.Value <= 0)
            return;

        try
        {
            _notificationPlayer?.Stop();
            _notificationPlayer?.Close();

            string path = _settings.NotificationSoundPath;

            if (!System.IO.File.Exists(path))
            {
                path = System.IO.Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.Windows),
                    "Media",
                    "Windows Notify System Generic.wav");
            }

            if (System.IO.File.Exists(path))
            {
                var player = NotificationPlayer();
                player.Open(new Uri(path, UriKind.Absolute));
                player.Volume = NotificationVolumeSlider.Value / 100.0;
                player.Position = TimeSpan.Zero;
                player.Play();
            }
            else
            {
                System.Media.SystemSounds.Asterisk.Play();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void ChooseNotificationSound_Click(
        object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choisir un son de notification",
            Filter = "Fichiers audio (*.wav;*.mp3;*.wma)|*.wav;*.mp3;*.wma",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            string folder = System.IO.Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "ClipForge", "Sounds");

            System.IO.Directory.CreateDirectory(folder);

            string destination = System.IO.Path.Combine(
                folder,
                Guid.NewGuid().ToString("N") +
                System.IO.Path.GetExtension(dialog.FileName));

            System.IO.File.Copy(
                dialog.FileName, destination);

            _settings.NotificationSoundPath = destination;

            NotificationSoundTextBox.Text =
                System.IO.Path.GetFileName(dialog.FileName);

            ReadSettings();

            PlayNotificationSound();

            SettingsStatusText.Text =
                "Son personnalisé enregistré.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
        }
    }

    private void PreviewNotificationSound_Click(
        object sender, RoutedEventArgs e)
    {
        PlayNotificationSound();
    }

    private void ResetNotificationSound_Click(
        object sender, RoutedEventArgs e)
    {
        _notificationPlayer?.Stop();
        _notificationPlayer?.Close();

        _settings.NotificationSoundPath = "";

        NotificationSoundTextBox.Text =
            "Son Windows par défaut";

        NotificationVolumeSlider.Value = 50;

        ReadSettings();

        SettingsStatusText.Text =
            "Son par défaut restauré.";
    }

    private readonly ApplicationAudioService
        _applicationAudio = new();

    private void RefreshApplications()
    {
        try
        {
            var applications = _applicationAudio.GetApplications();
            ApplicationAudioComboBox.ItemsSource = applications;
            var selected = TrackedAppsList.Items.Count == 0 ? _settings.TrackedApplications.ToList() : TrackedAppsList.SelectedItems.Cast<string>().ToList();
            var names = applications.Select(x => x.ProcessName).Concat(GetAudioSessionNames()).Concat(selected)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
            TrackedAppsList.ItemsSource = names;
            foreach (var name in names.Where(n => selected.Contains(n, StringComparer.OrdinalIgnoreCase))) TrackedAppsList.SelectedItems.Add(name);
            _applicationOptionsLoaded = true;

            ApplicationAudioStatusText.Text =
                $"{ApplicationAudioComboBox.Items.Count} application(s) detectee(s).";
        }
        catch (Exception ex)
        {
            ApplicationAudioStatusText.Text = ex.Message;
        }
    }

    private void RefreshApplications_Click(
        object sender,
        RoutedEventArgs e)
    {
        RefreshApplications();
    }

    private async void TestApplicationAudio_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (ApplicationAudioComboBox.SelectedItem
            is not ApplicationAudioSource application)
        {
            ApplicationAudioStatusText.Text =
                "Selectionne une application.";

            return;
        }

        if (_recording || _replay.IsRunning || _replayBusy || _busy || _audioTesting || _shutdownInProgress || _closeRequested)
        {
            ApplicationAudioStatusText.Text =
                "Desactive la capture avant ce test.";

            return;
        }

        _audioTesting = true;
        UpdateReplayControls();
        TestApplicationAudioButton.IsEnabled = false;

        try
        {
            string folder = System.IO.Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.MyVideos),
                "ClipForge",
                "AudioTests");

            System.IO.Directory.CreateDirectory(folder);

            string output = System.IO.Path.Combine(
                folder,
                $"Process_{application.ProcessId}_{DateTime.Now:HH-mm-ss}.wav");

            ApplicationAudioStatusText.Text =
                $"Capture de {application.ProcessName} pendant 10 secondes...";

            await _applicationAudio.RecordTestAsync(
                application.ProcessId,
                output,
                TimeSpan.FromSeconds(10));

            ApplicationAudioStatusText.Text =
                $"Test termine : {output}";

            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo
                {
                    FileName = output,
                    UseShellExecute = true
                });
        }
        catch (Exception ex)
        {
            ApplicationAudioStatusText.Text =
                $"Erreur : {ex.Message}";
        }
        finally
        {
            _audioTesting = false;
            UpdateReplayControls();
            TestApplicationAudioButton.IsEnabled = true;
        }
    }

    private bool _refreshingSources;
    private readonly VoiceCommandService _voice = new();
    private long _lastVoiceTicks;
    private void StartVoice(CaptureSettings session)
    {
        if (!session.VoiceEnabled) { VoiceStatusText.Text = "Commande vocale désactivée."; return; }
        try
        {
            _voice.Start(session.VoicePhrase, session.VoiceRecognizerId, () =>
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    if (!_replayExpected || !_replay.IsRunning || _shutdownInProgress) return;
                    long now = Environment.TickCount64;
                    if (now - _lastVoiceTicks < 2000) return;
                    _lastVoiceTicks = now;
                    await SaveReplayClipAsync();
                });
            });
            VoiceStatusText.Text = "Écoute locale active : « " + session.VoicePhrase + " » (micro Windows par défaut).";
        }
        catch (Exception ex) { VoiceStatusText.Text = "Commande vocale indisponible : " + ex.Message; }
    }
    private void StopVoice()
    {
        try { _voice.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        VoiceStatusText.Text = "Écoute vocale arrêtée.";
    }
    private void RefreshCaptureSources(string key)
    {
        _refreshingSources = true;
        try
        {
            var sources = CaptureTargets.List();
            var selected = sources.FirstOrDefault(s => s.Key == key);
            if (selected is null)
            {
                selected = new CaptureTarget(key, "Source indisponible — actualise ou sélectionne une autre source", false);
                sources.Add(selected);
            }
            CaptureSourceComboBox.ItemsSource = sources;
            CaptureSourceComboBox.SelectedItem = selected;
        }
        finally { _refreshingSources = false; }
        UpdateSourceWarning(false);
    }
    private void RefreshCaptureSources_Click(object sender, RoutedEventArgs e) => RefreshCaptureSources((CaptureSourceComboBox.SelectedItem as CaptureTarget)?.Key ?? _settings.CaptureSourceKey);
    private void CaptureSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingSources && CaptureSourceWarning is not null) UpdateSourceWarning(true);
    }
    private void UpdateSourceWarning(bool alert)
    {
        if (CaptureSourceComboBox.SelectedItem is not CaptureTarget source) return;
        bool cs2 = source.ProcessName.Equals("cs2", StringComparison.OrdinalIgnoreCase) || source.Key.StartsWith("window:cs2|", StringComparison.OrdinalIgnoreCase);
        string message = cs2
            ? "CS2 : la capture de jeu par injection n'est pas compatible avec le mode de confiance. ESALT n'injecte rien. Si la fenêtre est noire, utilise l'écran GPU direct en mode fenêtré sans bordure. Ne désactive pas le mode de confiance."
            : source.SoftwareDesktop ? "GDI : capture de l’écran principal entier, prévue pour les jeux fenêtrés/sans bordure. Peut afficher un écran noir en plein écran exclusif." : source.Gpu ? "Capture GPU directe : recommandée pour les jeux." : "Windows Graphics Capture (D3D11) : GPU direct si compatible. Les fenêtres minimisées ou protégées peuvent ne pas être capturables.";
        CaptureSourceWarning.Text = message;
        if (cs2 && alert) MessageBox.Show(this, message, "ESALT Clip — Counter-Strike 2", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    private static List<string> GetAudioSessionNames()
    {
        var names = new List<string>();
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active))
            {
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        try
                        {
                            using var session = sessions[i];
                            int pid = (int)session.GetProcessID;
                            if (pid <= 0 || pid == Environment.ProcessId) continue;
                            using var process = System.Diagnostics.Process.GetProcessById(pid);
                            names.Add(process.ProcessName);
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
                    }
                }
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        return names;
    }
}






