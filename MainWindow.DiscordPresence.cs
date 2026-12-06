using System.Diagnostics;
using System.Security.Cryptography;
using Forms = System.Windows.Forms;
using System.Windows;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private readonly DiscordPresenceService _discordPresence=new();
    private readonly Cs2GsiReceiver _cs2Gsi=new();
    private int _lastCs2Pid;

    private void RefreshDiscordPresence()
    {
        if(DiscordPresenceStatus is null)return;
        bool enabled=!_shutdownInProgress&&!_closeRequested&&_settings.DiscordPresenceEnabled&&_settings.AutoDetectGame;
        bool gsiEnabled=enabled&&_settings.Cs2MatchPresenceEnabled;
        bool listening=gsiEnabled&&_cs2Gsi.Start(_settings.Cs2GsiToken);
        if(!gsiEnabled&&_cs2Gsi.Running)_cs2Gsi.Stop();
        bool cs2=_detectedGame is not null&&_detectedGame.Name.Equals("Counter-Strike 2",StringComparison.OrdinalIgnoreCase);
        int pid=cs2?_detectedGame!.Pid:0;
        if(_lastCs2Pid!=0&&pid!=_lastCs2Pid)_cs2Gsi.Clear();
        _lastCs2Pid=pid;
        string? match=listening&&cs2?_cs2Gsi.Current:null;
        string gsiStatus=!gsiEnabled?"Détails de match désactivés.":!Cs2MatchState.ValidToken(_settings.Cs2GsiToken)?"Installe la configuration CS2.":!listening?"Port local indisponible.":match??"En attente des données CS2…";
        if(Cs2GsiStatus.Text!=gsiStatus)Cs2GsiStatus.Text=gsiStatus;
        var text=_discordPresence.Update(enabled,_detectedGame,_replay.IsRunning&&_replayExpected,match);
        if(DiscordPresenceStatus.Text!=text)DiscordPresenceStatus.Text=text;
    }

    private void ApplyDiscordPresence_Click(object sender,RoutedEventArgs e)
    {
        if(_shutdownInProgress||_closeRequested)return;
        try
        {
            _settings.DiscordPresenceEnabled=DiscordPresenceCheckBox.IsChecked==true;
            _settings.Cs2MatchPresenceEnabled=Cs2MatchPresenceCheckBox.IsChecked==true;
            Configuration.SettingsService.Save(_settings);
            RefreshDiscordPresence();
            // The general capture settings and replay remain untouched.
        }
        catch(Exception ex){DiscordPresenceStatus.Text=ex.Message;}
    }

    private async void InstallCs2Gsi_Click(object sender,RoutedEventArgs e)
    {
        if(_shutdownInProgress||_closeRequested)return;
        Cs2GsiInstallButton.IsEnabled=false;
        try
        {
            string? cfg=await Task.Run(Cs2GsiConfiguration.Find);
            if(_shutdownInProgress||_closeRequested)return;
            if(cfg is null)
            {
                using var picker=new Forms.FolderBrowserDialog{Description="Choisis le dossier d’installation de Counter-Strike 2",UseDescriptionForTitle=true};
                if(picker.ShowDialog()!=Forms.DialogResult.OK)return;
                cfg=Cs2GsiConfiguration.ResolveFolder(picker.SelectedPath);
            }
            if(cfg is null){Cs2GsiSetupText.Text="Dossier CS2 non reconnu. Sélectionne son dossier d’installation Steam.";return;}
            string token=Cs2MatchState.ValidToken(_settings.Cs2GsiToken)?_settings.Cs2GsiToken:Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await Task.Run(()=>Cs2GsiConfiguration.Install(cfg,token));
            if(_shutdownInProgress||_closeRequested)return;
            _settings.Cs2GsiToken=token;
            _settings.Cs2MatchPresenceEnabled=true;
            _settings.DiscordPresenceEnabled=DiscordPresenceCheckBox.IsChecked==true;
            Cs2MatchPresenceCheckBox.IsChecked=true;
            Configuration.SettingsService.Save(_settings);
            RefreshDiscordPresence();
            Cs2GsiSetupText.Text="Configuration installée. Redémarre CS2 pour la charger. Active aussi le partage Discord si nécessaire.";
        }
        catch(Exception ex){Cs2GsiSetupText.Text="Installation impossible : "+ex.Message;}
        finally{Cs2GsiInstallButton.IsEnabled=true;}
    }

    private void DisposeDiscordPresence()
    {
        try{_cs2Gsi.Dispose();}catch(Exception ex){Debug.WriteLine(ex);}
        try{_discordPresence.Dispose();}catch(Exception ex){Debug.WriteLine(ex);}
    }
}
