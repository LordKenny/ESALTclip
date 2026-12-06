using System.Diagnostics;
using System.Windows;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private readonly DiscordPresenceService _discordPresence=new();

    private void RefreshDiscordPresence()
    {
        if(DiscordPresenceStatus is null)return;
        var text=_discordPresence.Update(!_shutdownInProgress&&!_closeRequested&&_settings.DiscordPresenceEnabled&&_settings.AutoDetectGame,
            _detectedGame,_replay.IsRunning&&_replayExpected);
        if(DiscordPresenceStatus.Text!=text)DiscordPresenceStatus.Text=text;
    }

    private void ApplyDiscordPresence_Click(object sender,RoutedEventArgs e)
    {
        if(_shutdownInProgress||_closeRequested)return;
        try
        {
            _settings.DiscordPresenceEnabled=DiscordPresenceCheckBox.IsChecked==true;
            Configuration.SettingsService.Save(_settings);
            RefreshDiscordPresence();
            // The general capture settings and replay remain untouched.
        }
        catch(Exception ex){DiscordPresenceStatus.Text=ex.Message;}
    }

    private void DisposeDiscordPresence()
    {
        try{_discordPresence.Dispose();}catch(Exception ex){Debug.WriteLine(ex);}
    }
}
