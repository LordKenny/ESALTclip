using System.ComponentModel;
using System.Windows;
using ClipForge.Configuration;

namespace ClipForge;

public partial class MainWindow
{
    private bool _restoringSnowPreference;

    private void InitializeChristmasSnow()
    {
        ChristmasSnowCheckBox.IsChecked = _settings.ChristmasSnowEnabled;
        ChristmasSnowCheckBox.Checked += ChristmasSnowChanged;
        ChristmasSnowCheckBox.Unchecked += ChristmasSnowChanged;
        Activated += (_, _) => UpdateChristmasSnow();
        Deactivated += (_, _) => UpdateChristmasSnow();
        StateChanged += (_, _) => UpdateChristmasSnow();
        IsVisibleChanged += (_, _) => UpdateChristmasSnow();
        Loaded += (_, _) => UpdateChristmasSnow();
        StartupOverlay.IsVisibleChanged += (_, _) => UpdateChristmasSnow();
        SystemParameters.StaticPropertyChanged += ChristmasWindowsMotionChanged;
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= ChristmasWindowsMotionChanged;
            ChristmasSnow.SetState(false, false);
        };
        UpdateChristmasSnow();
    }

    private void ChristmasSnowChanged(object sender, RoutedEventArgs e)
    {
        if (_restoringSnowPreference) return;
        bool enabled = ChristmasSnowCheckBox.IsChecked == true;
        try
        {
            // Save only this preference. Don't apply other pending settings
            // or restart/empty an already active replay.
            var persisted = SettingsService.Load();
            persisted.ChristmasSnowEnabled = enabled;
            SettingsService.Save(persisted);
            _settings.ChristmasSnowEnabled = enabled;
            ChristmasSnowStatus.Text = enabled ? "Mode Noël activé." : "Mode Noël désactivé.";
        }
        catch (Exception ex)
        {
            _restoringSnowPreference = true;
            try { ChristmasSnowCheckBox.IsChecked = _settings.ChristmasSnowEnabled; }
            finally { _restoringSnowPreference = false; }
            ChristmasSnowStatus.Text = "Impossible d’enregistrer le choix : " + ex.Message;
        }
        UpdateChristmasSnow();
    }

    private void ChristmasWindowsMotionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.ClientAreaAnimation) || Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.BeginInvoke(new Action(UpdateChristmasSnow));
    }

    private void UpdateChristmasSnow()
    {
        bool visible = _settings.ChristmasSnowEnabled && SystemParameters.ClientAreaAnimation &&
            IsLoaded && IsVisible && WindowState != WindowState.Minimized &&
            !_shutdownInProgress && !_closeRequested && StartupOverlay.Visibility != Visibility.Visible;
        ChristmasSnow.SetState(visible, visible && IsActive);
    }
}
