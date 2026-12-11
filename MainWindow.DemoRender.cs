using System.Windows;
using System.Windows.Controls;
using ClipForge.Highlights;

namespace ClipForge;

public partial class MainWindow
{
    private CancellationTokenSource? _demoRenderCancellation;
    private void TryRecoverDemoProfile()
    {
        if(!Cs2DemoSession.HasPending)return;
        try
        {
            if(Cs2DemoSession.IsGameRunning())DemoRenderStatus.Text="Session CS2 précédente encore ouverte. Ferme le jeu puis restaure le profil.";
            else{Cs2DemoSession.Restore();DemoRenderStatus.Text="Profil vidéo CS2 précédent restauré.";}
        }
        catch(Exception ex){DemoRenderStatus.Text="Restauration : "+ex.Message;}
    }
    private void UpdateDemoRenderControls()
    {
        if(DemoLaunchButton is null||DemoStopSessionButton is null||DemoCopySeekButton is null)return;
        bool active=_demoRenderCancellation is not null;
        DemoLaunchButton.IsEnabled=!active&&_demoCancellation is null&&_demoPath is not null;
        DemoStopSessionButton.IsEnabled=active;
        DemoCopySeekButton.IsEnabled=_demoClipCancellation is null&&DemoActionsList?.SelectedItem is DemoAction;
        DemoRenderResolution.IsEnabled=!active;
        if(DemoRecordHighlightButton is not null)
        {
            DemoRecordHighlightButton.IsEnabled=active&&_demoClipCancellation is null&&DemoActionsList?.SelectedItem is DemoAction&&Cs2DemoSession.IsGameRunning();
            DemoCancelRecordButton.IsEnabled=_demoClipCancellation is not null;
        }
    }
    private void DemoActionChanged(object sender,SelectionChangedEventArgs e)=>UpdateDemoRenderControls();
    private async void DemoLaunchCs2_Click(object sender,RoutedEventArgs e)
    {
        if(_demoRenderCancellation is not null||_demoPath is null)return;
        if(_recording||_savingClip||_replayBusy||_busy||_audioTesting||_shutdownInProgress||_closeRequested)
        {DemoRenderStatus.Text="Termine les opérations de capture avant de lancer CS2.";return;}
        if(Cs2DemoSession.IsGameRunning()){DemoRenderStatus.Text="Ferme CS2 avant de lancer le profil Highlights.";return;}
        if(DemoRenderResolution.SelectedItem is not ComboBoxItem item||item.Tag is not string resolution)return;
        var dimensions=resolution.Split('x');if(dimensions.Length!=2||!int.TryParse(dimensions[0],out int width)||!int.TryParse(dimensions[1],out int height))return;
        if(MessageBox.Show(this,"CS2 sera lancé en -insecure pour une démo hors ligne. Les réglages vidéo du compte Steam actif seront sauvegardés puis restaurés après fermeture du jeu. Le replay actif sera arrêté. F9 est réservé au pilotage temporaire (tes raccourcis seront restaurés). Lorsque la démo est chargée, ferme la console si elle est ouverte et appuie sur F8 dans CS2. Continuer ?","ESALT Highlights",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var cts=new CancellationTokenSource();_demoRenderCancellation=cts;
        DemoImportButton.IsEnabled=false;UpdateDemoRenderControls();
        bool hotkey=RegisterHotKey(new System.Windows.Interop.WindowInteropHelper(this).Handle,DemoConfirmHotkeyId,0x4000,0x77);
        if(!hotkey){_demoRenderCancellation=null;cts.Dispose();DemoImportButton.IsEnabled=true;UpdateDemoRenderControls();DemoRenderStatus.Text="F8 est déjà utilisé. Libère cette touche puis relance.";return;}
        try
        {
            if(_replay.IsRunning)await SetReplayEnabledAsync(false);
            if(_replay.IsRunning)throw new InvalidOperationException("Impossible d'arrêter le replay actif.");
            await Cs2DemoSession.RunAsync(_demoPath,width,height,text=>{DemoRenderStatus.Text=text+(Cs2DemoSession.IsGameRunning()?" · F8 dans CS2 pour générer le highlight sélectionné.":"");UpdateDemoRenderControls();},cts.Token);
        }
        catch(OperationCanceledException){DemoRenderStatus.Text="Session annulée. Si CS2 est ouvert, ferme-le puis restaure le profil.";}
        catch(Exception ex){DemoRenderStatus.Text=ex.Message+(Cs2DemoSession.HasPending?" · Sauvegarde conservée ; utilise Restaurer le profil CS2.":"");}
        finally{UnregisterHotKey(new System.Windows.Interop.WindowInteropHelper(this).Handle,DemoConfirmHotkeyId);_demoClipCancellation?.Cancel();_demoRenderCancellation=null;cts.Dispose();DemoImportButton.IsEnabled=_demoCancellation is null;UpdateDemoRenderControls();}
    }
    private void DemoStopSession_Click(object sender,RoutedEventArgs e){_demoClipCancellation?.Cancel();_demoRenderCancellation?.Cancel();}
    private void DemoRestoreProfile_Click(object sender,RoutedEventArgs e)
    {
        if(_demoRenderCancellation is not null){DemoRenderStatus.Text="Annule la session active avant de restaurer.";return;}
        TryRecoverDemoProfile();
        if(!Cs2DemoSession.HasPending)DemoRenderStatus.Text="Aucun profil temporaire en attente de restauration.";
    }
    private void DemoCopySeek_Click(object sender,RoutedEventArgs e)
    {
        if(DemoActionsList.SelectedItem is not DemoAction action)return;
        int tick;
        try{tick=DemoSegmentPlan.Build(action)[0].StartTick;}
        catch(Exception ex){DemoRenderStatus.Text=ex.Message;return;}
        try
        {
            Clipboard.SetText($"demo_gototick {tick} 0 1; demo_timescale 1; spec_show_xray 0");
            DemoRenderStatus.Text="Commande copiée. Colle-la dans la console CS2 après chargement de la démo ; sélectionne le joueur en spectateur et vérifie le placement.";
        }
        catch(Exception ex){DemoRenderStatus.Text=ex.Message;}
    }
}
